using GrifballWebApp.Application.LateLeague;
using GrifballWebApp.Domain.LateLeague;

namespace GrifballWebApp.Application.Test;

/// <summary>How a Late League event orders its players: by its metric, ties sharing a rank, ordered by games then name, and the
/// players below the minimum games after the ranked ones.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class LateLeagueEventStandingsTests
{
    private static readonly decimal[] UnrankedValues = [6m, 3m, 20m, 9m];

    private static LateLeagueEventPlayer Player(int userID, string name, int games = 1, int wins = 0, int losses = 0, long goals = 0, int kills = 0,
        int deaths = 0, int stops = 0, int mmr = 0, int medals = 0)
        => new(userID, name, games, wins, losses, goals, kills, deaths, stops, mmr, medals);

    [Test]
    public void Rank_SameValueSharesARank_AndTheNextSkipsThem()
    {
        var standings = LateLeagueEventStandings.Rank(
            [Player(1, "A", wins: 3), Player(2, "B", wins: 3), Player(3, "C", wins: 2), Player(4, "D", wins: 1), Player(5, "E", wins: 1)],
            LateLeagueEventMetric.Wins, 0);

        Assert.That(standings.Select(s => (s.Gamertag, s.Rank)), Is.EqualTo(new[] { ("A", (int?)1), ("B", 1), ("C", 3), ("D", 4), ("E", 4) }));
    }

    [Test]
    public void Rank_TiesAreOrderedByGamesPlayedAscending_ThenName()
    {
        var standings = LateLeagueEventStandings.Rank(
            [Player(1, "zed", games: 5, wins: 2), Player(2, "Bea", games: 3, wins: 2), Player(3, "amy", games: 3, wins: 2)],
            LateLeagueEventMetric.Wins, 0);

        Assert.That(standings.Select(s => (s.Gamertag, s.Rank)), Is.EqualTo(new[] { ("amy", (int?)1), ("Bea", 1), ("zed", 1) }));
    }

    [Test]
    public void Rank_PlayersBelowTheMinimumAreUnrankedAfterTheRanked_EvenWithAHigherValue()
    {
        var standings = LateLeagueEventStandings.Rank(
            [Player(1, "Low", games: 1, goals: 9), Player(2, "Mid", games: 4, goals: 3), Player(3, "High", games: 5, goals: 6), Player(4, "Few", games: 2, goals: 20)],
            LateLeagueEventMetric.Goals, 4);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(standings.Select(s => (s.Gamertag, s.Rank)), Is.EqualTo(new[] { ("High", (int?)1), ("Mid", 2), ("Few", null), ("Low", null) }));
            Assert.That(standings.Select(s => s.Value), Is.EqualTo(UnrankedValues));
        }
    }

    [Test]
    public void Rank_NobodyPlayed_IsEmpty()
        => Assert.That(LateLeagueEventStandings.Rank([], LateLeagueEventMetric.Wins, 3), Is.Empty);

    [Test]
    public void Rank_KeepsTheLineAsPlayed()
    {
        var line = LateLeagueEventStandings.Rank([Player(7, "Seven", games: 4, wins: 3, losses: 1)], LateLeagueEventMetric.Wins, 0).Single();

        Assert.That((line.UserID, line.Gamertag, line.Games, line.Wins, line.Losses, line.Value), Is.EqualTo((7, "Seven", 4, 3, 1, 3m)));
    }

    [Test]
    public void ValueOf_IsEachMetricsOwn()
    {
        var p = Player(1, "A", games: 4, wins: 3, losses: 1, goals: 5, kills: 20, deaths: 8, stops: 6, mmr: -12, medals: 9);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(LateLeagueEventStandings.ValueOf(LateLeagueEventMetric.Wins, p), Is.EqualTo(3m));
            Assert.That(LateLeagueEventStandings.ValueOf(LateLeagueEventMetric.WinPercent, p), Is.EqualTo(75m));
            Assert.That(LateLeagueEventStandings.ValueOf(LateLeagueEventMetric.Goals, p), Is.EqualTo(5m));
            Assert.That(LateLeagueEventStandings.ValueOf(LateLeagueEventMetric.Kills, p), Is.EqualTo(20m));
            Assert.That(LateLeagueEventStandings.ValueOf(LateLeagueEventMetric.CarrierKills, p), Is.EqualTo(6m));
            Assert.That(LateLeagueEventStandings.ValueOf(LateLeagueEventMetric.KdRatio, p), Is.EqualTo(2.5m));
            Assert.That(LateLeagueEventStandings.ValueOf(LateLeagueEventMetric.MmrGained, p), Is.EqualTo(-12m));
            Assert.That(LateLeagueEventStandings.ValueOf(LateLeagueEventMetric.Medal, p), Is.EqualTo(9m));
        }
    }

    [Test]
    public void ValueOf_KdRatioWithNoDeathsIsTheKills()
        => Assert.That(LateLeagueEventStandings.ValueOf(LateLeagueEventMetric.KdRatio, Player(1, "A", kills: 7)), Is.EqualTo(7m));

    [Test]
    public void ValueOf_ANonMetric_Throws()
        => Assert.That(() => LateLeagueEventStandings.ValueOf((LateLeagueEventMetric)99, Player(1, "A")), Throws.InstanceOf<ArgumentOutOfRangeException>());
}
