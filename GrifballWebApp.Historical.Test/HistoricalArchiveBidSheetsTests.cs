using GrifballWebApp.Historical.Import;
using GrifballWebApp.Historical.Parsing;
using GrifballWebApp.Historical.Sources;
using static GrifballWebApp.Infrastructure.Test.HistoricalXlsx;

namespace GrifballWebApp.Historical.Test;

/// <summary>The catalog's configs of the AGLA 2017 bidding sheets, whose table of teams gives their captains, against small
/// workbooks laid out as those sheets are.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class HistoricalArchiveBidSheetsTests
{
    private static HistoricalSourceContent Source(string id, HistoricalSourceConfig config, byte[] content)
        => new(HistoricalTestData.Source(id, $"https://example.org/{id}", config.ToJson()), 1, content);

    private static HistoricalSourceContent BidSheet(string id, string sheet, object?[][] rows)
        => Source(id, HistoricalSourceCatalog.Sources.Single(s => s.HistoricalSourceID == id).Config!, Workbook((sheet, rows)));

    private static (string, string?, string)[] Teams(ArchiveSeason season)
        => [.. season.Teams.Select(t => (t.TeamName, t.Captain, string.Join(", ", t.Roster)))];

    [Test]
    public void SpringLeague2017Pros_TeamsTab_GivesEachTeamItsCaptain_AndItsPicksWhoPlayed()
    {
        var statsHeader = Row("Player", "Team", "Games", "Kills");
        var build = HistoricalArchiveBuilder.Build(
        [
            Source("2017-sl17-pro-stats", new HistoricalSourceConfig
                {
                    Season = new SeasonDefaults { Name = "Spring League 2017 (Pro)", Game = "halo5" },
                    Tabs = [new() { Name = "Player Stats" }],
                },
                Workbook(("Player Stats", [statsHeader, Row("KID TONGA 1", "Impulse", 4, 1), Row("DCleak", "Impulse", 4, 1),
                    Row("TariqmacpotV4", "Next Dimension", 4, 1), Row("Killerz Legit", "Next Dimension", 4, 1)]))),
            BidSheet("2017-sl17-pro-bidding", "Teams",
            [
                Row("Player", "Current Bid", "Team", "Captain", "CCV", "Co-Captain", null, "Player 3", "Bid"),
                Row("Pinnheadlarry24", 190, "Impulse", "Kid Tonga 1", 260, "Ace B S1lentND1", "Co", "Dcleak", 130),
                Row("about73puppies", 190, "Next Dimension", "Tariqmacpotv3", 200, "iGalvanator", "Co", "Killerz Legit", 20),
                Row("DCleak", 130),
                // The budgets below are no second list of teams
                Row("KID TONGA 1", 60, "Team", "Budget", "Draft"),
                Row("PriestXYZ", 60, "Impulse", 0, 6),
                Row("Silva", 20, "Next Dimension", 170, 1),
            ]),
        ]);

        var season = build.Input.Seasons.Seasons.Single();
        Assert.That(Teams(season), Is.EqualTo(new (string, string?, string)[]
        {
            ("Impulse", "KID TONGA 1", "DCleak"),
            ("Next Dimension", "TariqmacpotV4", "Killerz Legit"),
        }));
    }

    [TestCase("2017-fl17-pro-bidding", "agla-fl17-pro")]
    [TestCase("2017-fl17-legacy-bidding", "agla-fl17-legacy")]
    public void FallLeague2017sBidding_GivesEachTeamItsCaptain_FromTheTableBesideThePlayers(string id, string seasonId)
    {
        var pro = seasonId == "agla-fl17-pro";
        var build = HistoricalArchiveBuilder.Build(
        [
            Source("history-grifballhub-db", new HistoricalSourceConfig
                {
                    Tables =
                    [
                        new() { Sheet = "Player_Stats", Game = "halo5", SeasonColumn = "season_id", Seasons = new() { [seasonId] = new() { Name = "Fall League 2017" } } },
                    ],
                },
                Workbook(("Player_Stats", [Row("season_id", "gamertag", "team", "games played"), Row(seasonId, "InfiniteRainge", "Vital Signs", 4),
                    Row(seasonId, "Ouglaf11", "Vital Signs", 4), Row(seasonId, "OHW Tariq", "One Hit Wonders", 4)]))),
            // The players' bids fill the columns left of the teams' table, under their own "Team" (the winning captain)
            BidSheet(id, "Sheet1",
            [
                Row("Gamertag", "Current Bid", "Team", null, "Rules:"),
                Row("BCN19", "Draft", "Shad", null, "1. Teams must buy 2 players"),
                Row("Silva", 20, "Saintz", null, "Team", "Captain", "CCV", "Player 3", "Bid"),
                Row("Ouglaf11", 80, "Rain", null, pro ? "Infinity" : "Vital Signs", "InfiniteRainge", 200, "Ouglaf11", 80),
                Row("Tariq TE", 150, "Shad", null, "One Hit Wonders", "Tariq TE", 150, "Ming Crusader", 30),
            ]),
        ]);

        var season = build.Input.Seasons.Seasons.Single();
        Assert.That(Teams(season), Is.EqualTo(new (string, string?, string)[]
        {
            ("Vital Signs", "InfiniteRainge", "Ouglaf11"),
            // Only Fall League 2017 (Pro)'s stats put its One Hit Wonders under their team's tag
            ("One Hit Wonders", pro ? "OHW Tariq" : null, ""),
        }));
    }
}
