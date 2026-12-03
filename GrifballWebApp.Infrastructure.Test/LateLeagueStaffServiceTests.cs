using System.Text.Json;
using GrifballWebApp.Application.Discord;
using GrifballWebApp.Application.LateLeague;
using GrifballWebApp.Application.Matchmaking;
using GrifballWebApp.Application.Queries;
using GrifballWebApp.Domain.LateLeague;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Infrastructure.Matchmaking;
using GrifballWebApp.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace GrifballWebApp.Infrastructure.Test;

/// <summary>
/// <see cref="LateLeagueStaffService"/> (ending, canceling and swapping a match; adding to, removing from and clearing the queue) on a
/// real (temp-file SQLite) GrifballContext with the app's domain events and outbox: no database server, host or network.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class LateLeagueStaffServiceTests : SqliteContextFixture
{
    private static readonly string[] EndedSteps = [MatchOutbox.EndedPost, MatchOutbox.ThreadClose];
    private static readonly string[] HomeNames = ["gt1", "gt2"];
    private static readonly QueueJoinResult?[] ByTheRules =
    [
        QueueJoinResult.Joined, QueueJoinResult.NoGamertag, QueueJoinResult.InMatch, QueueJoinResult.AlreadyInQueue, QueueJoinResult.Banned, QueueJoinResult.Joined,
    ];
    private static readonly string[] CanceledSteps = [MatchOutbox.CanceledPost, MatchOutbox.ThreadClose];
    private int _seq;

    /// <summary>With the app's domain events: the matches' Discord posts are queued as their changes commit.</summary>
    protected override GrifballContext CreateContext() =>
        new(new DbContextOptionsBuilder<GrifballContext>().UseGrifballDatabase(DatabaseProvider.Sqlite, ConnectionString)
            .AddInterceptors(AppDomainEvents.Interceptor(() => Context)).Options);

    private LateLeagueStaffService Service() => new(Context, new ContextDatabaseLocks(Context), new QueueRepository(Context), Options.Create(new DiscordOptions { KFactor = 32 }));

    private async Task<User> SeedUser(bool gamertag = true)
    {
        var n = ++_seq;
        var user = User.Seed(userName: $"user{n}", xboxUser: gamertag ? XboxUser.FromXbox(1000 + n, $"gt{n}") : null);
        Context.Users.Add(user);
        await Context.SaveChangesAsync();
        return user;
    }

    private async Task<MatchedMatch> SeedMatch(User[] home, User[] away)
    {
        var match = MatchedMatch.Start(home.Select(u => u.Id), away.Select(u => u.Id));
        ((IHasDomainEvents)match).ClearDomainEvents(); // Made before the test
        Context.MatchedMatches.Add(match);
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
        return match;
    }

    private async Task<MatchedMatch> FourPlayerMatch(User[]? home = null, User[]? away = null)
        => await SeedMatch(home ?? [await SeedUser(), await SeedUser()], away ?? [await SeedUser(), await SeedUser()]);

    private async Task Queue(User user, DateTime joinedAt)
    {
        Context.QueuedPlayer.Add(QueuedPlayer.Seed(user.Id, joinedAt));
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
    }

    private async Task<MatchedMatch> Saved(int id)
    {
        Context.ChangeTracker.Clear();
        return await Context.MatchedMatches.AsNoTracking().WithPlayersAndVotes().SingleAsync(m => m.Id == id);
    }

    private async Task<List<int>> Queued()
    {
        Context.ChangeTracker.Clear();
        return await Context.QueuedPlayer.AsNoTracking().OrderBy(q => q.JoinedAt).Select(q => q.UserID).ToListAsync();
    }

    private async Task<List<OutboxMessage>> Posts(int matchId)
    {
        Context.ChangeTracker.Clear();
        return await Context.Outbox.AsNoTracking().Where(x => x.GroupKey == MatchOutbox.Group(matchId)).OrderBy(x => x.Sequence).ToListAsync();
    }

    private static readonly DateTime LongAgo = DateTime.UtcNow.AddHours(-1);

    [Test]
    public async Task DecideAsync_EndsTheMatch_MovesTheMmr_AndPostsItDecidedByStaff()
    {
        var home = new[] { await SeedUser(), await SeedUser() };
        var away = new[] { await SeedUser(), await SeedUser() };
        var match = await SeedMatch(home, away);

        var end = await Service().DecideAsync(match.Id, MatchedSide.Away);

        var saved = await Saved(match.Id);
        Context.ChangeTracker.Clear();
        var users = await Context.Users.AsNoTracking().ToDictionaryAsync(u => u.Id);
        var posts = await Posts(match.Id);
        var ended = JsonSerializer.Deserialize<MatchEndedPayload>(posts.Single(p => p.Kind == MatchOutbox.EndedPost).Payload, OutboxJson.Options)!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(end, Is.EqualTo(new MatchEnd(MatchEndResult.Ended, 0)));
            Assert.That((saved.Status, saved.WinnerSide, saved.MatchID), Is.EqualTo((MatchedMatchStatus.StaffDecided, (MatchedSide?)MatchedSide.Away, (Guid?)null)));
            Assert.That(away.Select(u => (users[u.Id].Wins, users[u.Id].MMR > User.StartingMMR)), Is.All.EqualTo((1, true)));
            Assert.That(home.Select(u => (users[u.Id].Losses, users[u.Id].MMR < User.StartingMMR)), Is.All.EqualTo((1, true)));
            Assert.That(posts.Select(p => p.Kind), Is.EqualTo(EndedSteps));
            Assert.That((ended.WinnerId, ended.ByStaff), Is.EqualTo((1, true)));
            // Each player's MMR change is kept with the game, as a reported or voted one's is (a Late League event adds them up)
            Assert.That(saved.AwayTeam.Players.Select(p => p.MmrChange > 0), Is.All.True);
            Assert.That(saved.HomeTeam.Players.Select(p => p.MmrChange < 0), Is.All.True);
        }
    }

    [Test]
    public async Task DecideAsync_AStaffDecidedGame_CountsAsAGameWonAndLost_ExactlyAsAVoteDecidedOneDoes()
    {
        var match = await FourPlayerMatch();
        await Service().DecideAsync(match.Id, MatchedSide.Home);

        Context.ChangeTracker.Clear();
        var results = await Context.MatchedMatches.VoteResults().ToListAsync();
        var queue = await new MatchmakingStatsService(Context).GetQueueAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(results.Count(r => r.Won), Is.EqualTo(2));
            Assert.That(results.Count(r => !r.Won), Is.EqualTo(2));
            Assert.That((queue.GameCount, queue.VoteDecidedGameCount), Is.EqualTo((1, 1)));
            Assert.That(queue.Players.Select(p => (p.GamesPlayed, p.Wins, p.Losses)).Distinct(), Is.EquivalentTo(new[] { (1, 1, 0), (1, 0, 1) }));
        }
    }

    [Test]
    public async Task DecideAsync_NoSuchMatch_OrOneThatIsOver_ChangesNothing()
    {
        var over = await FourPlayerMatch();
        Assert.That(await Service().CancelAsync(over.Id, requeue: false), Is.EqualTo(new MatchEnd(MatchEndResult.Ended, 0)));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Service().DecideAsync(over.Id, MatchedSide.Home), Is.EqualTo(new MatchEnd(MatchEndResult.NotActive, 0)));
            Assert.That(await Service().DecideAsync(99_999, MatchedSide.Home), Is.EqualTo(new MatchEnd(MatchEndResult.NoSuchMatch, 0)));
            Assert.That((await Saved(over.Id)).Status, Is.EqualTo(MatchedMatchStatus.Canceled));
            Assert.That(await Service().CancelAsync(over.Id, true), Is.EqualTo(new MatchEnd(MatchEndResult.NotActive, 0)));
            Assert.That(await Service().CancelAsync(99_999, false), Is.EqualTo(new MatchEnd(MatchEndResult.NoSuchMatch, 0)));
        }
    }

    [Test]
    public async Task CancelAsync_WithoutRequeue_CallsItOff_AndLeavesTheQueueAlone()
    {
        var match = await FourPlayerMatch();
        var waiting = await SeedUser();
        await Queue(waiting, LongAgo);

        var end = await Service().CancelAsync(match.Id, requeue: false);

        var posts = await Posts(match.Id);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(end, Is.EqualTo(new MatchEnd(MatchEndResult.Ended, 0)));
            Assert.That((await Saved(match.Id)).Status, Is.EqualTo(MatchedMatchStatus.Canceled));
            Assert.That(await Queued(), Is.EqualTo(new[] { waiting.Id }));
            Assert.That(posts.Select(p => p.Kind), Is.EqualTo(CanceledSteps));
        }
    }

    [Test]
    public async Task CancelAsync_WithRequeue_PutsItsPlayersStillInItBackAtTheFront_ExceptTheBanned()
    {
        var home = new[] { await SeedUser(), await SeedUser() };
        var away = new[] { await SeedUser(), await SeedUser() };
        var match = await SeedMatch(home, away);
        var waiting = await SeedUser();
        await Queue(waiting, DateTime.UtcNow.AddMinutes(-5));
        Context.PlayerStrikes.Add(PlayerStrike.Give(away[1].Id, "No show", DateTime.UtcNow, home[0].Id, StrikeBan.UntilLifted));
        await Context.SaveChangesAsync();

        var end = await Service().CancelAsync(match.Id, requeue: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(end, Is.EqualTo(new MatchEnd(MatchEndResult.Ended, 3)));
            Assert.That(await Queued(), Is.EqualTo(new[] { home[0].Id, away[0].Id, home[1].Id, waiting.Id }), "In the order they had, ahead of those queued; the banned one is left out");
        }
    }

    [Test]
    public async Task SwapAsync_MovesThePlayersBetweenTheSides_AndSavesIt()
    {
        var home = new[] { await SeedUser(), await SeedUser() };
        var away = new[] { await SeedUser(), await SeedUser() };
        var match = await SeedMatch(home, away);

        var result = await Service().SwapAsync(match.Id, home[0].Id, away[1].Id);

        var saved = await Saved(match.Id);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(SwapResult.Swapped));
            Assert.That(saved.HomeTeam.Players.Select(p => p.UserID), Is.EquivalentTo(new[] { home[1].Id, away[1].Id }));
            Assert.That(saved.AwayTeam.Players.Select(p => p.UserID), Is.EquivalentTo(new[] { away[0].Id, home[0].Id }));
            Assert.That(saved.Players.Count(), Is.EqualTo(4), "Nobody was dropped");
            Assert.That(saved.Status, Is.EqualTo(MatchedMatchStatus.Active));
        }
    }

    [Test]
    public async Task SwapAsync_ClearsTheSwappedPlayersVote_AndRefusesWhatItCannot()
    {
        var home = new[] { await SeedUser(), await SeedUser() };
        var away = new[] { await SeedUser(), await SeedUser() };
        var match = await SeedMatch(home, away);
        Context.ChangeTracker.Clear();
        var loaded = await Context.MatchedMatches.WithPlayersAndVotes().SingleAsync(m => m.Id == match.Id);
        loaded.VoteForWinner(home[0].Id, WinnerVote.Home);
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();

        var swapped = await Service().SwapAsync(match.Id, home[0].Id, away[0].Id);
        var same = await Service().SwapAsync(match.Id, home[0].Id, away[0].Id);
        var another = await Service().SwapAsync(match.Id, home[1].Id, away[1].Id);
        var strange = await Service().SwapAsync(match.Id, home[1].Id, 99_999);
        var missing = await Service().SwapAsync(99_999, home[1].Id, away[1].Id);

        var saved = await Saved(match.Id);
        using (Assert.EnterMultipleScope())
        {
            Assert.That((swapped, same, another, strange, missing), Is.EqualTo(((SwapResult?)SwapResult.Swapped, (SwapResult?)SwapResult.Swapped, (SwapResult?)SwapResult.Swapped, (SwapResult?)SwapResult.NotAPlayer, (SwapResult?)null)),
                "Swapping back is a swap again; the other two are on opposite sides too");
            Assert.That(saved.MatchedWinnerVotes, Is.Empty, "A vote names a side: the swapped player's is cleared, and saved so");
        }
    }

    [Test]
    public async Task AddToQueueAsync_AddsByTheRulesOfJoining()
    {
        var ok = await SeedUser();
        var noGamertag = await SeedUser(gamertag: false);
        var inMatch = await SeedUser();
        await SeedMatch([inMatch, await SeedUser()], [await SeedUser(), await SeedUser()]);
        var queued = await SeedUser();
        await Queue(queued, LongAgo);
        var banned = await SeedUser();
        Context.PlayerStrikes.Add(PlayerStrike.Give(banned.Id, "Trolling", DateTime.UtcNow, ok.Id, StrikeBan.For(TimeSpan.FromDays(1))));
        var wasBanned = await SeedUser();
        Context.PlayerStrikes.Add(PlayerStrike.Give(wasBanned.Id, "Old", DateTime.UtcNow.AddDays(-3), ok.Id, StrikeBan.For(TimeSpan.FromHours(1))));
        await Context.SaveChangesAsync();

        var results = new[]
        {
            await Service().AddToQueueAsync(ok.Id), await Service().AddToQueueAsync(noGamertag.Id), await Service().AddToQueueAsync(inMatch.Id),
            await Service().AddToQueueAsync(queued.Id), await Service().AddToQueueAsync(banned.Id), await Service().AddToQueueAsync(wasBanned.Id),
        };

        using (Assert.EnterMultipleScope())
        {
            Assert.That(results, Is.EqualTo(ByTheRules));
            Assert.That(await Service().AddToQueueAsync(99_999), Is.Null);
            Assert.That(await Queued(), Is.EquivalentTo(new[] { queued.Id, ok.Id, wasBanned.Id }), "A ban that ended no longer holds");
        }
    }

    [Test]
    public async Task RemoveFromQueueAsync_TakesThePlayerOff_ElseSaysTheyWereNotThere()
    {
        var a = await SeedUser();
        var b = await SeedUser();
        await Queue(a, LongAgo);
        await Queue(b, LongAgo.AddMinutes(1));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Service().RemoveFromQueueAsync(a.Id), Is.True);
            Assert.That(await Service().RemoveFromQueueAsync(a.Id), Is.False);
            Assert.That(await Queued(), Is.EqualTo(new[] { b.Id }));
        }
    }

    [Test]
    public async Task ClearQueueAsync_TakesEverySpotOff_AndCountsThem()
    {
        await Queue(await SeedUser(), LongAgo);
        await Queue(await SeedUser(), LongAgo.AddMinutes(1));
        await Queue(await SeedUser(), LongAgo.AddMinutes(2));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Service().ClearQueueAsync(), Is.EqualTo(3));
            Assert.That(await Queued(), Is.Empty);
            Assert.That(await Service().ClearQueueAsync(), Is.Zero, "Nothing to clear");
        }
    }

    [Test]
    public async Task ActiveMatchesAsync_AndQueuedAsync_ListWhatStaffSee()
    {
        var home = new[] { await SeedUser(), await SeedUser() };
        var away = new[] { await SeedUser(), await SeedUser() };
        var active = await SeedMatch(home, away);
        var over = await FourPlayerMatch();
        await Service().CancelAsync(over.Id, requeue: false);
        var waiting = await SeedUser();
        await Queue(waiting, LongAgo);

        var matches = await Service().ActiveMatchesAsync();
        var queue = await Service().QueuedAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(matches.Select(m => m.MatchID), Is.EqualTo(new[] { active.Id }), "Only the one being played");
            Assert.That(matches.Single().Home.Select(p => p.Name), Is.EquivalentTo(HomeNames));
            Assert.That(matches.Single().Summarize(), Is.EqualTo($"#{active.Id}: gt1, gt2 vs gt3, gt4"));
            Assert.That(queue.Select(q => (q.UserID, q.Name, q.Mmr)), Is.EqualTo(new[] { (waiting.Id, "gt9", User.StartingMMR) }));
        }
    }

    private static IEnumerable<TestCaseData> Actions()
    {
        yield return new TestCaseData((Func<LateLeagueStaffService, Task>)(s => s.DecideAsync(1, MatchedSide.Home))).SetName("DecideAsync");
        yield return new TestCaseData((Func<LateLeagueStaffService, Task>)(s => s.CancelAsync(1, false))).SetName("CancelAsync");
        yield return new TestCaseData((Func<LateLeagueStaffService, Task>)(s => s.SwapAsync(1, 1, 2))).SetName("SwapAsync");
        yield return new TestCaseData((Func<LateLeagueStaffService, Task>)(s => s.AddToQueueAsync(1))).SetName("AddToQueueAsync");
        yield return new TestCaseData((Func<LateLeagueStaffService, Task>)(s => s.RemoveFromQueueAsync(1))).SetName("RemoveFromQueueAsync");
        yield return new TestCaseData((Func<LateLeagueStaffService, Task>)(s => s.ClearQueueAsync())).SetName("ClearQueueAsync");
    }

    [TestCaseSource(nameof(Actions))]
    public async Task EveryChange_WaitsForTheQueueLock_SoItNeverRacesTheTick(Func<LateLeagueStaffService, Task> act)
    {
        var held = await Context.Database.AcquireLockAsync(QueueService.LockName);
        var change = act(Service());

        await Task.Delay(TimeSpan.FromMilliseconds(150));
        var waitedForIt = change.IsCompleted is false;
        await held.DisposeAsync();
        await change.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.That(waitedForIt, Is.True, "It did not run while the tick held the lock");
    }

    [TestCaseSource(nameof(Actions))]
    public async Task EveryChange_GivesUpAfterTheStaffWait_AsQueueBusy_AndChangesNothing(Func<LateLeagueStaffService, Task> act)
    {
        var time = new FakeTimeProvider();
        var service = new LateLeagueStaffService(Context, new ContextDatabaseLocks(Context, time), new QueueRepository(Context), Options.Create(new DiscordOptions()));
        var held = await Context.Database.AcquireLockAsync(QueueService.LockName);

        var change = act(service);
        var waitedForIt = change.IsCompleted is false;
        time.Advance(QueueBusyException.StaffWait);
        await held.DisposeAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(waitedForIt, Is.True, "It waited for the tick's lock first");
            await Assert.ThatAsync(() => change.WaitAsync(TimeSpan.FromSeconds(10)), Throws.InstanceOf<QueueBusyException>().With.Message.EqualTo(QueueBusyException.Reply));
        }
    }

    [Test]
    public async Task QueuedAsync_ListsInMatchingOrder_LowPriorityLastAndMarked()
    {
        var penalized = await SeedUser();
        var regular = await SeedUser();
        var tracked = await Context.Users.SingleAsync(u => u.Id == penalized.Id);
        tracked.SetLowPriority(2, new DiscordOptions { KFactor = 32 }.LateLeagueRules());
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
        await Queue(penalized, LongAgo); // Joined first, on low priority
        await Queue(regular, LongAgo.AddMinutes(5));

        var queued = await Service().QueuedAsync();

        Assert.That(queued.Select(q => (q.UserID, q.IsLowPriority)), Is.EqualTo(new[] { (regular.Id, false), (penalized.Id, true) }));
    }
}
