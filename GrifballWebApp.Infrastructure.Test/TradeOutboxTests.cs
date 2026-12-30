using System.Text.Json;
using DiscordInterface.Generated;
using GrifballWebApp.Application;
using GrifballWebApp.Application.Discord;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Domain.Test;
using GrifballWebApp.Infrastructure.Outbox;
using GrifballWebApp.Infrastructure.Teams;
using GrifballWebApp.Infrastructure.Trades;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using NetCord.Rest;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using DiscordUser = GrifballWebApp.Domain.Players.DiscordUser;
using User = GrifballWebApp.Domain.Players.User;

namespace GrifballWebApp.Infrastructure.Test;

/// <summary>A trade's Discord messages (#24): what its events queue, and how the handlers post it with its buttons and end it.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class TradeOutboxTests : SqliteContextFixture
{
    private const ulong Reschedules = 111UL, Trades = 222UL, PostID = 900UL, BotID = 1UL;
    private static readonly DateTime Now = new(2026, 2, 1, 20, 0, 0, DateTimeKind.Utc);
    private static readonly string[] AnswerButtons = ["tradeaccept", "tradedecline"];
    private static readonly ulong[] OnlyTheCaptain = [5001];
    private static readonly string[] Ends = ["Declined.", "Withdrawn.", "Rejected: Too late in the season"];
    private static readonly string[] AcceptedThenApproved = [TradeOutbox.Close, TradeOutbox.Post, TradeOutbox.Close, TradeOutbox.Post, DraftOutbox.Post];
    private static readonly string[] DecideButtons = ["tradeapprove", "tradereject"];

    private readonly IDiscordRestClient _discord = Substitute.For<IDiscordRestClient>();
    private TradeDiscordPosts _posts = null!;
    private Team _reds = null!;
    private Team _blues = null!;
    private TradeSeason _season = null!;

    [SetUp]
    public async Task SetUp()
    {
        _posts = new TradeDiscordPosts(Context, new ContextOutbox(Context), new UrlService("https://grif.test"), new FakeTimeProvider(new DateTimeOffset(Now)));
        await Seed(publicAt: Now.AddDays(-20));
    }

    private async Task<User> AddUser(string name, long? discordID = null)
    {
        var user = User.Seed(userName: name, displayName: name, discordUser: discordID is { } id ? DiscordUser.FromDiscord(id, name) : null);
        Context.Users.Add(user);
        await Context.SaveChangesAsync();
        return user;
    }

    private async Task Seed(DateTime? publicAt, int startsIn = -10)
    {
        var season = Season.Seed(seasonName: $"Season starting in {startsIn} days").WithDates(Now.AddDays(startsIn - 20), Now.AddDays(startsIn - 10), Now.AddDays(startsIn - 5), Now.AddDays(startsIn), Now.AddDays(startsIn + 60), publicAt);
        Context.Seasons.Add(season);
        await Context.SaveChangesAsync();
        async Task<Team> AddTeam(string name, long captainDiscordID)
        {
            var captain = await AddUser($"{name}Cap{season.SeasonID}", captainDiscordID + season.SeasonID);
            var player = await AddUser($"{name}Player{season.SeasonID}");
            var team = Team.Drafted(season.SeasonID, name, captain.Id, 1);
            team.Draft(player.Id);
            Context.Teams.Add(team);
            await Context.SaveChangesAsync();
            team.SetCaptain(captain.Id);
            await Context.SaveChangesAsync();
            return team;
        }
        _reds = await AddTeam("Reds", 5000);
        _blues = await AddTeam("Blues", 6000);
        _season = new TradeSeason(season, RostersOpen: true, ReachedPlayoffs: false, Now);
    }

    private static int CaptainOf(Team team) => team.Captain.UserID;

    private static int PlayerOf(Team team) => team.Picks.Single().UserID;

    private async Task<Trade> Offered()
    {
        var trade = Trade.Offer(_season, _reds, PlayerOf(_reds), _blues, PlayerOf(_blues), CaptainOf(_reds)).Trade!;
        Context.Trades.Add(trade);
        await Context.SaveChangesAsync();
        return trade;
    }

    private async Task<List<(string Kind, string? Group, string Content)>> Queued()
    {
        await Context.SaveChangesAsync();
        return [.. (await Context.Outbox.AsNoTracking().OrderBy(m => m.Id).ToListAsync())
            .Select(m => (m.Kind, m.GroupKey, JsonElement.Parse(m.Payload).EnumerateObject().Single(p => p.Name.Equals("content", StringComparison.OrdinalIgnoreCase)).Value.GetString()!))];
    }

    private static OutboxMessage Message(string kind, object payload, int attempts = 1) => new()
    {
        Kind = kind,
        Payload = JsonSerializer.Serialize(payload, payload.GetType(), OutboxJson.Options),
        Attempts = attempts,
    };

    private TradePostHandler PostHandler(ulong trades = Trades)
        => new(_discord, Microsoft.Extensions.Options.Options.Create(new DiscordOptions { TradesChannel = trades, ReschedulesChannel = Reschedules }));

    [Test]
    public async Task AnOffer_AsksTheOtherCaptain_NamingThePlayersWithoutMentioningThem()
    {
        var trade = await Offered();

        await _posts.Handle(new TradeOffered(trade), [], CancellationToken.None);

        var (kind, group, content) = (await Queued()).Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((kind, group), Is.EqualTo((TradeOutbox.Post, TradeOutbox.Group(trade.TradeID))));
            Assert.That(content, Does.Contain("Reds offers RedsPlayer").And.Contain("of Blues").And.Contain($"https://grif.test/season/{trade.SeasonID}/trades"));
            Assert.That(content, Does.EndWith($"<@{6000 + trade.SeasonID}>, do you accept it?"));
        }
    }

    [Test]
    public async Task AnAcceptedTrade_EndsTheOffersPost_AndAsksStaff_ThenAnApprovedOne_TellsTheDraftChannel()
    {
        var trade = await Offered();
        trade.Answer(true, CaptainOf(_blues), _season);
        await _posts.Handle(new TradeChanged(trade), [], CancellationToken.None);
        trade.Decide(true, (await AddUser("Staff")).Id, null, _season);
        await _posts.Handle(new TradeChanged(trade), [], CancellationToken.None);

        var queued = await Queued();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(queued.Select(q => q.Kind), Is.EqualTo(AcceptedThenApproved));
            Assert.That(queued[0].Content, Does.EndWith("Accepted by both captains."));
            Assert.That(queued[1].Content, Does.EndWith("Both captains agree: a commissioner decides it."));
            Assert.That(queued[2].Content, Does.EndWith("Approved."));
            Assert.That(queued[3].Content, Is.EqualTo($"<@{5000 + trade.SeasonID}>, your trade #{trade.TradeID}: Approved."));
            Assert.That(queued[4].Content, Does.Match("^\\*\\*Trade:\\*\\* RedsPlayer\\d+ moves from Reds to Blues, and BluesPlayer\\d+ from Blues to Reds$"));
        }
    }

    [Test]
    public async Task ThePost_IsEnded_LongAfterItsOutboxRowIsGone()
    {
        var trade = await Offered();
        var posted = Substitute.For<IDiscordRestMessage>();
        posted.Id.Returns(PostID);
        _discord.SendMessageAsync(Trades, Arg.Any<MessageProperties>(), Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>()).Returns(posted);
        await PostHandler().HandleAsync(Message(TradeOutbox.Post, new TradePostPayload(trade.TradeID, "Offer", TradeButtons.Answer)), Context, CancellationToken.None);
        await Context.SaveChangesAsync();

        // No outbox row of the post is left: sent ones are cleaned up after a week
        await new TradeCloseHandler(_discord).HandleAsync(Message(TradeOutbox.Close, new TradeClosePayload(trade.TradeID, "Declined.")), Context, CancellationToken.None);

        await _discord.Received(1).ModifyMessageAsync(Trades, PostID, Arg.Any<Action<IDiscordMessageOptions>>(), Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task TheOfferingCaptain_IsMentioned_WhenTheirTradeMoves()
    {
        var mention = $"<@{5000 + _season.Season.SeasonID}>";
        var declined = await Offered();
        declined.Answer(false, CaptainOf(_blues), _season);
        await _posts.Handle(new TradeChanged(declined), [], CancellationToken.None);
        var accepted = await Offered();
        accepted.Answer(true, CaptainOf(_blues), _season);
        await _posts.Handle(new TradeChanged(accepted), [], CancellationToken.None);
        accepted.Decide(true, (await AddUser("Staff")).Id, null, _season);
        await _posts.Handle(new TradeChanged(accepted), [], CancellationToken.None);

        var posts = (await Queued()).Where(q => q.Kind == TradeOutbox.Post).Select(q => q.Content).ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(posts, Has.Count.EqualTo(3), "declined, accepted, approved");
            Assert.That(posts, Has.All.Contain(mention));
        }
    }

    [Test]
    public async Task ATradeThatComesToNothing_SaysHow()
    {
        var declined = await Offered();
        declined.Answer(false, CaptainOf(_blues), _season);
        var withdrawn = await Offered();
        withdrawn.Withdraw(CaptainOf(_reds), Now);
        var rejected = await Offered();
        rejected.Answer(true, CaptainOf(_blues), _season);
        rejected.Decide(false, (await AddUser("Staff")).Id, "Too late in the season", _season);
        foreach (var trade in new[] { declined, withdrawn, rejected })
            await _posts.Handle(new TradeChanged(trade), [], CancellationToken.None);

        Assert.That((await Queued()).Where(q => q.Kind == TradeOutbox.Close).Select(q => q.Content.Split('\n')[^1]), Is.EqualTo(Ends));
    }

    [Test]
    public async Task ASeasonNotAnnouncedYet_PostsNothing()
    {
        await Seed(publicAt: null, startsIn: 20);
        var trade = await Offered();

        await _posts.Handle(new TradeOffered(trade), [], CancellationToken.None);
        await _posts.Handle(new TradeChanged(trade), [], CancellationToken.None);

        Assert.That(await Queued(), Is.Empty);
    }

    private List<MessageProperties> RecordSent()
    {
        var sent = new List<MessageProperties>();
        var posted = Substitute.For<IDiscordRestMessage>();
        posted.Id.Returns(PostID);
        _discord.SendMessageAsync(Trades, Arg.Do<MessageProperties>(sent.Add), Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>()).Returns(posted);
        return sent;
    }

    [TestCase(TradeButtons.Answer)]
    [TestCase(TradeButtons.Decide)]
    public async Task ThePost_GoesToTheTradesChannel_WithItsButtons_AndMentionsOneUserAtMost(TradeButtons buttons)
    {
        var sent = RecordSent();
        var trade = await Offered();
        if (buttons is TradeButtons.Decide)
            trade.Answer(true, CaptainOf(_blues), _season);

        var outcome = await PostHandler().HandleAsync(Message(TradeOutbox.Post, new TradePostPayload(trade.TradeID, "Offer by @everyone", buttons, 5001)), Context, CancellationToken.None);

        var row = (ActionRowProperties)sent.Single().Components!.Single();
        var mentions = sent.Single().AllowedMentions!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(outcome, Is.EqualTo(OutboxOutcome.Done));
            Assert.That(row.Components.Cast<ButtonProperties>().Select(b => b.CustomId.Split(':')[0]), Is.EqualTo(buttons is TradeButtons.Answer ? AnswerButtons : DecideButtons));
            Assert.That((trade.DiscordChannelID, trade.DiscordMessageID), Is.EqualTo(((ulong?)Trades, (ulong?)PostID)));
            Assert.That(mentions.Everyone, Is.False);
            Assert.That(mentions.AllowedUsers, Is.EqualTo(OnlyTheCaptain));
            Assert.That(mentions.AllowedRoles ?? [], Is.Empty);
        }
    }

    [Test]
    public async Task ThePost_ForWhoOfferedIt_HasNoButtons_AndIsNotTheOneToEnd()
    {
        var sent = RecordSent();
        var trade = await Offered();
        trade.Answer(false, CaptainOf(_blues), _season);

        await PostHandler().HandleAsync(Message(TradeOutbox.Post, new TradePostPayload(trade.TradeID, "Declined.", TradeButtons.None)), Context, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(sent.Single().Components, Is.Null);
            Assert.That(sent.Single().AllowedMentions!.AllowedUsers ?? [], Is.Empty);
            Assert.That(trade.DiscordMessageID, Is.Null);
        }
    }

    [Test]
    public async Task ThePost_IsNotSent_WithNoChannel_NorOnceTheTradeMovedOnOrIsGone()
    {
        var trade = await Offered();
        var offer = Message(TradeOutbox.Post, new TradePostPayload(trade.TradeID, "Offer", TradeButtons.Answer));
        await PostHandler(0).HandleAsync(offer, Context, CancellationToken.None);
        trade.Withdraw(CaptainOf(_reds), Now);
        await PostHandler().HandleAsync(offer, Context, CancellationToken.None);
        await PostHandler().HandleAsync(Message(TradeOutbox.Post, new TradePostPayload(999, "Offer", TradeButtons.Decide)), Context, CancellationToken.None);

        await _discord.DidNotReceive().SendMessageAsync(Arg.Any<ulong>(), Arg.Any<MessageProperties>(), Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ThePost_FoundOnARetry_IsKept_ToBeEndedThoughTheTradeMovedOn()
    {
        var me = Substitute.For<IDiscordCurrentUser>();
        me.Id.Returns(BotID);
        _discord.GetCurrentUserAsync(Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>()).Returns(me);
        var posted = Substitute.For<IDiscordRestMessage>();
        posted.Author.Id.Returns(BotID);
        posted.Content.Returns("Offer");
        posted.Id.Returns(PostID);
        _discord.GetMessagesAsync(Trades, Arg.Any<PaginationProperties<ulong>>(), Arg.Any<RestRequestProperties>()).Returns(_ => new[] { posted }.ToAsyncEnumerable());
        var trade = await Offered();
        trade.Withdraw(CaptainOf(_reds), Now);

        await PostHandler().HandleAsync(Message(TradeOutbox.Post, new TradePostPayload(trade.TradeID, "Offer", TradeButtons.Answer), attempts: 2), Context, CancellationToken.None);

        Assert.That(trade.DiscordMessageID, Is.EqualTo((ulong?)PostID));
        await _discord.DidNotReceive().SendMessageAsync(Arg.Any<ulong>(), Arg.Any<MessageProperties>(), Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>());
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ATradeThatGoesWithItsTeam_HasItsPostEnded_OrLeavesADeletedOneBe(bool deleted)
    {
        var trade = await Offered();
        trade.PostedAs(Trades, PostID);
        trade.Remove();
        await _posts.Handle(new TradeRemoved(trade), [], CancellationToken.None);
        Context.Trades.Remove(trade);
        await Context.SaveChangesAsync();
        var queued = await Context.Outbox.AsNoTracking().SingleAsync();
        if (deleted)
            _discord.ModifyMessageAsync(Trades, PostID, Arg.Any<Action<IDiscordMessageOptions>>(), Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>())
                .ThrowsAsync(new RestException(System.Net.HttpStatusCode.NotFound, "Not Found", new RestError(10008, "Unknown Message", null)));

        var outcome = await new TradeCloseHandler(_discord).HandleAsync(queued, Context, CancellationToken.None);

        Assert.That(outcome, Is.EqualTo(OutboxOutcome.Done));
        await _discord.Received(1).ModifyMessageAsync(Trades, PostID, Arg.Any<Action<IDiscordMessageOptions>>(), Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ANewCaptain_EndsThePost_AndADoneTradeThatGoesHasNothingToEnd()
    {
        var trade = await Offered();
        trade.CaptainReplaced(Now);
        await _posts.Handle(new TradeChanged(trade), [], CancellationToken.None);
        await _posts.Handle(new TradeRemoved(trade), [], CancellationToken.None);

        var (kind, _, content) = (await Queued()).Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(kind, Is.EqualTo(TradeOutbox.Close));
            Assert.That(content, Does.EndWith("Closed: one of the teams has a new captain, so it needs a new offer."));
        }
    }

    [Test]
    public async Task TheEnd_OfATradeWithNoPost_IsDone_AndAFailedPostHoldsNothingUp()
    {
        var handler = new TradeCloseHandler(_discord);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await handler.HandleAsync(Message(TradeOutbox.Close, new TradeClosePayload(7, "Declined.")), Context, CancellationToken.None), Is.EqualTo(OutboxOutcome.Done));
            Assert.That(_discord.ReceivedCalls(), Is.Empty);
            Assert.That((handler.DeadLetterSkipsGroup, PostHandler().DeadLetterSkipsGroup), Is.EqualTo((false, false)));
        }
    }
}
