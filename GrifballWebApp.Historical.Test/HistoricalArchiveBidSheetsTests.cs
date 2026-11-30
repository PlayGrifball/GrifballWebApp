using GrifballWebApp.Historical.Import;
using GrifballWebApp.Historical.Parsing;
using GrifballWebApp.Historical.Sources;
using static GrifballWebApp.Infrastructure.Test.HistoricalXlsx;

namespace GrifballWebApp.Historical.Test;

/// <summary>The catalog's configs of the AGLA 2017 bidding sheets, whose table of teams gives their captains, against small
/// workbooks with those tables' columns.</summary>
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
                Workbook(("Player Stats", [statsHeader, Row("KID TONGA 1", "Impulse", 4, 1), Row("Ace B S1lentND1", "Impulse", 4, 1), Row("DCleak", "Impulse", 4, 1),
                    Row("TariqmacpotV4", "Next Dimension", 4, 1), Row("iGalvanator", "Next Dimension", 4, 1), Row("Killerz Legit", "Next Dimension", 4, 1)]))),
            BidSheet("2017-sl17-pro-bidding", "Teams",
            [
                Row("Player", "Current Bid", "Team", "Captain", "CCV", "Co-Captain", null, "Player 3", "Bid", "Player 4", "Bid", "Player 5"),
                Row("Pinnheadlarry24", 190, "Impulse", "Kid Tonga 1", 260, "Ace B S1lentND1", "Co", "Dcleak", 130, "KING RICKXL", 10, "Tourbjorn", "Draft"),
                Row("about73puppies", 190, "Next Dimension", "Tariqmacpotv3", 200, "iGalvanator", "Co", "Killerz Legit", 20, "Outgunnery sgt", 10),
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

    [Test]
    public void FallLeague2017Pros_Bidding_PutsOneHitWondersPicksUnderTheirTaggedGamertags()
    {
        var season = FallLeague2017("2017-fl17-pro-bidding", "agla-fl17-pro",
            [
                ("InfiniteRainge", "Vital Signs"), ("Ouglaf11", "Vital Signs"), ("Jeakilla85", "Vital Signs"), ("NOPLEX", "Vital Signs"),
                ("OHW Tariq", "One Hit Wonders"), ("OHW Shad", "One Hit Wonders"), ("OHW Crusader", "One Hit Wonders"), ("OHW Cleak", "One Hit Wonders"),
                ("OHW BCN", "One Hit Wonders"),
            ],
            [
                Row("Team", "Captain", "CCV", "Co-Captain", "Co", "Player 3", "Bid", "Player 4", "Bid", "Sub", "Ttl"),
                Row("Infinity", "InfiniteRainge", 200, "Ouglaf11", "-", "Jeakilla85", 80, "NOPLEX", 10, "oUnique Rose", 290),
                Row("One Hit Wonders", "Tariq TE", 150, "ImShad", "-", "Ming Crusader", 30, "DCleak", 10, "BCN19", 190),
            ]);

        Assert.That(Teams(season), Is.EqualTo(new (string, string?, string)[]
        {
            ("Vital Signs", "InfiniteRainge", "Jeakilla85, NOPLEX"),
            ("One Hit Wonders", "OHW Tariq", "OHW Crusader, OHW Cleak"),
        }));
    }

    [Test]
    public void FallLeague2017Legacys_Bidding_GivesEachTeamItsCaptain_AndItsPicksWhoPlayed()
    {
        var season = FallLeague2017("2017-fl17-legacy-bidding", "agla-fl17-legacy",
            [
                ("l Copilot l", "Zero Gravity"), ("l GodlyOtaku l", "Zero Gravity"), ("MsMeowlla", "Zero Gravity"), ("KDSkill", "Zero Gravity"),
                ("Myst the Cold", "Glass Hammers"),
            ],
            [
                Row("Team", "Captain", "CCV", "Co-Captain", "Co", "Player 3", "Bid", "Player 4", "Bid", "Player 5", "Bid", "Draft/Sub", "-", "Ttl"),
                // Myst The Cold, picked here, played for Glass Hammers; xxV erityxx never played in the division
                Row("Zero Gravity", "l Copilot l", 190, "l Godly Otaku l", " -", "MsMeowlla", 220, "KDSkill", 80, "Myst The Cold", 10, "xxV erityxx", "-", 500),
            ]);

        Assert.That(Teams(season), Is.EqualTo(new (string, string?, string)[]
        {
            ("Zero Gravity", "l Copilot l", "MsMeowlla, KDSkill, Myst the Cold"),
        }));
    }

    /// <summary>A Fall League 2017 division built from its players in the GrifballHub archive's stats table and its bidding
    /// sheet's table of teams, which stands beside the players' bids (their own "Team" column the winning captain).</summary>
    private static ArchiveSeason FallLeague2017(string id, string seasonId, (string Gamertag, string Team)[] players, object?[][] table)
    {
        object?[][] bids = [Row("Gamertag", "Current Bid", "Team", null), Row("BCN19", "Draft", "Shad", null), Row("Silva", 20, "Saintz", null)];
        var build = HistoricalArchiveBuilder.Build(
        [
            Source("history-grifballhub-db", new HistoricalSourceConfig
                {
                    Tables =
                    [
                        new() { Sheet = "Player_Stats", Game = "halo5", SeasonColumn = "season_id", Seasons = new() { [seasonId] = new() { Name = "Fall League 2017" } } },
                    ],
                },
                Workbook(("Player_Stats", [Row("season_id", "gamertag", "team", "games played"), .. players.Select(p => Row(seasonId, p.Gamertag, p.Team, 4))]))),
            // The table's header is on the last row of bids shown, its teams below the others
            BidSheet(id, "Sheet1",
            [
                bids[0], bids[1], [.. bids[2], .. table[0]], .. table.Skip(1).Select(row => (object?[])[null, null, null, null, .. row]),
            ]),
        ]);

        return build.Input.Seasons.Seasons.Single();
    }
}
