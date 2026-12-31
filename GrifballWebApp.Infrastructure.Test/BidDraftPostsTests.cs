using System.Text.Json;
using DiscordInterface.Generated;
using GrifballWebApp.Application.Discord;
using GrifballWebApp.Application.Draft;
using GrifballWebApp.Application.LateLeague;
using GrifballWebApp.Application.Leaderboards;
using GrifballWebApp.Application.Outbox;
using GrifballWebApp.Application.Signups;
using GrifballWebApp.Application.Stats;
using GrifballWebApp.Application.Teams;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Infrastructure.Audit;
using GrifballWebApp.Infrastructure.Jobs;
using GrifballWebApp.Infrastructure.Outbox;
using GrifballWebApp.Infrastructure.Teams;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NetCord.Rest;
using NSubstitute;

namespace GrifballWebApp.Infrastructure.Test;

/// <summary>What the draft channel hears of a bid draft: the players up, each bid with a button to beat it, a sale with its price, and
/// the picks of the players left over. On a temp-file SQLite database, its outbox read back.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class BidDraftPostsTests : SqliteContextFixture
{
    private static readonly IDomainEvent[] Commit = [];
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 29, 20, 0, 0, TimeSpan.Zero));

    private Season _season = null!;
    private User _capA = null!, _capB = null!, _ace = null!, _bee = null!;

    private TeamService Teams() => new(Context, new ContextDatabaseLocks(Context), _time);
    private BidDraftService Bids() => new(Context, new ContextDatabaseLocks(Context), _time);
    private DraftDiscordPosts Posts() => new(Context, new ContextOutbox(Context), Teams(), _time);

    private async Task<User> AddUser(string name)
    {
        var user = User.Seed(userName: name, displayName: name);
        Context.Users.Add(user);
        await Context.SaveChangesAsync();
        Context.SeasonSignups.Add(SeasonSignup.Seed(_season.SeasonID, user.Id));
        await Context.SaveChangesAsync();
        return user;
    }

    /// <summary>A public season's bid draft, its two teams buying up to two, the captains locked.</summary>
    [SetUp]
    public async Task SetUp()
    {
        var now = _time.GetUtcNow().UtcDateTime;
        _season = Season.Seed(seasonName: "Winter").WithDates(signupsOpen: now.AddDays(-9), signupsClose: now.AddDays(-2), draftStart: now.AddDays(-1),
            seasonStart: now.AddDays(5), seasonEnd: now.AddDays(60), publicAt: now.AddDays(-10));
        Context.Seasons.Add(_season);
        await Context.SaveChangesAsync();
        (_capA, _capB, _ace, _bee) = (await AddUser("CapA"), await AddUser("CapB"), await AddUser("Ace"), await AddUser("Bee"));
        await Bids().SetSettingsAsync(_season.SeasonID, new DraftSettingsDto { DraftType = DraftType.Bid, TeamSize = 2 });
        await Teams().AddCaptain(new CaptainPlacementDto { SeasonID = _season.SeasonID, PersonID = _capA.Id, OrderNumber = 1 }, resortOnly: false);
        await Teams().AddCaptain(new CaptainPlacementDto { SeasonID = _season.SeasonID, PersonID = _capB.Id, OrderNumber = 2 }, resortOnly: false);
        await Teams().LockCaptains(_season.SeasonID, @lock: true);
        await Context.Outbox.ExecuteDeleteAsync();
        // As the draft left it: its captains locked
        _season = await Context.Seasons.SingleAsync();
    }

    private Task<string> Bid(User captain, User player, int amount)
        => Bids().BidAsync(_season.SeasonID, new PlaceBidDto { PersonID = player.Id, Amount = amount }, captain.Id);

    private async Task<(Team Team, BidDraft Draft)> Read(User captain)
        => (await Context.Teams.Include(t => t.Captain).SingleAsync(t => t.Captain.UserID == captain.Id), await Context.BidDrafts.Include(d => d.Players).SingleAsync());

    /// <summary>The messages queued, in order: a post's text, or each message with menus or buttons.</summary>
    private async Task<List<DraftMessage>> Queued()
    {
        await Context.SaveChangesAsync();
        var queued = await Context.Outbox.AsNoTracking().Where(m => m.Kind != DraftOutbox.Bid).OrderBy(m => m.Id).ToListAsync();
        await Context.Outbox.ExecuteDeleteAsync();
        return [.. queued.SelectMany(m => m.Kind == DraftOutbox.Post
            ? [new DraftMessage(JsonSerializer.Deserialize<DraftPostPayload>(m.Payload, OutboxJson.Options)!.Content, [])]
            : JsonSerializer.Deserialize<DraftOnDeckPayload>(m.Payload, OutboxJson.Options)!.Messages)];
    }

    [Test]
    public async Task Locked_ThePlayersAreUp_InAMenuThatAsksForABid()
    {
        await Posts().Handle(new CaptainsLockChanged(_season), Commit, CancellationToken.None);

        var queued = await Queued();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(queued.Select(m => m.Content), Is.EqualTo(new List<string?> { "Captains are now locked", DraftOutbox.BiddingOpen }));
            Assert.That(queued[1].Menus.Single().CustomId, Is.EqualTo($"draftbid:{_season.SeasonID}:0"));
            Assert.That(queued[1].Menus.Single().Options.Select(o => o.Label), Is.EqualTo(new List<string> { "Ace", "Bee" }));
        }
    }

    [Test]
    public async Task ThePlayersUp_HaveTheirStatsInTheMenu()
    {
        var leaderboards = new LeaderboardsService(Context, new SeasonStatsService(Context), new MatchmakingStatsService(Context), HybridCaches.InMemory(), new MemoryLeaderboardsGeneration());
        await new DraftDiscordPosts(Context, new ContextOutbox(Context), Teams(), _time, new DraftHelperService(Context, leaderboards))
            .Handle(new CaptainsLockChanged(_season), Commit, CancellationToken.None);

        var menu = (await Queued())[^1];
        var sent = (StringMenuProperties)DiscordOnDeckMessages.Render(menu).Components!.Single();
        Assert.That(sent.Options!.Select(o => o.Description), Is.All.EqualTo("No stats yet"));
    }

    private readonly IDiscordRestClient _discord = Substitute.For<IDiscordRestClient>();
    private readonly List<(ulong? MessageID, MessageProperties Message)> _sent = [];
    private bool _deleted;

    /// <summary>Sends what waits in <paramref name="player"/>'s group, in order, as the dispatcher does; message 900 is the first made.</summary>
    private async Task Send(User player)
    {
        await Context.SaveChangesAsync();
        var handler = new DraftBidHandler(_discord, Options.Create(new DiscordOptions { DraftChannel = 333 }));
        var group = DraftOutbox.BidGroup(_season.SeasonID, player.Id);
        foreach (var message in await Context.Outbox.Where(m => m.GroupKey == group && m.SentAt == null).OrderBy(m => m.Sequence).ToListAsync())
        {
            await handler.HandleAsync(message, Context, CancellationToken.None);
            (message.Status, message.SentAt) = (OutboxStatus.Sent, DateTime.UtcNow);
            await Context.SaveChangesAsync();
        }
    }

    /// <summary>Discord keeps what is sent in <see cref="_sent"/>; an edit finds its message deleted when <see cref="_deleted"/>.</summary>
    [SetUp]
    public void SetUpDiscord()
        => _discord.UpsertMessageAsync(Arg.Any<ulong>(), Arg.Any<ulong?>(), Arg.Any<MessageProperties>(), Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                if (_deleted && call.ArgAt<ulong?>(1) is not null)
                    throw new RestException(System.Net.HttpStatusCode.NotFound, "Not Found", new RestError(10008, "Unknown Message", null));
                _sent.Add((call.ArgAt<ulong?>(1), call.ArgAt<MessageProperties>(2)));
                var message = Substitute.For<IDiscordRestMessage>();
                message.Id.Returns(call.ArgAt<ulong?>(1) ?? 900UL + (ulong)_sent.Count(s => s.MessageID is null) - 1);
                return message;
            });

    private Task Tell(User player) => new ContextOutbox(Context).EnqueueBidAsync(_season.SeasonID, player.Id, CancellationToken.None);

    [Test]
    public async Task APlayersBids_AreOneMessage_EditedAsTheyGoUp_ABurstOnce_UntilTheyAreSold()
    {
        var ends = _time.GetUtcNow().AddMinutes(5).ToUnixTimeSeconds();
        await Bid(_capA, _ace, 100);
        await Tell(_ace);
        await Send(_ace);
        await Bid(_capB, _ace, 110);
        await Tell(_ace);
        await Context.SaveChangesAsync();
        await Bid(_capA, _ace, 120);
        await Tell(_ace);
        await Send(_ace);
        _time.Advance(TimeSpan.FromMinutes(5));
        await Bids().SellDueAsync();
        await Tell(_ace);
        await Send(_ace);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_sent.Select(s => s.MessageID), Is.EqualTo(new List<ulong?> { null, 900, 900 }));
            Assert.That(_sent.Select(s => s.Message.Content), Is.EqualTo(new List<string?>
            {
                $"**Ace**: 100 by CapA's Team, won <t:{ends}:R> unless someone bids 110 or more",
                $"**Ace**: 120 by CapA's Team, won <t:{ends}:R> unless someone bids 130 or more",
                "**Ace**: sold to CapA's Team for 120",
            }));
            Assert.That(_sent.Select(s => s.Message.Components!.Count()), Is.EqualTo(new List<int> { 1, 1, 0 }), "No Bid button once sold");
        }
    }

    [Test]
    public async Task AWithdrawnPlayersMessage_SaysSo_WithNoBidButton()
    {
        await Bid(_capA, _ace, 100);
        await Tell(_ace);
        await Send(_ace);
        await new SignupsService(Context, _time, new ContextDatabaseLocks(Context)).WithdrawSignupByStaff(_season.SeasonID, _ace.Id, canSignUpAgain: true);
        await Tell(_ace);
        await Send(_ace);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((_sent[^1].MessageID, _sent[^1].Message.Content), Is.EqualTo(((ulong?)900, "**Ace**: signup withdrawn")));
            Assert.That(_sent[^1].Message.Components!.Count(), Is.Zero);
        }
    }

    [Test]
    public async Task ABidTakenAway_OrPaused_EditsItsMessage_AndABidNeverToldOfPostsNothing()
    {
        await Tell(_bee);
        await Send(_bee);
        await Bid(_capA, _ace, 100);
        await Tell(_ace);
        await Send(_ace);
        await Teams().LockCaptains(_season.SeasonID, @lock: false);
        await Posts().Handle(new CaptainsLockChanged(await Context.Seasons.SingleAsync()), Commit, CancellationToken.None);
        await Send(_ace);
        await Bids().RemoveBidAsync(_season.SeasonID, _ace.Id);
        await Tell(_ace);
        _deleted = true;
        await Send(_ace);

        Assert.That(_sent.Select(s => (s.MessageID, s.Message.Content)), Is.EqualTo(new List<(ulong?, string?)>
        {
            (null, _sent[0].Message.Content), (900, "**Ace**: 100 by CapA's Team, paused"), (null, "**Ace**: no bid"),
        }), "Deleted since, it is posted again");
    }

    [Test]
    public async Task EachBidAndSale_QueuesThePlayersMessage()
    {
        await Bid(_capA, _ace, 100);
        var (team, draft) = await Read(_capA);

        await Posts().Handle(new BidPlaced(draft, team, _ace.Id, 100, _capA.Id), Commit, CancellationToken.None);
        await Posts().Handle(new BidRemoved(draft, _ace.Id), Commit, CancellationToken.None);
        await Posts().Handle(new PlayerDrafted(team, _ace.Id, 1, _capA.Id, 100), Commit, CancellationToken.None);
        await Context.SaveChangesAsync();

        Assert.That(await Context.Outbox.CountAsync(m => m.Kind == DraftOutbox.Bid), Is.EqualTo(3));
    }

    [TestCase(true, "CapA is on deck")]
    [TestCase(false, DraftOutbox.BiddingOpen)]
    public async Task APickRemovedOrMoved_ThatEndsOrOpensTheBidding_SaysOnceWhatComesNext(bool ended, string next)
    {
        await Bids().EndBiddingAsync(_season.SeasonID, ended);
        var (teamB, _) = await Read(_capB);
        var (teamA, draft) = await Read(_capA);
        await Context.Outbox.ExecuteDeleteAsync();
        IDomainEvent[] commit = [new PlayerUndrafted(teamA, _ace.Id, _capA.Id), new PickMoved(teamA, teamB, _bee.Id, 1, _capA.Id, _capB.Id), new BiddingEndedChanged(draft)];

        await Posts().Handle((PlayerUndrafted)commit[0], commit, CancellationToken.None);
        await Posts().Handle((PickMoved)commit[1], commit, CancellationToken.None);
        await Posts().Handle((BiddingEndedChanged)commit[2], commit, CancellationToken.None);

        var posted = (await Queued()).ConvertAll(m => m.Content);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(posted.Count(p => p == next), Is.EqualTo(1));
            Assert.That(posted[^1], Is.EqualTo(next));
        }
    }

    [Test]
    public async Task APlayerPickedForNoMoney_HasTheirMessageSaySo()
    {
        await Bid(_capA, _ace, 100);
        await Bids().RemoveBidAsync(_season.SeasonID, _ace.Id);
        await Context.Outbox.ExecuteDeleteAsync();
        var (team, _) = await Read(_capB);

        await Posts().Handle(new PlayerDrafted(team, _ace.Id, 1, _capB.Id), Commit, CancellationToken.None);
        await Context.SaveChangesAsync();

        Assert.That(await Context.Outbox.CountAsync(m => m.Kind == DraftOutbox.Bid), Is.EqualTo(1));
    }

    [Test]
    public async Task ABidOfADraftNowDraftedInTurns_IsGoneFromItsMessage_WithTheButton()
    {
        await Bid(_capA, _ace, 100);
        await Tell(_ace);
        await Send(_ace);
        await Teams().LockCaptains(_season.SeasonID, @lock: false);
        await Bids().SetSettingsAsync(_season.SeasonID, new DraftSettingsDto { DraftType = DraftType.Snake });
        await Tell(_ace);
        await Send(_ace);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_sent[^1].Message.Content, Is.EqualTo("**Ace**: no bid"));
            Assert.That(_sent[^1].Message.Components!.Count(), Is.Zero);
        }
    }

    [Test]
    public async Task NoOneIsMentioned_ByWhatATeamIsCalled()
    {
        await Bid(_capA, _ace, 100);
        await Tell(_ace);
        await Send(_ace);

        Assert.That(JsonSerializer.Serialize(_sent[0].Message.AllowedMentions), Is.EqualTo(JsonSerializer.Serialize(AllowedMentionsProperties.None)));
    }

    [Test]
    public async Task TheBiddingEndingWithTheLastSale_SaysOnceWhatComesNext()
    {
        await Bid(_capA, _ace, 10);
        await Bid(_capB, _bee, 10);
        _time.Advance(TimeSpan.FromMinutes(5));
        await Bids().SellDueAsync();
        var (team, draft) = await Read(_capB);
        IDomainEvent[] commit = [new PlayerDrafted(team, _bee.Id, 1, _capB.Id, 10), new BiddingEndedChanged(draft)];

        await Posts().Handle((PlayerDrafted)commit[0], commit, CancellationToken.None);
        await Posts().Handle((BiddingEndedChanged)commit[1], commit, CancellationToken.None);

        Assert.That((await Queued()).Select(m => m.Content), Is.EqualTo(new List<string?> { "Bee has been added to CapB's team for 10", "The bidding is over", "Draft has been completed" }));
    }

    [Test]
    public async Task ASale_SaysItsPrice_AndNoOneIsOnDeckUntilTheBiddingIsOver()
    {
        await Bid(_capA, _ace, 100);
        _time.Advance(TimeSpan.FromMinutes(5));
        await Bids().SellDueAsync();
        var (team, draft) = await Read(_capA);
        await Context.Outbox.ExecuteDeleteAsync();
        await Posts().Handle(new PlayerDrafted(team, _ace.Id, 1, _capA.Id, 100), Commit, CancellationToken.None);
        var sold = await Queued();

        await Bids().EndBiddingAsync(_season.SeasonID, ended: true);
        await Context.Outbox.ExecuteDeleteAsync();
        await Posts().Handle(new BiddingEndedChanged(draft), Commit, CancellationToken.None);
        var over = await Queued();
        await Bids().EndBiddingAsync(_season.SeasonID, ended: false);
        await Context.Outbox.ExecuteDeleteAsync();
        await Posts().Handle(new BiddingEndedChanged(draft), Commit, CancellationToken.None);
        var open = await Queued();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(sold.Select(m => m.Content), Is.EqualTo(new List<string?> { "Ace has been added to CapA's team for 100" }));
            // CapB's team has the fewest players
            Assert.That(over.Select(m => m.Content), Is.EqualTo(new List<string?> { "The bidding is over", "CapB is on deck" }));
            Assert.That(open.Select(m => m.Content), Is.EqualTo(new List<string?> { DraftOutbox.BiddingOpen }));
        }
    }

    [Test]
    public async Task ThePlayersLeft_ArePickedInTurn_EachSayingWhoIsOnDeck_UntilNoOneIsLeft_AndALateSignupJoins()
    {
        await Bids().EndBiddingAsync(_season.SeasonID, ended: true);
        async Task<List<string?>> Pick(User captain, User player)
        {
            await Teams().AddPlayerToTeam(new AddPlayerToTeamRequestDto { SeasonID = _season.SeasonID, CaptainID = captain.Id, PersonID = player.Id }, captain.Id);
            var (team, _) = await Read(captain);
            await Context.Outbox.ExecuteDeleteAsync();
            await Posts().Handle(new PlayerDrafted(team, player.Id, 1, captain.Id), Commit, CancellationToken.None);
            return (await Queued()).ConvertAll(m => m.Content);
        }
        var first = await Pick(_capA, _ace);
        var last = await Pick(_capB, _bee);
        var late = await AddUser("Late");
        var signup = await Context.SeasonSignups.SingleAsync(s => s.UserID == late.Id);
        IDomainEvent[] commit = [new PlayerSignedUp(signup), new PlayerSignedUp(signup)];
        await Context.Outbox.ExecuteDeleteAsync();
        foreach (var e in commit.Cast<PlayerSignedUp>())
            await Posts().Handle(e, commit, CancellationToken.None);
        var joined = await Queued();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(first, Is.EqualTo(new List<string?> { "Ace has been added to CapA's team", "CapB is on deck" }));
            Assert.That(last, Is.EqualTo(new List<string?> { "Bee has been added to CapB's team", "Draft has been completed" }));
            Assert.That(joined.Select(m => m.Content), Is.EqualTo(new List<string?> { "CapA is on deck" }), "Said once");
            Assert.That(joined[0].Menus.Single().Options.Select(o => o.Label), Is.EqualTo(new List<string> { "Late" }));
        }
    }

    [Test]
    public async Task ADraftOverWhileItRan_IsSaid_AndNothingAtAllOfASeasonNotAnnounced()
    {
        await Bid(_capA, _ace, 100);
        var (team, draft) = await Read(_capB);
        await Context.Outbox.ExecuteDeleteAsync();
        await Posts().Handle(new DraftBidsClosed(draft), Commit, CancellationToken.None);
        var said = await Queued();

        (await Context.Seasons.SingleAsync()).AnnounceAt(null);
        await Context.SaveChangesAsync();
        await Posts().Handle(new DraftBidsClosed(draft), Commit, CancellationToken.None);
        await Posts().Handle(new BidPlaced(draft, team, _ace.Id, 110, _capB.Id, PreviousTeamID: draft.OpenBidOn(_ace.Id)!.TeamID), Commit, CancellationToken.None);
        await Posts().Handle(new BidRemoved(draft, _ace.Id), Commit, CancellationToken.None);
        await Posts().Handle(new BiddingEndedChanged(draft), Commit, CancellationToken.None);
        await Context.SaveChangesAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(said.Select(m => m.Content), Is.EqualTo(new List<string?> { "The draft is over, so the bidding has ended and the open bids were taken away" }));
            Assert.That(await Context.Outbox.CountAsync(), Is.Zero);
        }
    }

    [Test]
    public async Task TheBiddingOpenedAgain_WhileTheCaptainsAreUnlocked_SaysNothingYet()
    {
        await Teams().LockCaptains(_season.SeasonID, @lock: false);
        var (_, draft) = await Read(_capA);
        await Context.Outbox.ExecuteDeleteAsync();

        await Posts().Handle(new BiddingEndedChanged(draft), Commit, CancellationToken.None);

        Assert.That(await Queued(), Is.Empty);
    }

    [Test]
    public async Task ASignup_WhileThePlayersAreUpForBids_PostsNothing()
    {
        var late = await AddUser("Late");
        var signup = await Context.SeasonSignups.SingleAsync(s => s.UserID == late.Id);

        await Posts().Handle(new PlayerSignedUp(signup), Commit, CancellationToken.None);

        Assert.That(await Queued(), Is.Empty);
    }

    [Test]
    public async Task TheJob_SellsWhatIsDue_EveryFiveSeconds()
    {
        await Bid(_capA, _ace, 100);
        _time.Advance(TimeSpan.FromMinutes(5));

        await new DraftBidsJob(Bids(), new RepeatedFailures(TimeProvider.System, NullLogger<RepeatedFailures>.Instance)).Execute(Substitute.For<Quartz.IJobExecutionContext>());

        var trigger = (Quartz.ISimpleTrigger)DraftBidsJob.Definition.DefaultTrigger(_time.GetUtcNow());
        using (Assert.EnterMultipleScope())
        {
            Assert.That(trigger.RepeatInterval, Is.EqualTo(TimeSpan.FromSeconds(5)));
            Assert.That((await Teams().GetTeams(_season.SeasonID))[0].Players.Single().WinningBid, Is.EqualTo(100));
        }
    }

    [Test]
    public async Task TheAuditLogsEntries_LinkToTheDraft()
    {
        var (team, draft) = await Read(_capA);
        StaffActionEntry[] entries =
        [
            StaffActionDescriptions.Of(new BidDraftRulesChanged(draft)),
            StaffActionDescriptions.Of(new PlayerValueChanged(draft, 7, 50)),
            StaffActionDescriptions.Of(new PlayerValueChanged(draft, 7, null)),
            StaffActionDescriptions.Of(new TeamMoneyChanged(draft, team, 380)),
            StaffActionDescriptions.Of(new TeamMoneyChanged(draft, team, null)),
            StaffActionDescriptions.Of(new BidPlaced(draft, team, 7, 50, 1)),
            StaffActionDescriptions.Of(new BidRemoved(draft, 7)),
            StaffActionDescriptions.Of(new BiddingEndedChanged(draft)),
        ];

        using (Assert.EnterMultipleScope())
        {
            Assert.That(entries.Select(e => e.Summary), Is.EqualTo(new List<string>
            {
                "Money 600, lowest bid 10, raise 10, 2 a team, 5 minutes a bid", "User #7 is worth 50", "User #7 has no value",
                "CapA's Team has 380", "CapA's Team has 600", "CapA's Team bids 50 on User #7", "The bid on User #7", "The bidding is open again",
            }));
            Assert.That(StaffActionDescriptions.UsersNamed([new PlayerValueChanged(draft, 7, 50)]), Does.Contain(7));
            Assert.That(entries.Select(e => e.Link), Is.All.EqualTo($"/season/{_season.SeasonID}/draft"));
        }
    }
}
