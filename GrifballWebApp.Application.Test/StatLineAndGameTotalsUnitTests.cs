using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Application.Stats;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Application.Test;

[TestFixture]
internal sealed class StatLineAndGameTotalsUnitTests
{
    private static SeasonStatLine NewLine() => new() { Season = new SeasonInfoDto { SeasonID = 1, SeasonName = "S1" }, Gamertag = "" };

    [Test]
    public void SetStored_UsesStoredRatiosWhenGiven()
    {
        var stored = PlayerSeasonStat.Seed(new StatSheetTotals
        {
            Gamertag = "Chief117",
            GamesPlayed = 10,
            Wins = 7,
            Losses = 3,
            WinPercent = 70m,
            Kills = 100,
            Deaths = 40,
            KdRatio = 2.5m,
            KdSpread = 60,
            Goals = 5,
            CarrierKills = 3,
            Betrayals = 1,
        }, gameVersionID: 6, teamID: 10);

        var line = NewLine();
        line.SetStored(stored, "Halo Infinite", "infinite");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(line.Gamertag, Is.EqualTo("Chief117"));
            Assert.That(line.GameVersionName, Is.EqualTo("Halo Infinite"));
            Assert.That(line.GameVersionSlug, Is.EqualTo("infinite"));
            Assert.That(line.GamesPlayed, Is.EqualTo(10));
            Assert.That(line.WinPercent, Is.EqualTo(70m));
            Assert.That(line.KdRatio, Is.EqualTo(2.5m));
            Assert.That(line.KdSpread, Is.EqualTo(60));
            Assert.That(line.FromMatches, Is.False);
        }
    }

    [Test]
    public void SetStored_ComputesRatiosWhenNotGiven()
    {
        var stored = PlayerSeasonStat.Seed(new StatSheetTotals
        {
            Gamertag = "Chief117",
            GamesPlayed = 4,
            Wins = 2,
            Losses = 2,
            Kills = 20,
            Deaths = 10,
        }, gameVersionID: 6);

        var line = NewLine();
        line.SetStored(stored, null, null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(line.WinPercent, Is.EqualTo(50m));
            Assert.That(line.KdRatio, Is.EqualTo(2m));
            Assert.That(line.KdSpread, Is.EqualTo(10));
        }
    }

    [Test]
    public void SetGames_TotalsFromGamesAndMarksUnrecordedStatsNull()
    {
        var gameVersion = GameVersion.Seed("Halo Infinite", "infinite", gameVersionID: 6);
        var totals = new GameTotals
        {
            UserID = 1,
            Played = 5,
            DecidedByVote = 1,
            Wins = 3,
            Losses = 2,
            Kills = 50,
            Deaths = 25,
            Assists = 10,
            Goals = 7,
            CarrierKills = 4,
            RecordingCarrierKills = 5,
            HammerKills = 0,
            RecordingHammerKills = 0, // never recorded by any game: stays null
            SwordKills = 2,
            RecordingSwordKills = 3,
        };

        var line = NewLine();
        line.SetGames(totals, gameVersion);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(line.FromMatches, Is.True);
            Assert.That(line.GameVersionName, Is.EqualTo("Halo Infinite"));
            Assert.That(line.GamesPlayed, Is.EqualTo(5));
            Assert.That(line.GamesDecidedByVote, Is.EqualTo(1));
            Assert.That(line.GamesWithStats, Is.EqualTo(4));
            Assert.That(line.WinPercent, Is.EqualTo(60m));
            Assert.That(line.KdRatio, Is.EqualTo(2m));
            Assert.That(line.HammerKills, Is.Null);
            Assert.That(line.SwordKills, Is.EqualTo(2));
            Assert.That(line.RecordsCarrierKills, Is.True);
        }
    }

    [Test]
    public void SetGames_NoGamesRecordCarrierKills_RecordsCarrierKillsIsFalse()
    {
        var totals = new GameTotals { UserID = 1, Played = 3, RecordingCarrierKills = 0 };

        var line = NewLine();
        line.SetGames(totals, null);

        Assert.That(line.RecordsCarrierKills, Is.False);
    }

    [Test]
    public void SetGames_GamesThatCountGrabs_GiveTheGrabsAndGrifballComsAverages()
    {
        // Two grifball.com games: 62 kills, 53 deaths, 2 betrayals, 1 goal from 6 grabs, as T3hFox's line on the site
        var totals = new GameTotals { UserID = 1, Played = 2, Kills = 62, Deaths = 53, Betrayals = 2, Goals = 1, Grabs = 6, RecordingGrabs = 2 };

        var line = NewLine();
        line.SetGames(totals, null);

        Assert.That((line.Grabs, line.BattingAverage, line.ScoringAverage, line.CombinedAverage), Is.EqualTo(((int?)6, (decimal?)55m, (decimal?)17m, (decimal?)36m)));
    }

    [Test]
    public void SetGames_NoGameCountsGrabs_LeavesGrabsAndTheAveragesNull()
    {
        var totals = new GameTotals { UserID = 1, Played = 2, Kills = 62, Deaths = 53, Grabs = 0, RecordingGrabs = 0 };

        var line = NewLine();
        line.SetGames(totals, null);

        Assert.That((line.Grabs, line.BattingAverage, line.ScoringAverage, line.CombinedAverage), Is.EqualTo(((int?)null, (decimal?)null, (decimal?)null, (decimal?)null)));
    }

    [Test]
    public void SetGames_SomeGamesWithoutGrabs_GiveTheGrabsButNoAverages()
    {
        // A game without grabs would count its goals and not its grabs
        var totals = new GameTotals { UserID = 1, Played = 3, Kills = 62, Deaths = 53, Goals = 4, Grabs = 6, RecordingGrabs = 2 };

        var line = NewLine();
        line.SetGames(totals, null);

        Assert.That((line.Grabs, line.BattingAverage, line.ScoringAverage, line.CombinedAverage), Is.EqualTo(((int?)6, (decimal?)null, (decimal?)null, (decimal?)null)));
    }

    private static SeasonStatLine GamesLine(int played, int kills, int deaths, int betrayals, int goals, int grabs, int recordingGrabs)
    {
        var line = NewLine();
        line.SetGames(new GameTotals { UserID = 1, Played = played, Kills = kills, Deaths = deaths, Betrayals = betrayals, Goals = goals, Grabs = grabs, RecordingGrabs = recordingGrabs }, null);
        return line;
    }

    [Test]
    public void GrifballComAveragesOver_RegularSeasonAndPlayoffs_CountsFromTheAddedUpTotals()
    {
        // (67, 50, 59) and (25, 80, 53) on their own; over 70 kills, 70 deaths, 10 betrayals, 9 goals and 15 grabs together
        var regular = GamesLine(8, kills: 60, deaths: 40, betrayals: 10, goals: 5, grabs: 10, recordingGrabs: 8);
        var playoffs = GamesLine(3, kills: 10, deaths: 30, betrayals: 0, goals: 4, grabs: 5, recordingGrabs: 3);

        Assert.That(StatMath.GrifballComAveragesOver([regular, playoffs]), Is.EqualTo(((decimal, decimal, decimal)?)(54m, 60m, 57m)));
    }

    [Test]
    public void GrifballComAveragesOver_OneLine_IsItsOwnAverages()
    {
        var regular = GamesLine(8, kills: 60, deaths: 40, betrayals: 10, goals: 5, grabs: 10, recordingGrabs: 8);

        Assert.That(StatMath.GrifballComAveragesOver([regular]), Is.EqualTo(((decimal, decimal, decimal)?)(67m, 50m, 59m)));
    }

    [Test]
    public void GrifballComAveragesOver_ALineWithoutAverages_IsNull()
    {
        var regular = GamesLine(8, kills: 60, deaths: 40, betrayals: 10, goals: 5, grabs: 10, recordingGrabs: 8);
        // A playoff game without grabs: the line has no averages
        var playoffs = GamesLine(3, kills: 10, deaths: 30, betrayals: 0, goals: 4, grabs: 5, recordingGrabs: 2);

        Assert.That(StatMath.GrifballComAveragesOver([regular, playoffs]), Is.Null);
    }

    [Test]
    public void GrifballComAveragesOver_AStoredLineWhoseAveragesArentItsTotals_IsNull()
    {
        // The sheet's batting average counts betrayals it doesn't give (60 kills in 90 lives, not 100)
        var stored = PlayerSeasonStat.Seed(new StatSheetTotals
        {
            Gamertag = "Grif",
            GamesPlayed = 8,
            Kills = 60,
            Deaths = 40,
            Goals = 5,
            ExtendedMetricsJson = """{"grabs":10,"battingAverage":67,"scoringAverage":50,"combinedAverage":59}""",
        }, gameVersionID: 1, teamID: 10);
        var regular = NewLine();
        regular.SetStored(stored, "Halo 3", "halo3");
        var playoffs = GamesLine(3, kills: 10, deaths: 30, betrayals: 0, goals: 4, grabs: 5, recordingGrabs: 3);

        Assert.That(StatMath.GrifballComAveragesOver([regular, playoffs]), Is.Null);
    }

    [Test]
    public void HasItsOwnAverages_IsTrueOnlyWhenEveryGameRecordedGrabsAndAveragesMatchTotals()
    {
        var fullGames = GamesLine(5, kills: 30, deaths: 20, betrayals: 0, goals: 5, grabs: 10, recordingGrabs: 5);
        var partialGames = GamesLine(5, kills: 30, deaths: 20, betrayals: 0, goals: 5, grabs: 10, recordingGrabs: 4);
        var storedMatching = NewLine();
        storedMatching.SetStored(PlayerSeasonStat.Seed(new StatSheetTotals
        {
            Gamertag = "Match", GamesPlayed = 5, Kills = 30, Deaths = 20, Betrayals = 0, Goals = 5,
            ExtendedMetricsJson = """{"grabs":10,"battingAverage":60,"scoringAverage":50,"combinedAverage":55}""",
        }, gameVersionID: 1), "Halo 3", "halo3");
        var storedHiddenBetrayals = NewLine();
        storedHiddenBetrayals.SetStored(PlayerSeasonStat.Seed(new StatSheetTotals
        {
            Gamertag = "Hidden", GamesPlayed = 5, Kills = 30, Deaths = 20, Betrayals = 0, Goals = 5,
            ExtendedMetricsJson = """{"grabs":10,"battingAverage":65,"scoringAverage":50,"combinedAverage":58}""",
        }, gameVersionID: 1), "Halo 3", "halo3");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(StatMath.HasItsOwnAverages(fullGames), Is.True);
            Assert.That(StatMath.HasItsOwnAverages(partialGames), Is.False);
            Assert.That(StatMath.HasItsOwnAverages(storedMatching), Is.True);
            Assert.That(StatMath.HasItsOwnAverages(storedHiddenBetrayals), Is.False);
        }
    }

    [TestCase(0, 0, 0, 0, 0, 0, 0, 0, TestName = "GrifballComAverages_NothingToCountOver_IsZero")]
    [TestCase(62, 53, 2, 0, 6, 55, 0, 28, TestName = "GrifballComAverages_AHalfRoundsUp_AsTheSiteShowedIt")]
    [TestCase(100, 107, 8, 1, 5, 50, 20, 35, TestName = "GrifballComAverages_BattingLeavesBetrayalsOutOfTheLives")]
    public void GrifballComAverages_AreTheSitesWholeNumbers(int kills, int deaths, int betrayals, int goals, int grabs, int batting, int scoring, int combined)
    {
        Assert.That(StatMath.GrifballComAverages(kills, deaths, betrayals, goals, grabs), Is.EqualTo(((decimal)batting, (decimal)scoring, (decimal)combined)));
    }

    [Test]
    public void GameTotals_Of_AddsUpGrabs_AndCountsTheGamesThatRecordThem()
    {
        var games = new List<PlayerGameStat>
        {
            new() { SeasonID = 1, UserID = 1, Gamertag = "Grif", GameVersionID = 1, Grabs = 4 },
            new() { SeasonID = 1, UserID = 1, Gamertag = "Grif", GameVersionID = 1, Grabs = 3 },
            new() { SeasonID = 1, UserID = 1, Gamertag = "Grif", GameVersionID = 1 },
        }.AsQueryable();

        var totals = GameTotals.Of(games).Single();

        Assert.That((totals.Grabs, totals.RecordingGrabs), Is.EqualTo((7, 2)));
    }

    [Test]
    public void GameTotals_Of_GroupsAndSumsByPlayerSeasonPhaseAndTeam()
    {
        var games = new List<PlayerGameStat>
        {
            new() { SeasonID = 1, UserID = 1, IsPlayoffs = false, TeamID = 10, Gamertag = "Chief117", GameVersionID = 6, Won = true, Kills = 10, Deaths = 5, Goals = 2 },
            new() { SeasonID = 1, UserID = 1, IsPlayoffs = false, TeamID = 10, Gamertag = "Chief117", GameVersionID = 6, Lost = true, Kills = 5, Deaths = 8, Goals = 1 },
            new() { SeasonID = 1, UserID = 1, IsPlayoffs = true, TeamID = 10, Gamertag = "Chief117", GameVersionID = 6, Won = true, Kills = 7, Deaths = 2 },
            new() { SeasonID = 1, UserID = 2, IsPlayoffs = false, TeamID = 20, Gamertag = "Other", GameVersionID = 6, Won = true, Kills = 3, Deaths = 1 },
        }.AsQueryable();

        var totals = GameTotals.Of(games).OrderBy(t => t.UserID).ThenBy(t => t.IsPlayoffs).ToList();

        Assert.That(totals, Has.Count.EqualTo(3));
        var regularSeason = totals[0];
        using (Assert.EnterMultipleScope())
        {
            Assert.That(regularSeason.UserID, Is.EqualTo(1));
            Assert.That(regularSeason.IsPlayoffs, Is.False);
            Assert.That(regularSeason.Played, Is.EqualTo(2));
            Assert.That(regularSeason.Wins, Is.EqualTo(1));
            Assert.That(regularSeason.Losses, Is.EqualTo(1));
            Assert.That(regularSeason.Kills, Is.EqualTo(15));
            Assert.That(regularSeason.Deaths, Is.EqualTo(13));
            Assert.That(regularSeason.Goals, Is.EqualTo(3));
        }
        var playoffs = totals[1];
        using (Assert.EnterMultipleScope())
        {
            Assert.That(playoffs.UserID, Is.EqualTo(1));
            Assert.That(playoffs.IsPlayoffs, Is.True);
            Assert.That(playoffs.Played, Is.EqualTo(1));
            Assert.That(playoffs.Kills, Is.EqualTo(7));
        }
    }

    private static SeasonStatLine StoredWith(string extendedMetricsJson)
    {
        var line = NewLine();
        line.SetStored(PlayerSeasonStat.Seed(new StatSheetTotals { Gamertag = "Chief117", ExtendedMetricsJson = extendedMetricsJson }, gameVersionID: 1), null, null);
        return line;
    }

    [Test]
    public void SetStored_ReadsTheGrifballComMetrics_RoundingGrabs()
    {
        var line = StoredWith("""{"grabs":12.6,"battingAverage":0.412,"scoringAverage":0.25,"combinedAverage":0.331}""");

        Assert.That((line.Grabs, line.BattingAverage, line.ScoringAverage, line.CombinedAverage), Is.EqualTo(((int?)13, (decimal?)0.412m, (decimal?)0.25m, (decimal?)0.331m)));
    }

    [TestCase("[1,2]", TestName = "SetStored_ExtendedMetricsNotAnObject_LeavesTheMetricsNull")]
    [TestCase("{\"grabs\":", TestName = "SetStored_ExtendedMetricsMalformed_LeavesTheMetricsNull")]
    [TestCase("""{"grabs":"12","battingAverage":null}""", TestName = "SetStored_ExtendedMetricsNotNumbers_LeavesTheMetricsNull")]
    [TestCase("""{"Assassinations":2}""", TestName = "SetStored_ExtendedMetricsWithoutThem_LeavesTheMetricsNull")]
    [TestCase("""{"battingAverage":1e40}""", TestName = "SetStored_ExtendedMetricOutOfDecimalRange_LeavesTheMetricsNull")]
    [TestCase("""{"grabs":1e12}""", TestName = "SetStored_GrabsOutOfIntRange_LeavesTheMetricsNull")]
    public void SetStored_ExtendedMetricsWithoutUsableValues_LeavesTheMetricsNull(string json)
    {
        var line = StoredWith(json);

        Assert.That((line.Grabs, line.BattingAverage, line.ScoringAverage, line.CombinedAverage), Is.EqualTo(((int?)null, (decimal?)null, (decimal?)null, (decimal?)null)));
    }
}
