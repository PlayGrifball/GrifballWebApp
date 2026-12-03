using DiscordInterface.Generated;
using GrifballWebApp.Application.Discord;
using GrifballWebApp.Application.Extensions;
using GrifballWebApp.Application.HaloInfinite;
using GrifballWebApp.Application.Matchmaking;
using GrifballWebApp.Application.Queries;
using GrifballWebApp.Domain.LateLeague;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Infrastructure;
using GrifballWebApp.Infrastructure.Matchmaking;
using GrifballWebApp.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NetCord.Rest;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using User = GrifballWebApp.Domain.Players.User;

namespace GrifballWebApp.Infrastructure.Test;

/// <summary>
/// QueueService.Go, on a real (temp-file SQLite) GrifballContext with the real QueueRepository and ContextOutbox: no
/// database server, host or network. Vote-decided and reported-match endings (FinishMatch, MatchResults)
/// need a Halo match correlation this doesn't set up, and stay uncovered here; everything else of a tick is.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class QueueServiceTests : SqliteContextFixture
{
    private const ulong QueueChannel = 111UL;
    private const ulong BotId = 1UL;
    private static readonly ulong[] DeletedMessageIds = [11, 14];
    private static readonly string[] MatchAnnouncementSteps = [MatchOutbox.CreatedPost, MatchOutbox.ThreadCreate, MatchOutbox.ThreadInvite, MatchOutbox.VotePost];

    private IDiscordRestClient _discord = null!;
    private DiscordOptions _options = null!;
    private int _seq;

    [SetUp]
    public void SetUp()
    {
        _discord = Substitute.For<IDiscordRestClient>();
        var me = Substitute.For<IDiscordCurrentUser>();
        me.Id.Returns(BotId);
        _discord.GetCurrentUserAsync(Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>()).Returns(me);
        _discord.GetMessagesAsync(Arg.Any<ulong>(), Arg.Any<PaginationProperties<ulong>>(), Arg.Any<RestRequestProperties>())
            .Returns(_ => AsyncEnumerable.Empty<IDiscordRestMessage>());
        var sent = Substitute.For<IDiscordRestMessage>();
        sent.Id.Returns(77UL);
        _discord.SendMessageAsync(Arg.Any<ulong>(), Arg.Any<MessageProperties>(), Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>()).Returns(sent);

        _options = new DiscordOptions { QueueChannel = QueueChannel, MatchPlayers = 2 };
    }

    /// <summary>With the app's domain events: the matches' Discord posts are queued as their changes commit.</summary>
    protected override GrifballContext CreateContext() =>
        new(new DbContextOptionsBuilder<GrifballContext>().UseGrifballDatabase(DatabaseProvider.Sqlite, ConnectionString)
            .AddInterceptors(AppDomainEvents.Interceptor(() => Context)).Options);

    private QueueService Service(IQueueRepository? repository = null, IDataPullService? dataPullService = null, TimeProvider? time = null) => new(
        NullLogger<QueueService>.Instance, Options.Create(_options), repository ?? new QueueRepository(Context), _discord, Context,
        dataPullService ?? Substitute.For<IDataPullService>(), new ContextOutbox(Context), time);

    private async Task<List<User>> SeedUsers(int count)
    {
        var users = new List<User>();
        for (var i = 0; i < count; i++)
        {
            var n = ++_seq;
            users.Add(User.Seed(userName: $"user{n}", xboxUser: GrifballWebApp.Domain.Players.XboxUser.FromXbox(1000 + n, $"gt{n}")));
        }
        Context.Users.AddRange(users);
        await Context.SaveChangesAsync();
        return users;
    }

    private async Task QueuePlayers(IEnumerable<User> users)
    {
        Context.QueuedPlayer.AddRange(users.Select((u, i) => QueuedPlayer.Seed(u.Id, DateTime.UtcNow.AddMinutes(-10 + i))));
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
    }

    private async Task<MatchedMatch> SeedActiveMatch(IEnumerable<User> home, IEnumerable<User> away, ulong? threadId = null)
    {
        var match = MatchedMatch.Start(home.Select(u => u.Id), away.Select(u => u.Id));
        ((IHasDomainEvents)match).ClearDomainEvents(); // Made before this test: announced or not as the test sets it up
        if (threadId is { } thread)
        {
            match.AttachThread(thread);
            match.PostVoteMessage(4242UL);
        }
        Context.MatchedMatches.Add(match);
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
        return match;
    }

    private static IDiscordRestMessage FakeMessage(ulong id, ulong author, string title, DateTimeOffset createdAt)
    {
        var m = Substitute.For<IDiscordRestMessage>();
        m.Id.Returns(id);
        m.Author.Id.Returns(author);
        m.CreatedAt.Returns(createdAt);
        var e = Substitute.For<IDiscordEmbed>();
        e.Title.Returns(title);
        m.Embeds.Returns([e]);
        return m;
    }

    [Test]
    public void Constructor_NoQueueChannelConfigured_Throws()
    {
        var options = Options.Create(new DiscordOptions());
        Assert.That(() => new QueueService(NullLogger<QueueService>.Instance, options, new QueueRepository(Context), _discord, Context,
            Substitute.For<IDataPullService>(), new ContextOutbox(Context)), Throws.Exception.With.Message.EqualTo("Discord:QueueChannel is not set"));
    }

    [Test]
    public async Task Go_NoExistingMessage_SendsANewOne()
    {
        await Service().Go(CancellationToken.None);

        await _discord.Received(1).SendMessageAsync(QueueChannel, Arg.Is<MessageProperties>(m => m.Content == QueueService.QueueEmbedTitle),
            Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Go_OneExistingMessage_ModifiesItInstead()
    {
        var existing = FakeMessage(10UL, BotId, QueueService.QueueEmbedTitle, DateTimeOffset.UtcNow);
        _discord.GetMessagesAsync(QueueChannel, Arg.Any<PaginationProperties<ulong>>(), Arg.Any<RestRequestProperties>())
            .Returns(_ => new[] { existing }.ToAsyncEnumerable());

        await Service().Go(CancellationToken.None);

        var modify = _discord.ReceivedCalls().SingleOrDefault(c => c.GetMethodInfo().Name == nameof(IDiscordRestClient.ModifyMessageAsync));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(modify, Is.Not.Null);
            Assert.That(modify!.GetArguments()[0], Is.EqualTo(QueueChannel));
            Assert.That(modify.GetArguments()[1], Is.EqualTo(10UL));
        }
        await _discord.DidNotReceive().SendMessageAsync(QueueChannel, Arg.Any<MessageProperties>(), Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Go_SeveralExistingMessages_DeletesAllButTheNewest()
    {
        var now = DateTimeOffset.UtcNow;
        var messages = new[]
        {
            FakeMessage(11UL, BotId, "Late League Queue", now.AddMinutes(-5)),
            FakeMessage(10UL, BotId, "Matchmaking Queue", now.AddMinutes(-1)),
            FakeMessage(12UL, 2UL, "Matchmaking Queue", now),
            FakeMessage(14UL, BotId, "Matchmaking Queue", now.AddMinutes(-9)),
        };
        _discord.GetMessagesAsync(QueueChannel, Arg.Any<PaginationProperties<ulong>>(), Arg.Any<RestRequestProperties>())
            .Returns(_ => messages.ToAsyncEnumerable());

        await Service().Go(CancellationToken.None);

        await _discord.Received(1).DeleteMessagesAsync(QueueChannel, Arg.Is<IEnumerable<ulong>>(ids => ids.OrderBy(x => x).SequenceEqual(DeletedMessageIds)),
            Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Go_EnoughPlayersQueued_CreatesAMatch_RemovesThemFromTheQueue_AndAnnouncesInOrder()
    {
        var players = await SeedUsers(2);
        await QueuePlayers(players);

        await Service().Go(CancellationToken.None);

        var match = await Context.MatchedMatches.SingleAsync();
        var queued = await Context.Outbox.OrderBy(x => x.Sequence).ToListAsync();
        var stillQueued = await Context.QueuedPlayer.ToListAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(stillQueued, Is.Empty);
            Assert.That(queued.Select(x => x.Kind), Is.EqualTo(MatchAnnouncementSteps));
            Assert.That(queued.Select(x => x.GroupKey), Is.All.EqualTo(MatchOutbox.Group(match.Id)));
        }
    }

    [Test]
    public async Task Go_LowPriorityPlayer_WaitsWhileOthersFillTheMatch()
    {
        var players = await SeedUsers(3);
        players[0].SetLowPriority(1, _options.LateLeagueRules());
        await Context.SaveChangesAsync();
        await QueuePlayers(players); // The low priority player queued first

        await Service().Go(CancellationToken.None);

        var match = await Context.MatchedMatches.Include(m => m.HomeTeam.Players).Include(m => m.AwayTeam.Players).SingleAsync();
        var stillQueued = await Context.QueuedPlayer.Select(x => x.UserID).ToListAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(match.Players.Select(p => p.UserID), Is.EquivalentTo(new[] { players[1].Id, players[2].Id }));
            Assert.That(stillQueued, Is.EqualTo(new[] { players[0].Id }));
        }
    }

    [Test]
    public async Task Go_QueueMessage_ListsPlayersInMatchingOrder_AndMarksLowPriority()
    {
        _options.MatchPlayers = 4; // Too few queued to make a match: all three stay listed
        var players = await SeedUsers(3);
        players[0].SetLowPriority(1, _options.LateLeagueRules());
        await Context.SaveChangesAsync();
        await QueuePlayers(players); // The low priority player queued first

        await Service().Go(CancellationToken.None);

        var sent = _discord.ReceivedCalls().Single(c => c.GetMethodInfo().Name == nameof(IDiscordRestClient.SendMessageAsync)).GetArguments();
        var lines = ((MessageProperties)sent[1]!).Embeds!.First().Fields!.Single().Value!.Split('\n');
        using (Assert.EnterMultipleScope())
        {
            Assert.That(lines, Has.Length.EqualTo(3));
            Assert.That(lines[0], Does.StartWith($"1. {players[1].ToDisplayName()}").And.Not.Contain("low priority"));
            Assert.That(lines[1], Does.StartWith($"2. {players[2].ToDisplayName()}").And.Not.Contain("low priority"));
            Assert.That(lines[2], Does.StartWith($"3. {players[0].ToDisplayName()}").And.Contain("low priority"));
        }
    }

    [Test]
    public async Task Go_BannedPlayerInTheQueue_IsDroppedAndNotMatched()
    {
        var now = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
        var players = await SeedUsers(3);
        // A ban given after the spot was taken (the join checked none), one that ended, and one for a time still running
        Context.PlayerStrikes.Add(PlayerStrike.Give(players[0].Id, "No show", now.UtcDateTime.AddHours(-1), players[1].Id, StrikeBan.UntilLifted));
        Context.PlayerStrikes.Add(PlayerStrike.Give(players[1].Id, "Old", now.UtcDateTime.AddDays(-3), players[2].Id, StrikeBan.For(TimeSpan.FromHours(1))));
        await Context.SaveChangesAsync();
        await QueuePlayers(players);

        await Service(time: new FakeTimeProvider(now)).Go(CancellationToken.None);

        var match = await Context.MatchedMatches.Include(m => m.HomeTeam.Players).Include(m => m.AwayTeam.Players).SingleAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(match.Players.Select(p => p.UserID), Is.EquivalentTo(new[] { players[1].Id, players[2].Id }), "The banned player is not matched; an ended ban holds no more");
            Assert.That(await Context.QueuedPlayer.AnyAsync(), Is.False, "The banned spot is gone with the matched ones");
        }
    }

    [Test]
    public async Task Go_StrikeMovedOntoAQueuedPlayerByAMerge_KeepsThemOutOfAMatch()
    {
        var now = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
        var players = await SeedUsers(3);
        var strike = PlayerStrike.Give(players[2].Id, "No show", now.UtcDateTime.AddHours(-1), players[1].Id, StrikeBan.UntilLifted);
        Context.PlayerStrikes.Add(strike);
        await Context.SaveChangesAsync();
        strike.ReassignTo(players[0].Id); // What a merge of the third player into the first does
        await Context.SaveChangesAsync();
        await QueuePlayers(players.Take(2));

        await Service(time: new FakeTimeProvider(now)).Go(CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Context.MatchedMatches.AnyAsync(), Is.False, "One player left once the banned one is dropped: no match");
            Assert.That(await Context.QueuedPlayer.Select(x => x.UserID).ToListAsync(), Is.EqualTo(new[] { players[1].Id }));
        }
    }

    [Test]
    public async Task Go_FewerPlayersThanAMatchNeeds_QueuesNoMatch()
    {
        await QueuePlayers(await SeedUsers(1));

        await Service().Go(CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Context.MatchedMatches.AnyAsync(), Is.False);
            Assert.That(await Context.QueuedPlayer.CountAsync(), Is.EqualTo(1));
        }
    }

    [Test]
    public async Task Go_QueuedPlayerAndAnActiveMatch_TheQueueMessageShowsBoth_WithTheirRank()
    {
        var queued = await SeedUsers(1);
        await QueuePlayers(queued);
        Context.Ranks.Add(Rank.Create("Bronze", 0, "#CD7F32", "Starting out", []));
        await Context.SaveChangesAsync();
        var home = await SeedUsers(1);
        var away = await SeedUsers(1);
        var match = await SeedActiveMatch(home, away);

        await Service().Go(CancellationToken.None);

        var sent = _discord.ReceivedCalls().Single(c => c.GetMethodInfo().Name == nameof(IDiscordRestClient.SendMessageAsync)).GetArguments();
        var message = (MessageProperties)sent[1]!;
        var embeds = message.Embeds!.ToList();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(embeds[0].Description, Does.Contain("1 players in queue"));
            Assert.That(embeds[0].Fields!.Single().Value, Does.Contain("[Bronze]"));
            Assert.That(embeds.Any(e => e.Title == "Active Matches"), Is.True);
            Assert.That(embeds.Any(e => e.Title == $"Match #{match.Id}"), Is.True);
        }
    }

    [Test]
    public async Task Go_ActiveMatchWithNoAnnouncementQueued_QueuesOneAsMayBePosted()
    {
        var home = await SeedUsers(1);
        var away = await SeedUsers(1);
        var match = await SeedActiveMatch(home, away);

        await Service().Go(CancellationToken.None);

        var queued = await Context.Outbox.Where(x => x.GroupKey == MatchOutbox.Group(match.Id)).OrderBy(x => x.Sequence).ToListAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(queued.Select(x => x.Kind), Is.EqualTo(MatchAnnouncementSteps));
            Assert.That(queued[0].Payload, Does.Contain("\"mayBePosted\":true"), "Found announced by an older version of the app, looked for again");
        }
    }

    [Test]
    public async Task Go_ActiveMatchAlreadyAnnounced_QueuesNothingMore()
    {
        var home = await SeedUsers(1);
        var away = await SeedUsers(1);
        await SeedActiveMatch(home, away, threadId: 999UL);

        await Service().Go(CancellationToken.None);

        Assert.That(await Context.Outbox.AnyAsync(), Is.False, "Already announced (its vote message is posted): nothing queued again");
    }

    [Test]
    public async Task Go_TheSaveFails_RollsBackTheMatch()
    {
        var players = await SeedUsers(2);
        await QueuePlayers(players);
        Context.SavingChanges += (_, _) =>
        {
            if (Context.ChangeTracker.Entries<OutboxMessage>().Any(x => x.State == EntityState.Added))
                throw new InvalidOperationException("database down");
        };

        Assert.That(async () => await Service().Go(CancellationToken.None), Throws.InstanceOf<InvalidOperationException>());

        Context.ChangeTracker.Clear();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Context.MatchedMatches.AnyAsync(), Is.False, "Rolled back along with the outbox save that failed");
            Assert.That(await Context.QueuedPlayer.CountAsync(), Is.EqualTo(2), "Still queued: the match was rolled back too");
        }
    }

    [Test]
    public async Task Go_AMatchDecidedByVote_RecordsWhatItDidToEachPlayersMmr_GainedPositiveAndLostNegative()
    {
        var home = await SeedUsers(2);
        var away = await SeedUsers(2);
        var before = home.Concat(away).ToDictionary(u => u.Id, u => u.MMR);
        var seeded = await SeedActiveMatch(home, away, threadId: 999UL);
        var match = await Context.MatchedMatches.WithPlayersAndVotes().SingleAsync(m => m.Id == seeded.Id);
        foreach (var voter in new[] { home[0], home[1], away[0] })
            match.VoteForWinner(voter.Id, WinnerVote.Home);
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();

        await Service().Go(CancellationToken.None);

        Context.ChangeTracker.Clear();
        var decided = await Context.MatchedMatches.AsNoTracking().Include(m => m.HomeTeam.Players).Include(m => m.AwayTeam.Players).SingleAsync();
        var after = await Context.Users.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.MMR);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(decided.Status, Is.EqualTo(MatchedMatchStatus.VoteDecided));
            Assert.That(decided.HomeTeam.Players.Select(p => p.MmrChange), Is.All.GreaterThan(0), "The winners gained");
            Assert.That(decided.AwayTeam.Players.Select(p => p.MmrChange), Is.All.LessThan(0), "The losers lost");
            Assert.That(decided.HomeTeam.Players.Concat(decided.AwayTeam.Players).All(p => p.MmrChange == after[p.UserID] - before[p.UserID]), Is.True,
                "Each is what the player's MMR changed by");
        }
    }

    [Test]
    public async Task UpdateThreadMessage_NoVotesYet_HasNoVotesEmbed()
    {
        var home = await SeedUsers(1);
        var away = await SeedUsers(1);
        var match = await SeedActiveMatch(home, away, threadId: 999UL);

        await Service().UpdateThreadMessage(match, Context, _discord);

        var call = _discord.ReceivedCalls().Single(c => c.GetMethodInfo().Name == nameof(IDiscordRestClient.ModifyMessageAsync));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(call.GetArguments()[0], Is.EqualTo(999UL));
            Assert.That(call.GetArguments()[1], Is.EqualTo(4242UL));
        }
    }

    [Test]
    public async Task UpdateThreadMessage_NoThreadYet_DoesNothing()
    {
        var home = await SeedUsers(1);
        var away = await SeedUsers(1);
        var match = MatchedMatch.Start(home.Select(x => x.Id), away.Select(x => x.Id));
        Context.MatchedMatches.Add(match);
        await Context.SaveChangesAsync();

        await Service().UpdateThreadMessage(match, Context, _discord);

        Assert.That(_discord.ReceivedCalls(), Is.Empty);
    }

    [Test]
    public async Task UpdateThreadMessage_NullMatch_DoesNothing()
    {
        await Service().UpdateThreadMessage(null, Context, _discord);

        Assert.That(_discord.ReceivedCalls(), Is.Empty);
    }

    [Test]
    public async Task TheRecurringJob_RunsATick()
    {
        var job = new MatchmakingQueueJob(Service(), new GrifballWebApp.Infrastructure.Jobs.RepeatedFailures(TimeProvider.System, NullLogger<GrifballWebApp.Infrastructure.Jobs.RepeatedFailures>.Instance));

        await job.Execute(Substitute.For<Quartz.IJobExecutionContext>());

        await _discord.Received(1).SendMessageAsync(QueueChannel, Arg.Is<MessageProperties>(m => m.Content == QueueService.QueueEmbedTitle),
            Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>());
    }
}
