using System.Text.Json;
using DiscordInterface.Generated;
using GrifballWebApp.Application.Discord;
using GrifballWebApp.Application.LateLeague;
using GrifballWebApp.Domain.Halo;
using GrifballWebApp.Domain.LateLeague;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Infrastructure.Matchmaking;
using GrifballWebApp.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NetCord;
using NetCord.Rest;
using NSubstitute;
using Quartz;

namespace GrifballWebApp.Infrastructure.Test;

/// <summary>
/// A Late League event's start announcement: the job queues one post for each event started, not ended and not announced yet, in
/// the commit that marks it announced, so each is announced once; with no events channel it only marks them. The handler then
/// sends the post: the event's name, what it ranks by, its window and a link, once.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class LateLeagueEventAnnouncementTests : SqliteContextFixture
{
    private const ulong EventsChannel = 555UL;
    private const ulong BotId = 1UL;
    private static readonly DateTime Start = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime End = Start.AddDays(7);

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(Start.AddDays(1)));
    private readonly IDiscordRestClient _discord = Substitute.For<IDiscordRestClient>();

    [SetUp]
    public void SetUp()
    {
        var me = Substitute.For<IDiscordCurrentUser>();
        me.Id.Returns(BotId);
        _discord.GetCurrentUserAsync(Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>()).Returns(me);
        _discord.GetMessagesAsync(Arg.Any<ulong>(), Arg.Any<PaginationProperties<ulong>>(), Arg.Any<RestRequestProperties>())
            .Returns(_ => AsyncEnumerable.Empty<IDiscordRestMessage>());
    }

    private LateLeagueEventAnnouncements Announcements(ulong channel = EventsChannel)
        => new(Context, new ContextOutbox(Context), Options.Create(new DiscordOptions { EventsChannel = channel }), _time);

    private async Task<int> AddEvent(string name, DateTime start, DateTime end, LateLeagueEventMetric metric = LateLeagueEventMetric.Wins, long? medalID = null,
        string? description = null, int minGames = 2)
    {
        var e = LateLeagueEvent.Create(name, description, start, end, metric, minGames, medalID);
        Context.LateLeagueEvents.Add(e);
        await Context.SaveChangesAsync();
        return e.LateLeagueEventID;
    }

    [Test]
    public async Task AStartedEvent_IsQueuedOnceInTheCommitThatMarksItAnnounced()
    {
        var id = await AddEvent("Winter wins", Start, End);

        var first = await Announcements().AnnounceStartedAsync();
        var again = await Announcements().AnnounceStartedAsync();

        var queued = await Context.Outbox.AsNoTracking().ToListAsync();
        var stored = await Context.LateLeagueEvents.AsNoTracking().SingleAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((first, again), Is.EqualTo((1, 0)));
            Assert.That(queued.Select(m => (m.Kind, m.GroupKey)), Is.EqualTo(new[] { (LateLeagueEventOutbox.Announce, (string?)$"lateleague.event:{id}") }));
            Assert.That(JsonSerializer.Deserialize<LateLeagueEventAnnouncePayload>(queued[0].Payload, OutboxJson.Options), Is.EqualTo(new LateLeagueEventAnnouncePayload(id)));
            Assert.That(stored.AnnouncedAt, Is.EqualTo(_time.GetUtcNow().UtcDateTime));
        }
    }

    [Test]
    public async Task AnUpcomingEvent_AnEndedOne_AndOneAlreadyAnnounced_AreLeftAlone()
    {
        await AddEvent("Soon", Start.AddDays(3), Start.AddDays(4));
        await AddEvent("Over", Start.AddDays(-5), Start.AddHours(1));
        var announced = await AddEvent("Done", Start, End);
        (await Context.LateLeagueEvents.SingleAsync(e => e.LateLeagueEventID == announced)).MarkAnnounced(Start);
        await Context.SaveChangesAsync();

        var marked = await Announcements().AnnounceStartedAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(marked, Is.Zero);
            Assert.That(await Context.Outbox.AnyAsync(), Is.False);
            Assert.That((await Context.LateLeagueEvents.AsNoTracking().OrderBy(e => e.LateLeagueEventID).ToListAsync()).Select(e => e.AnnouncedAt),
                Is.EqualTo(new DateTime?[] { null, null, Start }));
        }
    }

    [Test]
    public async Task WithNoEventsChannel_NothingIsQueued_ButTheEventIsMarkedAnnounced()
    {
        await AddEvent("Winter wins", Start, End);

        var marked = await Announcements(channel: 0).AnnounceStartedAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(marked, Is.EqualTo(1));
            Assert.That(await Context.Outbox.AnyAsync(), Is.False);
            Assert.That((await Context.LateLeagueEvents.AsNoTracking().SingleAsync()).AnnouncedAt, Is.Not.Null);
        }
    }

    [Test]
    public async Task EverySuchEventIsAnnounced()
    {
        var later = await AddEvent("Later", Start.AddHours(5), End);
        var earlier = await AddEvent("Earlier", Start, End);

        await Announcements().AnnounceStartedAsync();

        var groups = await Context.Outbox.AsNoTracking().OrderBy(m => m.Sequence).Select(m => m.GroupKey).ToListAsync();
        Assert.That(groups, Is.EquivalentTo(new[] { $"lateleague.event:{earlier}", $"lateleague.event:{later}" }));
    }

    [Test]
    public async Task TheJob_AnnouncesWhatIsDue()
    {
        await AddEvent("Winter wins", Start, End);

        await new LateLeagueEventAnnouncementJob(Announcements(), new GrifballWebApp.Infrastructure.Jobs.RepeatedFailures(TimeProvider.System, Microsoft.Extensions.Logging.Abstractions.NullLogger<GrifballWebApp.Infrastructure.Jobs.RepeatedFailures>.Instance)).Execute(Substitute.For<IJobExecutionContext>());

        Assert.That(await Context.Outbox.CountAsync(), Is.EqualTo(1));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void TheJob_RunsEveryMinute_SkippingMissedTicks_AndIsOffWhileDiscordIs(bool enabled)
    {
        var now = DateTimeOffset.UtcNow;
        var job = LateLeagueEventAnnouncementJob.Definition(enabled);
        var trigger = (ISimpleTrigger)job.DefaultTrigger(now);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(job.Enabled, Is.EqualTo(enabled));
            Assert.That(job.Key, Is.EqualTo(LateLeagueEventAnnouncementJob.Key));
            Assert.That((trigger.RepeatInterval, trigger.RepeatCount, trigger.StartTimeUtc), Is.EqualTo((TimeSpan.FromMinutes(1), -1, now)));
            Assert.That(trigger.MisfireInstructionCode, Is.EqualTo((int)SimpleTriggerMisfireInstruction.NextWithRemainingCount));
        }
    }

    // The handler

    private LateLeagueEventAnnouncementHandler Handler(ulong channel = EventsChannel)
        => new(_discord, Options.Create(new DiscordOptions { EventsChannel = channel }),
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["BaseUrl"] = "https://grifball.example/" }).Build());

    private static OutboxMessage Message(int id, int attempts = 1) => new()
    {
        Kind = LateLeagueEventOutbox.Announce,
        Payload = JsonSerializer.Serialize(new LateLeagueEventAnnouncePayload(id), OutboxJson.Options),
        Attempts = attempts,
        CreatedAt = Start,
    };

    private static string Expected(int id, string ranks = "Wins", string minimum = "a minimum of 2 games", string description = "")
        => $"Late League event **Winter wins** has started!\n{description}Ranked by: {ranks}, with {minimum}\n"
            + $"Games from <t:{new DateTimeOffset(Start).ToUnixTimeSeconds()}> to <t:{new DateTimeOffset(End).ToUnixTimeSeconds()}> count.\nhttps://grifball.example/late-league/events/{id}";

    [Test]
    public async Task TheHandler_PostsTheEventInTheEventsChannel()
    {
        var id = await AddEvent("Winter wins", Start, End);

        var outcome = await Handler().HandleAsync(Message(id), Context, CancellationToken.None);

        Assert.That(outcome, Is.EqualTo(OutboxOutcome.Done));
        await _discord.Received(1).SendMessageAsync(EventsChannel, Arg.Is<MessageProperties>(m => m.Content == Expected(id)),
            Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task TheHandler_NamesAMedalAndKeepsTheDescription()
    {
        Context.MedalTypes.Add(MedalType.Imported(1, "Spree"));
        Context.MedalDifficulties.Add(MedalDifficulty.Imported(1, "Normal"));
        Context.Medals.Add(Medal.Imported(7, "Killing Spree", "5 kills in a row", spriteIndex: 0, sortingWeight: 0, medalDifficultyID: 1, medalTypeID: 1, personalScore: 0));
        await Context.SaveChangesAsync();
        var id = await AddEvent("Winter wins", Start, End, LateLeagueEventMetric.Medal, medalID: 7, description: "Most of them", minGames: 0);

        await Handler().HandleAsync(Message(id), Context, CancellationToken.None);

        await _discord.Received(1).SendMessageAsync(EventsChannel,
            Arg.Is<MessageProperties>(m => m.Content == Expected(id, "Medal: Killing Spree", "no minimum games", "Most of them\n")),
            Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task TheHandler_WithNoChannelOrNoSuchEvent_SendsNothing()
    {
        var id = await AddEvent("Winter wins", Start, End);

        await Handler(channel: 0).HandleAsync(Message(id), Context, CancellationToken.None);
        await Handler().HandleAsync(Message(999), Context, CancellationToken.None);

        await _discord.DidNotReceiveWithAnyArgs().SendMessageAsync(default, default!, default, default);
    }

    [Test]
    public async Task TheHandler_ARetryWhoseEarlierTrySent_SendsNothingMore_AndOneThatFoundNothing_SendsIt()
    {
        var id = await AddEvent("Winter wins", Start, End);
        var posted = Substitute.For<IDiscordRestMessage>();
        posted.Id.Returns(55UL);
        posted.Author.Id.Returns(BotId);
        posted.Content.Returns(Expected(id));
        posted.CreatedAt.Returns(new DateTimeOffset(Start).AddSeconds(2));
        _discord.GetMessagesAsync(EventsChannel, Arg.Any<PaginationProperties<ulong>>(), Arg.Any<RestRequestProperties>())
            .Returns(_ => new[] { posted }.ToAsyncEnumerable());

        await Handler().HandleAsync(Message(id, attempts: 2), Context, CancellationToken.None);
        await _discord.DidNotReceiveWithAnyArgs().SendMessageAsync(default, default!, default, default);

        _discord.GetMessagesAsync(EventsChannel, Arg.Any<PaginationProperties<ulong>>(), Arg.Any<RestRequestProperties>())
            .Returns(_ => AsyncEnumerable.Empty<IDiscordRestMessage>());
        await Handler().HandleAsync(Message(id, attempts: 2), Context, CancellationToken.None);
        await _discord.Received(1).SendMessageAsync(EventsChannel, Arg.Any<MessageProperties>(), Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task TheHandler_ARetry_FindsTheEarlierPostByTheEventsAddress_NotByAllItsText()
    {
        var id = await AddEvent("Winter wins", Start, End);
        var posted = Substitute.For<IDiscordRestMessage>();
        posted.Id.Returns(55UL);
        posted.Author.Id.Returns(BotId);
        posted.Content.Returns($"An earlier wording\nhttps://grifball.example/late-league/events/{id}");
        posted.CreatedAt.Returns(new DateTimeOffset(Start).AddSeconds(2));
        _discord.GetMessagesAsync(EventsChannel, Arg.Any<PaginationProperties<ulong>>(), Arg.Any<RestRequestProperties>())
            .Returns(_ => new[] { posted }.ToAsyncEnumerable());

        await Handler().HandleAsync(Message(id, attempts: 2), Context, CancellationToken.None);

        await _discord.DidNotReceiveWithAnyArgs().SendMessageAsync(default, default!, default, default);
    }

    [Test]
    public async Task TheHandler_NeverPingsAnyone_WhateverStaffWroteInTheDescription()
    {
        var id = await AddEvent("Winter wins", Start, End, description: "@everyone come play");

        await Handler().HandleAsync(Message(id), Context, CancellationToken.None);

        await _discord.Received(1).SendMessageAsync(EventsChannel,
            Arg.Is<MessageProperties>(m => m.AllowedMentions != null && JsonSerializer.Serialize(m.AllowedMentions, (JsonSerializerOptions?)null) == JsonSerializer.Serialize(AllowedMentionsProperties.None, (JsonSerializerOptions?)null)),
            Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task TheHandler_WithoutABaseUrl_CannotMakeTheAddress()
    {
        var id = await AddEvent("Winter wins", Start, End);
        var handler = new LateLeagueEventAnnouncementHandler(_discord, Options.Create(new DiscordOptions { EventsChannel = EventsChannel }), new ConfigurationBuilder().Build());

        Assert.That(async () => await handler.HandleAsync(Message(id), Context, CancellationToken.None), Throws.TypeOf<InvalidOperationException>());
    }

    [Test]
    public void TheHandler_IsTheAnnounceKind_AndIsAddedAsAScopedHandler()
    {
        var services = new ServiceCollection().AddLateLeagueEventOutboxHandlers();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Handler().Kind, Is.EqualTo(LateLeagueEventOutbox.Announce));
            Assert.That(services.Any(d => d.ServiceType == typeof(IOutboxHandler) && d.ImplementationType == typeof(LateLeagueEventAnnouncementHandler)
                && d.Lifetime == ServiceLifetime.Scoped), Is.True);
        }
    }
}
