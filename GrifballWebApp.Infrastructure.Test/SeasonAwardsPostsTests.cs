using System.Text.Json;
using DiscordInterface.Generated;
using GrifballWebApp.Application.Discord;
using GrifballWebApp.Application.Extensions;
using GrifballWebApp.Application.DomainEvents;
using GrifballWebApp.Application.Outbox;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Infrastructure.Events;
using GrifballWebApp.Infrastructure.Outbox;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NetCord.Rest;
using NSubstitute;

namespace GrifballWebApp.Infrastructure.Test;

/// <summary>
/// The events channel's posts about a season's awards (#885): published awards and open voting are queued on the outbox for a season
/// anyone may see only, and sent once to the events channel, with a button to the ballot for the voting; a retry finds the post an
/// earlier try made, and no channel set sends nothing.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class SeasonAwardsPostsTests : SqliteContextFixture
{
    private const ulong EventsChannel = 444UL;
    private const ulong BotId = 1UL;
    private static readonly string[] MvpLines = ["**MVP**: Alpha (12), Bravo"];
    private static readonly string[] BothAwards = ["MVP", "Best Team"];
    private static readonly DateTime Now = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    private readonly IDiscordRestClient _discord = Substitute.For<IDiscordRestClient>();
    private readonly IOutbox _outbox = Substitute.For<IOutbox>();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(Now));

    [SetUp]
    public void SetUp()
    {
        var me = Substitute.For<IDiscordCurrentUser>();
        me.Id.Returns(BotId);
        _discord.GetCurrentUserAsync(Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>()).Returns(me);
        _discord.GetMessagesAsync(Arg.Any<ulong>(), Arg.Any<PaginationProperties<ulong>>(), Arg.Any<RestRequestProperties>())
            .Returns(_ => AsyncEnumerable.Empty<IDiscordRestMessage>());
    }

    private static IConfiguration Configuration() => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["BaseUrl"] = "https://grif.test" }).Build();

    private static IOptions<DiscordOptions> Channel(ulong channel = EventsChannel) => Options.Create(new DiscordOptions { EventsChannel = channel });

    private static OutboxMessage Message<T>(string kind, T payload, int attempts = 1) => new()
    {
        Kind = kind,
        Payload = JsonSerializer.Serialize(payload, OutboxJson.Options),
        Attempts = attempts,
        CreatedAt = Now,
    };


    private void BotPostedWith(string content, string description)
    {
        var embed = Substitute.For<IDiscordEmbed>();
        embed.Description.Returns(description);
        var message = Substitute.For<IDiscordRestMessage>();
        message.Id.Returns(56UL);
        message.Author.Id.Returns(BotId);
        message.Content.Returns(content);
        message.Embeds.Returns([embed]);
        message.CreatedAt.Returns(new DateTimeOffset(Now).AddSeconds(2));
        _discord.GetMessagesAsync(EventsChannel, Arg.Any<PaginationProperties<ulong>>(), Arg.Any<RestRequestProperties>())
            .Returns(_ => new[] { message }.ToAsyncEnumerable());
    }

    private async Task<Season> AddSeason(bool isPublic)
    {
        var season = Season.Seed(seasonName: "Winter", seasonID: 12);
        // Announced a month ago, or not for another few days
        season = isPublic
            ? season.WithDates(signupsOpen: Now.AddDays(-30), signupsClose: Now.AddDays(-20), draftStart: Now.AddDays(-10), seasonStart: Now.AddDays(10), seasonEnd: Now.AddDays(60), publicAt: Now.AddDays(-40))
            : season.WithDates(signupsOpen: Now.AddDays(10), signupsClose: Now.AddDays(20), draftStart: Now.AddDays(30), seasonStart: Now.AddDays(40), seasonEnd: Now.AddDays(90), publicAt: Now.AddDays(5));
        Context.Seasons.Add(season);
        await Context.SaveChangesAsync();
        return season;
    }

    // ---- queued by the season's events ----

    [Test]
    public async Task PublishedAwards_AreQueuedForTheChannel_ForAPublicSeason()
    {
        var season = await AddSeason(isPublic: true);
        season.GiveAward("MVP", [new SeasonAwardWinner("MVP", "Alpha", 1, null, "12"), new SeasonAwardWinner("MVP", "Bravo", 2, null)]);
        season.PublishAwards(Now.AddDays(100));
        await new SeasonAwardsDiscordPosts(Context, _outbox, _time).Handle(new SeasonAwardsPublished(season, ["MVP"], [1, 2]), [], CancellationToken.None);

        await _outbox.Received(1).EnqueueAsync(EventsOutbox.SeasonAwards,
            Arg.Is<SeasonAwardsAnnouncement>(p => p.SeasonId == 12 && p.Lines.SequenceEqual(MvpLines)),
            EventsOutbox.AwardsGroup(12), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task PublishedAwards_AreNotQueued_ForASeasonNotAnnouncedYet()
    {
        var season = await AddSeason(isPublic: false);
        season.GiveAward("MVP", [new SeasonAwardWinner("MVP", "Alpha", 1, null)]);
        season.PublishAwards(Now.AddDays(100));

        await new SeasonAwardsDiscordPosts(Context, _outbox, _time).Handle(new SeasonAwardsPublished(season, ["MVP"], [1]), [], CancellationToken.None);

        await _outbox.DidNotReceiveWithAnyArgs().EnqueueAsync<SeasonAwardsAnnouncement>(default!, default!, default, default);
    }

    [Test]
    public async Task OpenedVoting_IsQueued_ForAPublicSeason_AndNothingElseThatChangesIs()
    {
        var season = await AddSeason(isPublic: true);
        season.SetUpVoting("MVP", AwardCandidates.Player);
        season.SetUpVoting("Best Team", AwardCandidates.Team);
        season.OpenVoting(Now.AddDays(102), Now.AddDays(100));
        var posts = new AwardVotingDiscordPosts(Context, _outbox, _time);

        await posts.Handle(new AwardVotingChanged(season, AwardVotingChange.SetUp), [], CancellationToken.None);
        await posts.Handle(new AwardVotingChanged(season, AwardVotingChange.ClosingChanged), [], CancellationToken.None);
        await posts.Handle(new AwardVotingChanged(season, AwardVotingChange.Opened), [], CancellationToken.None);

        await _outbox.Received(1).EnqueueAsync(EventsOutbox.AwardVoting,
            Arg.Is<AwardVotingAnnouncement>(p => p.SeasonId == 12 && p.Awards.SequenceEqual(BothAwards) && p.ClosesAt == Now.AddDays(102)),
            EventsOutbox.AwardsGroup(12), Arg.Any<CancellationToken>());
        await _outbox.ReceivedWithAnyArgs(1).EnqueueAsync<AwardVotingAnnouncement>(default!, default!, default, default);
    }

    [Test]
    public async Task ReopenedVoting_IsQueuedAsOpenAgain()
    {
        var season = await AddSeason(isPublic: true);
        season.SetUpVoting("MVP", AwardCandidates.Player);
        season.OpenVoting(Now.AddDays(102), Now.AddDays(100));

        await new AwardVotingDiscordPosts(Context, _outbox, _time).Handle(new AwardVotingChanged(season, AwardVotingChange.Reopened), [], CancellationToken.None);

        await _outbox.Received(1).EnqueueAsync(EventsOutbox.AwardVoting, Arg.Is<AwardVotingAnnouncement>(p => p.Reopened), EventsOutbox.AwardsGroup(12), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task OpenedVoting_IsNotQueued_ForASeasonNotAnnouncedYet()
    {
        var season = await AddSeason(isPublic: false);
        season.SetUpVoting("MVP", AwardCandidates.Player);
        season.OpenVoting(Now.AddDays(102), Now.AddDays(100));

        await new AwardVotingDiscordPosts(Context, _outbox, _time).Handle(new AwardVotingChanged(season, AwardVotingChange.Opened), [], CancellationToken.None);

        await _outbox.DidNotReceiveWithAnyArgs().EnqueueAsync<AwardVotingAnnouncement>(default!, default!, default, default);
    }

    // ---- sent to the events channel ----

    private SeasonAwardsAnnouncementHandler AwardsHandler(ulong channel = EventsChannel) => new(_discord, Channel(channel), Configuration());

    private AwardVotingAnnouncementHandler VotingHandler(ulong channel = EventsChannel) => new(_discord, Channel(channel), Configuration());

    [Test]
    public async Task Awards_AreSentOnce_WithTheirWinnersAndALinkToTheSeason()
    {
        var message = Message(EventsOutbox.SeasonAwards, new SeasonAwardsAnnouncement(12, "Winter", ["**MVP**: Alpha"]));

        var outcome = await AwardsHandler().HandleAsync(message, Context, CancellationToken.None);

        Assert.That(outcome, Is.EqualTo(OutboxOutcome.Done));
        await _discord.Received(1).SendMessageAsync(EventsChannel,
            Arg.Is<MessageProperties>(m => m.Content!.StartsWith("Winter awards: https://grif.test/") && m.Embeds!.Single().Description == "**MVP**: Alpha"),
            Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Awards_AreCutToTheEmbedsLimit()
    {
        var message = Message(EventsOutbox.SeasonAwards, new SeasonAwardsAnnouncement(12, "Winter", [new string('x', 5000)]));

        await AwardsHandler().HandleAsync(message, Context, CancellationToken.None);

        await _discord.Received(1).SendMessageAsync(EventsChannel, Arg.Is<MessageProperties>(m => m.Embeds!.Single().Description!.Length <= 4001), Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task AwardsRetried_WhoseEarlierTrySent_SendNothingMore()
    {
        BotPostedWith("Winter awards: https://grif.test/season/12", "x");

        var outcome = await AwardsHandler().HandleAsync(Message(EventsOutbox.SeasonAwards, new SeasonAwardsAnnouncement(12, "Winter", ["x"]), attempts: 2), Context, CancellationToken.None);

        Assert.That(outcome, Is.EqualTo(OutboxOutcome.Done));
        await _discord.DidNotReceiveWithAnyArgs().SendMessageAsync(default, default!, default, default);
    }

    [Test]
    public async Task Voting_IsSentWithTheAwardsTheClosingTimeAndAButtonToTheBallot()
    {
        var message = Message(EventsOutbox.AwardVoting, new AwardVotingAnnouncement(12, "Winter", ["MVP", "Best Team"], Now.AddDays(2)));

        var outcome = await VotingHandler().HandleAsync(message, Context, CancellationToken.None);

        Assert.That(outcome, Is.EqualTo(OutboxOutcome.Done));
        await _discord.Received(1).SendMessageAsync(EventsChannel,
            Arg.Is<MessageProperties>(m => m.Content!.Contains("/season/12/vote") && m.Embeds!.Single().Description!.Contains("MVP, Best Team") && m.Components!.Count() == 1),
            Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task VotingRetried_WhoseEarlierTrySent_SendsNothingMore_AndOneFindingNothingSendsIt()
    {
        var payload = new AwardVotingAnnouncement(12, "Winter", ["MVP"], Now.AddDays(2));
        await VotingHandler().HandleAsync(Message(EventsOutbox.AwardVoting, payload, attempts: 2), Context, CancellationToken.None);
        await _discord.Received(1).SendMessageAsync(EventsChannel, Arg.Any<MessageProperties>(), Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>());
        _discord.ClearReceivedCalls();

        BotPostedWith("Voting on Winter's awards is open: https://grif.test/season/12/vote", $"Players of the season: choose the winners of MVP.\nVoting closes {Now.AddDays(2).DiscordTimeEmbed()}.");
        await VotingHandler().HandleAsync(Message(EventsOutbox.AwardVoting, payload, attempts: 2), Context, CancellationToken.None);

        await _discord.DidNotReceiveWithAnyArgs().SendMessageAsync(default, default!, default, default);
    }

    [Test]
    public async Task WithNoEventsChannelSet_NothingIsSent()
    {
        await AwardsHandler(channel: 0).HandleAsync(Message(EventsOutbox.SeasonAwards, new SeasonAwardsAnnouncement(12, "Winter", ["x"])), Context, CancellationToken.None);
        await VotingHandler(channel: 0).HandleAsync(Message(EventsOutbox.AwardVoting, new AwardVotingAnnouncement(12, "Winter", ["MVP"], Now)), Context, CancellationToken.None);

        await _discord.DidNotReceiveWithAnyArgs().SendMessageAsync(default, default!, default, default);
    }

    [Test]
    public void EachHandler_HasItsKind()
    {
        Assert.That((AwardsHandler().Kind, VotingHandler().Kind), Is.EqualTo((EventsOutbox.SeasonAwards, EventsOutbox.AwardVoting)));
    }

    [Test]
    public async Task AwardsRetried_AreNotTakenForAnotherAwardsPostOfTheSameSeason()
    {
        BotPostedWith("Winter awards: https://grif.test/season/12", "**Rookie**: Bravo");

        await AwardsHandler().HandleAsync(Message(EventsOutbox.SeasonAwards, new SeasonAwardsAnnouncement(12, "Winter", ["**MVP**: Alpha"]), attempts: 2), Context, CancellationToken.None);

        await _discord.Received(1).SendMessageAsync(EventsChannel, Arg.Any<MessageProperties>(), Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task AwardsRetried_FindTheirOwnPost_ByItsWinnersToo()
    {
        BotPostedWith("Winter awards: https://grif.test/season/12", "**MVP**: Alpha");

        await AwardsHandler().HandleAsync(Message(EventsOutbox.SeasonAwards, new SeasonAwardsAnnouncement(12, "Winter", ["**MVP**: Alpha"]), attempts: 2), Context, CancellationToken.None);

        await _discord.DidNotReceiveWithAnyArgs().SendMessageAsync(default, default!, default, default);
    }
}
