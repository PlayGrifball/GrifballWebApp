using GrifballWebApp.Application.Teams;
using GrifballWebApp.Application.Trades;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Integration.Test;

/// <summary>Trades on the real database (#24): approvals at once go through one at a time, each on the rosters the one before it left.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class TradeRaceTests
{
    private GrifballContext _context = null!;

    [SetUp]
    public async Task SetUp() => _context = await TestDatabase.NewGrifballContext();

    [TearDown]
    public async Task TearDown() => await _context.DropDatabaseAndDispose();

    /// <summary>Runs <paramref name="action"/> once for each of <paramref name="items"/> at once, each on its own context; null where it went through, else why it was refused.</summary>
    private async Task<string?[]> AtOnce(IEnumerable<int> items, Func<TradeService, int, Task> action)
        => await Task.WhenAll(items.Select(async item =>
        {
            await using var context = _context.NewContextLike();
            try
            {
                await action(new TradeService(context, new ContextDatabaseLocks(context)), item);
                return null;
            }
            catch (TradeRefusedException e)
            {
                return e.Message;
            }
        }));

    /// <summary>The database's own answer, for a season at each point: closed in its draft, open once it starts, closed again with only its bracket left.</summary>
    [Test]
    public async Task Trades_AreOpen_WhileStaffMayChangeRosters_UntilThePlayoffs()
    {
        var now = DateTime.UtcNow;
        var season = await _context.AddSeason();
        season.ScheduleSeeded(now.AddDays(-30), now.AddDays(-20), now.AddDays(-15), now.AddDays(5), now.AddDays(30));
        var teams = new List<Team>();
        foreach (var name in new[] { "A", "B" })
            teams.Add(await _context.AddTeam(season, name, await _context.AddUser($"cap{name}", $"Cap {name}"), teams.Count + 1));
        _context.SeasonSignups.Add(SeasonSignup.Seed(season.SeasonID, (await _context.AddUser("late", "Late")).Id));
        await _context.SaveChangesAsync();
        async Task<(string? Closed, bool Staff)> At(DateTime start)
        {
            season.ScheduleSeeded(now.AddDays(-30), now.AddDays(-20), now.AddDays(-15), start, now.AddDays(30));
            await _context.SaveChangesAsync();
            await using var fresh = _context.NewContextLike();
            var page = await new TradeService(fresh, new ContextDatabaseLocks(fresh)).TeamAsync(teams[0].TeamID, TradeViewer.Staff);
            return (page!.WhyClosed, await RosterRules.StaffMayChangeAsync(fresh, season.SeasonID, now));
        }

        var drafting = await At(now.AddDays(5));
        var started = await At(now.AddDays(-1));
        _context.SeasonMatches.Add(SeasonMatch.Seed(season.SeasonID, teams[0].TeamID, teams[1].TeamID,
            bracketMatch: MatchBracketInfo.Seed(roundNumber: 1, matchNumber: 1, homeTeamSeedNumber: 1, awayTeamSeedNumber: 2)));
        var playoffs = await At(now.AddDays(-1));

        Assert.That((drafting, started, playoffs), Is.EqualTo((((string?)Trade.DraftNotOver, false), ((string?)null, true), ((string?)Trade.PlayoffsStarted, true))));
    }

    [Test]
    public async Task ApprovalsAtOnce_OfOneTrade_AndOfTwoForTheSamePlayer_MoveThePlayersOnce()
    {
        var season = await _context.AddSeason();
        var now = DateTime.UtcNow;
        season.ScheduleSeeded(now.AddDays(-30), now.AddDays(-20), now.AddDays(-15), now.AddDays(-10), now.AddDays(30));
        await _context.SaveChangesAsync();
        var staff = await _context.AddUser("staff", "Staff", commissioner: true);
        var captains = new List<int>();
        var players = new List<int>();
        foreach (var name in new[] { "A", "B", "C" })
        {
            var captain = await _context.AddUser($"cap{name}", $"Cap {name}");
            var player = await _context.AddUser($"p{name}", $"P {name}");
            var team = await _context.AddTeam(season, name, captain, captains.Count + 1);
            team.Draft(player.Id);
            await _context.SaveChangesAsync();
            captains.Add(captain.Id);
            players.Add(player.Id);
        }
        var service = new TradeService(_context, new ContextDatabaseLocks(_context));
        var ids = new List<int>();
        foreach (var other in new[] { 1, 2 })
        {
            ids.Add(await service.OfferAsync(season.SeasonID, new OfferTradeDto { PlayerUserID = players[0], OtherPlayerUserID = players[other] }, captains[0]));
            await service.AnswerAsync(ids[^1], true, captains[other]);
        }

        var results = await AtOnce([ids[0], ids[0], ids[1], ids[1]], (trades, id) => trades.DecideAsync(id, new DecideTradeDto { Approve = true }, staff.Id));

        await using var fresh = _context.NewContextLike();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(results.Count(r => r is null), Is.EqualTo(1), "one approval wins");
            Assert.That(await fresh.Trades.CountAsync(t => t.Status == TradeStatus.Approved), Is.EqualTo(1));
            foreach (var player in players)
                Assert.That(await fresh.Set<TeamPlayer>().CountAsync(p => p.UserID == player), Is.EqualTo(1), "on one team");
            Assert.That(await fresh.Set<FormerTeamPlayer>().CountAsync(), Is.EqualTo(2));
        }
    }
}
