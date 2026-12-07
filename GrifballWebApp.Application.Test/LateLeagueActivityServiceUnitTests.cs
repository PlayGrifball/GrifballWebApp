using GrifballWebApp.Application.LateLeague;
using GrifballWebApp.Application.Test.TestDoubles;
using GrifballWebApp.Domain.LateLeague;
using GrifballWebApp.Domain.Players;
using Microsoft.Extensions.Time.Testing;

namespace GrifballWebApp.Application.Test;

/// <summary>LateLeagueActivityService against the fake IApplicationDbContext: Late League's matches and players night by night.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
internal sealed class LateLeagueActivityServiceUnitTests : ApplicationDbContextTests
{
    private static readonly DateTime Now = new(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);
    private LateLeagueActivityService _service = null!;

    [SetUp]
    public async Task SetUp()
    {
        _service = new LateLeagueActivityService(Context, new FakeTimeProvider(Now));
        Context.Users.AddRange(Enumerable.Range(1, 6).Select(i => User.Seed(userName: $"u{i}", id: i)));
        await Context.SaveChangesAsync();
    }

    private static DateTime Utc(int day, int hour) => new(2026, 11, day, hour, 0, 0, DateTimeKind.Utc);

    [Test]
    public async Task GetAsync_CountsEachNightsDecidedMatchesAndPlayers_LeavingOutOthersAndOlderNights()
    {
        // Nov 20, 9 PM and 11:30 PM Eastern (02:00 and 04:30 UTC on the 21st), and 1 AM Eastern (06:00 UTC), all Nov 20's night;
        // Nov 25 a match and a canceled one; Oct 1, outside the 30 days asked for
        var first = MatchedMatch.Start([1, 2], [3, 4], Utc(21, 2));
        var second = MatchedMatch.Start([1, 5], [3, 6], Utc(21, 4));
        var late = MatchedMatch.Start([2], [4], Utc(21, 6));
        var other = MatchedMatch.Start([1], [2], Utc(26, 1));
        var canceled = MatchedMatch.Start([3], [4], Utc(26, 2));
        canceled.Cancel();
        // Still being played: not counted until it is decided
        var active = MatchedMatch.Start([5], [6], Utc(26, 3));
        var old = MatchedMatch.Start([1], [2], new DateTime(2026, 10, 2, 1, 0, 0, DateTimeKind.Utc));
        foreach (var decided in new[] { first, second, late, other })
            decided.DecideByStaff(MatchedSide.Home);
        Context.MatchedMatches.AddRange(first, second, late, other, canceled, active, old);
        await Context.SaveChangesAsync();

        var nights = await _service.GetAsync(days: 30);

        Assert.That(nights.Select(n => (n.Date, n.Matches, n.Players)), Is.EqualTo(new[]
        {
            (new DateOnly(2026, 11, 20), 3, 6),
            (new DateOnly(2026, 11, 25), 1, 2),
        }));
    }

    [Test]
    public async Task GetAsync_ReadsTheClock_WhenGivenNone()
    {
        // A match well inside the last day, by the real clock
        var match = MatchedMatch.Start([1], [2], DateTime.UtcNow.AddMinutes(-30));
        match.DecideByStaff(MatchedSide.Home);
        Context.MatchedMatches.Add(match);
        await Context.SaveChangesAsync();

        var nights = await new LateLeagueActivityService(Context).GetAsync(days: 2);

        Assert.That(nights.Sum(n => n.Matches), Is.EqualTo(1));
    }

    [Test]
    public async Task GetAsync_CountsWholeNights_FromTheFirstNightsStart()
    {
        // Now is Nov 30 noon UTC (7 AM Eastern): the night now is Nov 30's, so the last 2 nights are Nov 29's and 30's. A game
        // of Nov 28's night, though inside the last 48 hours, is a night cut short: left out
        var counted = MatchedMatch.Start([1], [2], Utc(30, 2));
        var before = MatchedMatch.Start([1], [2], Utc(29, 2));
        counted.DecideByStaff(MatchedSide.Home);
        before.DecideByStaff(MatchedSide.Home);
        Context.MatchedMatches.AddRange(counted, before);
        await Context.SaveChangesAsync();

        var nights = await _service.GetAsync(days: 2);

        Assert.That(nights.Select(n => n.Date), Is.EqualTo(new[] { new DateOnly(2026, 11, 29) }));
    }
}
