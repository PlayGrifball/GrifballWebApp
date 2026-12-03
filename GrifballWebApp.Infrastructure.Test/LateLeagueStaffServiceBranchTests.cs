using GrifballWebApp.Application.Discord;
using GrifballWebApp.Application.Matchmaking;
using GrifballWebApp.Application.Queries;
using GrifballWebApp.Domain.LateLeague;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;

namespace GrifballWebApp.Infrastructure.Test;

/// <summary>
/// The branches of Late League's staff tools the main tests of <see cref="LateLeagueStaffService"/> leave out: a kicked player in a
/// swap, a cancel with uneven or partly kicked sides, a join lost to a race, a match's players without names, and the strike and
/// adjustment each keeps of its user. On a real (temp-file SQLite) GrifballContext.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class LateLeagueStaffServiceBranchTests : SqliteContextFixture
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
    private readonly FakeTimeProvider _time = new(Now);
    private static readonly int[] HomeAfterTheSwap = [1, 4];
    private int _seq;

    /// <summary>With the app's domain events: the matches' Discord posts are queued as their changes commit.</summary>
    protected override GrifballContext CreateContext() =>
        new(new DbContextOptionsBuilder<GrifballContext>().UseGrifballDatabase(DatabaseProvider.Sqlite, ConnectionString)
            .AddInterceptors(AppDomainEvents.Interceptor(() => Context)).Options);

    private LateLeagueStaffService Service(IQueueRepository? queue = null)
        => new(Context, new ContextDatabaseLocks(Context, _time), queue ?? new QueueRepository(Context, _time), Options.Create(new DiscordOptions()), _time);

    private async Task<User> SeedUser(bool named = true)
    {
        var n = ++_seq;
        var user = User.Seed(userName: $"user{n}", xboxUser: named ? XboxUser.FromXbox(1000 + n, $"gt{n}") : null);
        Context.Users.Add(user);
        await Context.SaveChangesAsync();
        return user;
    }

    private async Task<MatchedMatch> SeedMatch(User[] home, User[] away)
    {
        var match = MatchedMatch.Start(home.Select(u => u.Id), away.Select(u => u.Id), Now.UtcDateTime);
        ((IHasDomainEvents)match).ClearDomainEvents();
        Context.MatchedMatches.Add(match);
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
        return match;
    }

    /// <summary>Kicks the user out of the match, by the votes of the others.</summary>
    private async Task Kick(MatchedMatch match, User target, params User[] voters)
    {
        var loaded = await Context.MatchedMatches.WithPlayersAndVotes().SingleAsync(m => m.Id == match.Id);
        foreach (var voter in voters)
            loaded.VoteToKick(voter.Id, target.Id);
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
    }

    [Test]
    public async Task SwapAsync_AKickedPlayer_CannotBeSwapped_WhicheverIsNamedFirst()
    {
        User[] home = [await SeedUser(), await SeedUser()];
        User[] away = [await SeedUser(), await SeedUser()];
        var match = await SeedMatch(home, away);
        await Kick(match, away[1], home[0], home[1], away[0]);

        var kickedSecond = await Service().SwapAsync(match.Id, home[0].Id, away[1].Id);
        var kickedFirst = await Service().SwapAsync(match.Id, away[1].Id, home[0].Id);
        var unknownFirst = await Service().SwapAsync(match.Id, 99_999, home[0].Id);
        var sameAway = await Service().SwapAsync(match.Id, away[0].Id, away[0].Id);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(kickedSecond, Is.EqualTo(SwapResult.Kicked));
            Assert.That(kickedFirst, Is.EqualTo(SwapResult.Kicked));
            Assert.That(unknownFirst, Is.EqualTo(SwapResult.NotAPlayer));
            Assert.That(sameAway, Is.EqualTo(SwapResult.SamePlayer));
        }
    }

    [Test]
    public void SwapPlayers_OnAMatchNotSavedYet_MovesThemToo()
    {
        var match = MatchedMatch.Start([1, 2], [3, 4], Now.UtcDateTime);

        var sameAway = match.SwapPlayers(3, 4);
        var swapped = match.SwapPlayers(2, 4);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(sameAway, Is.EqualTo(SwapResult.SameSide));
            Assert.That(swapped, Is.EqualTo(SwapResult.Swapped));
            Assert.That(match.HomeTeam.Players.Select(p => p.UserID), Is.EquivalentTo(HomeAfterTheSwap));
        }
    }

    [Test]
    public async Task CancelAsync_WithRequeue_OfUnevenSides_LeavesOutTheKicked()
    {
        User[] home = [await SeedUser(), await SeedUser(), await SeedUser()];
        User[] away = [await SeedUser()];
        var match = await SeedMatch(home, away);
        await Kick(match, home[2], home[0], home[1], away[0]);

        var end = await Service().CancelAsync(match.Id, requeue: true);

        Context.ChangeTracker.Clear();
        var queued = await Context.QueuedPlayer.AsNoTracking().Select(q => q.UserID).ToListAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(end, Is.EqualTo(new MatchEnd(MatchEndResult.Ended, 3)));
            Assert.That(queued, Is.EquivalentTo(new[] { home[0].Id, away[0].Id, home[1].Id }));
        }
    }

    [Test]
    public async Task ActiveMatchesAsync_SummarizesWithoutTheKicked_AndNamesThoseWithNoNameByTheirID()
    {
        var nameless = await SeedUser(named: false);
        User[] home = [await SeedUser(), nameless];
        User[] away = [await SeedUser(), await SeedUser()];
        var match = await SeedMatch(home, away);
        await Kick(match, away[1], home[0], nameless, away[0]);

        var matches = await Service().ActiveMatchesAsync();

        Assert.That(matches.Single().Summarize(), Is.EqualTo($"#{match.Id}: {home[0].XboxUser!.Gamertag}, User {nameless.Id} vs {away[0].XboxUser!.Gamertag}"));
    }

    [Test]
    public async Task AddToQueueAsync_WhenAnotherAddWonTheRace_SaysAlreadyInQueue()
    {
        var user = await SeedUser();
        var queue = Substitute.For<IQueueRepository>();
        queue.PlayerState(user.Id, Arg.Any<CancellationToken>()).Returns(new QueuePlayerState(user.Id, HasGamertag: true, InQueue: false, InMatch: false, QueueCount: 0));
        queue.AddPlayerToQueue(Arg.Any<QueuedPlayer>(), Arg.Any<CancellationToken>()).Returns(false);

        var result = await Service(queue).AddToQueueAsync(user.Id);

        Assert.That(result, Is.EqualTo(QueueJoinResult.AlreadyInQueue));
    }

    [Test]
    public async Task AStrikeAndAnAdjustment_KeepTheirUser()
    {
        var user = await SeedUser();
        await new PlayerStrikeService(Context, new ContextDatabaseLocks(Context, _time), _time).GiveAsync(user.Id, "No show", StrikeBan.None, user.Id);
        await new MmrAdjustmentService(Context, new ContextDatabaseLocks(Context, _time), _time).AdjustAsync(user.Id, 10, "Fixed", user.Id);
        Context.ChangeTracker.Clear();

        var strike = await Context.PlayerStrikes.Include(s => s.User).SingleAsync();
        var adjustment = await Context.MmrAdjustments.Include(a => a.User).SingleAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(strike.User.Id, Is.EqualTo(user.Id));
            Assert.That(adjustment.User.Id, Is.EqualTo(user.Id));
        }
    }
}
