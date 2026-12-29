using System.Text.Json;
using GrifballWebApp.Application.Draft;
using GrifballWebApp.Application.Outbox;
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
    }

    private Task<string> Bid(User captain, User player, int amount)
        => Bids().BidAsync(_season.SeasonID, new PlaceBidDto { PersonID = player.Id, Amount = amount }, captain.Id);

    private async Task<(Team Team, BidDraft Draft)> Read(User captain)
        => (await Context.Teams.Include(t => t.Captain).SingleAsync(t => t.Captain.UserID == captain.Id), await Context.BidDrafts.Include(d => d.Players).SingleAsync());

    /// <summary>The messages queued, in order: a post's text, or each message with menus or buttons.</summary>
    private async Task<List<DraftMessage>> Queued()
    {
        await Context.SaveChangesAsync();
        var queued = await Context.Outbox.AsNoTracking().OrderBy(m => m.Id).ToListAsync();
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
    public async Task ABid_IsTold_WithAButtonToBeatIt_AndTakenAwayToo()
    {
        await Bid(_capA, _ace, 100);
        var (team, draft) = await Read(_capA);
        await Context.Outbox.ExecuteDeleteAsync();

        await Posts().Handle(new BidPlaced(draft, team, _ace.Id, 100, _capA.Id), Commit, CancellationToken.None);
        await Posts().Handle(new BidRemoved(draft, _ace.Id), Commit, CancellationToken.None);

        var queued = await Queued();
        var rendered = DiscordOnDeckMessages.Render(queued[0]);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(queued[0].Content, Is.EqualTo($"CapA's Team bids 100 on Ace, won <t:{_time.GetUtcNow().AddSeconds(60).ToUnixTimeSeconds()}:R> unless someone bids 110 or more"));
            Assert.That(queued[0].Buttons, Is.EqualTo(new[] { new DraftButton($"draftbid:{_season.SeasonID}:{_ace.Id}", "Bid") }));
            Assert.That(rendered.Components!.OfType<ActionRowProperties>().Count(), Is.EqualTo(1));
            Assert.That(queued[1].Content, Is.EqualTo("The bid on Ace has been taken away"));
        }
    }

    [Test]
    public async Task ASale_SaysItsPrice_AndNoOneIsOnDeckUntilTheBiddingIsOver()
    {
        await Bid(_capA, _ace, 100);
        _time.Advance(TimeSpan.FromSeconds(60));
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
    public async Task OnceEveryTeamHasAllItMayPick_TheDraftIsCompleted()
    {
        await Bids().EndBiddingAsync(_season.SeasonID, ended: true);
        foreach (var (captain, player) in new[] { (_capA, _ace), (_capB, _bee) })
            await Teams().AddPlayerToTeam(new AddPlayerToTeamRequestDto { SeasonID = _season.SeasonID, CaptainID = captain.Id, PersonID = player.Id }, captain.Id);
        await Teams().LockCaptains(_season.SeasonID, @lock: false);
        await Bids().SetSettingsAsync(_season.SeasonID, new DraftSettingsDto { DraftType = DraftType.Bid, TeamSize = 2, ExtraPicks = 0 });
        await AddUser("Left");
        await Teams().LockCaptains(_season.SeasonID, @lock: true);
        await Context.Outbox.ExecuteDeleteAsync();

        await Posts().Handle(new CaptainsLockChanged(_season), Commit, CancellationToken.None);

        Assert.That((await Queued()).Select(m => m.Content), Is.EqualTo(new List<string?> { "Captains are now locked", "Draft has been completed" }));
    }

    [Test]
    public async Task TheJob_SellsWhatIsDue_EveryFiveSeconds()
    {
        await Bid(_capA, _ace, 100);
        _time.Advance(TimeSpan.FromSeconds(60));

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
            StaffActionDescriptions.Of(new BidPlaced(draft, team, 7, 50, 1)),
            StaffActionDescriptions.Of(new BidRemoved(draft, 7)),
            StaffActionDescriptions.Of(new BiddingEndedChanged(draft)),
        ];

        using (Assert.EnterMultipleScope())
        {
            Assert.That(entries.Select(e => e.Summary), Is.EqualTo(new List<string>
            {
                "Money 600, lowest bid 10, raise 10, 2 a team, 60 seconds a bid", "User #7 is worth 50", "User #7 has no value",
                "CapA's Team bids 50 on User #7", "The bid on User #7", "The bidding is open again",
            }));
            Assert.That(entries.Select(e => e.Link), Is.All.EqualTo($"/season/{_season.SeasonID}/draft"));
        }
    }
}
