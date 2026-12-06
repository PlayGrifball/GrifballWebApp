using ClosedXML.Excel;
using GrifballWebApp.Domain.Archive;
using GrifballWebApp.Domain.Halo;
using GrifballWebApp.Domain.League;
using System.Text;
using static GrifballWebApp.Infrastructure.Test.HistoricalXlsx;
using GrifballWebApp.Infrastructure.Excel;
using GrifballWebApp.Application.Historical;
using GrifballWebApp.Historical.Sources;
using GrifballWebApp.Historical.Parsing;
using GrifballWebApp.Historical.Import;

namespace GrifballWebApp.Historical.Test;

/// <summary>The .NET parsers of the archive's sources, against small workbooks built here (never real data).</summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
public class HistoricalArchiveParsingTests
{
    private static readonly string[] KeptWordPlayers = ["Total Attacker", "Average Joe"];
    private static readonly string[] expected1 = ["Rayzyr", "Shadow"];
    private static readonly string[] expected2 = ["Game History: https://www.halowaypoint.com/halo-infinite/players/x"];
    private static readonly string[] expected3 = ["h3/Match_History: 1 games with only one side left out"];
    private static readonly string[] expected4 = ["A,B", "A,C", "D,E", "F,G"];
    private static readonly string[] expected5 = ["ll/HR_MatchH#1", "ll/HR_MatchH#3", "ll/HR_MatchH#5", "ll/HR_MatchH#7"];
    private static readonly string[] expected6 = ["w/Twice@20220711180215", "w/Twice@20220711183000", "w/Twice@20220711180215-2"];
    private static readonly string[] expected7 = ["w: no games sheet 'Missing', or it is empty"];
    private static readonly string[] expected9 = ["Bears", "Bears", "Bears", "Beer", "Beer"];
    private static readonly string[] expected10 = ["stats/Stats"];
    private static readonly string[] StatsAndPlayoffStats = ["stats/Stats", "stats/Playoff Stats"];
    private static readonly (string, string?)[] PlaceholderTeamsRenamed = [("A", "THE WINNERS TEAM"), ("B", "THE WINNERS TEAM"), ("C", "Mystery Heroes"), ("D", "Trespa5s"), ("E", null), ("A", "THE WINNERS TEAM")];
    private static readonly string[] BravoThenAlpha = ["Bravo", "Alpha"];
    private static readonly (string, string?)[] CaptainOnlyIfAPlayer = [("Alpha", "Ace"), ("Bravo", null)];
    private static readonly string[] TeamOneAndTen = ["Team 1", "Team 10"];
    private static readonly (string, string?)[] PlaceholderTeamsPlayers = [("RDG NHL", "RDG NHL"), ("DlGITAL PAIN", "RDG NHL"), ("Myst the Cold", "RDG NHL"), ("AJ DaJuiceMayne", "THE BOYS SZN 3")];
    private static readonly (string, int?, int?, string?)[] PlaceholderTeamsStandings = [("THE BOYS SZN 3", 4, 16, "AJ DaJuiceMayne"), ("RDG NHL", 12, 8, "RDG NHL")];
    private static readonly (string, int?, int?)[] TeamGameOnly = [("Team Game", 9, 1)];
    private static readonly string[] DjBlueGames = ["Nightfall:Won:5 :POGGIES::Lost:3", "BOGO Margs:Won:5 Fat Mav:Lost:1"];
    private static readonly string[] DjBluePlayers = ["x Zeg x:4", "ASpence501:2", "Judasey:", "Regresser:"];
    private static readonly (string, string?, string, int?, int?)[] ReachConsoleTeams =
    [
        ("No Way Out", "Ire Paroxysm", "oDhmon,SIMQ", null, null), ("2 Hype Crew", "WreckinNerds", "Trespa5s", null, null),
        ("No Way Out", null, "", 1, 5), ("2 Hype Crew", null, "", 2, 2),
    ];
    private static readonly string[] TeamAlfaTwice = ["Team Alfa", "Team Alfa"];
    private static readonly string[] MysteryHeroesThenTheWinners = ["Mystery Heroes", "THE WINNERS TEAM", "Trespa5s"];
    private static readonly string[] StatsNamesOfStandingsTeams = ["Chemical Imbalance", "Like Clockwork", "Bravo", "Alpah Team", "Puffy Grifbussy", "Buff Oily Men (& Women)", "SML08 All Stars + Kazink", "(TBD)"];
    private static readonly string[] expected11 = ["gwl: no sheet 'Missing'"];
    private static readonly string[] expected12 = ["Silly Kids", "Never Last"];
    private static readonly string[] expected13 = ["Galvann", "SubPlayer", "SubPlayer2"];
    private static readonly string[] expected14 = ["Stats", " Champions "];
    private static readonly string[] expected15 = ["Stats", "hr_pstats", "h_players", "gb_teamindex", "Match History", "Game Results", "TeamInfo", "Draft Sheet", "AGLA Champions", "Player Masterlist"];
    private static readonly string[] expected16 = ["stats/Stats", "stats/Playoff Stats"];
    private static readonly string[] expected17 = ["stats/Stats"];
    private static readonly string[] expected18 = ["11111111-2222-3333-4444-555555555555"];
    private static readonly string[] expected19 = ["66666666-2222-3333-4444-555555555555"];
    private static readonly string[] expected20 = ["stats/Stats"];
    private static readonly string[] expected21 = ["stats/Stats", "stats/Playoff Stats"];
    private static readonly string[] expected22 = ["Gap Season", "Empty Roster"];
    private static readonly string[] expected23 = ["First", "Third"];
    private static SheetWorkbook Read(byte[] xlsx) => SheetWorkbook.Read(xlsx)!;

    [Test]
    public void AWorkbook_IsReadAsText_LikeTheSheetShowsIt()
    {
        var xlsx = Build(workbook =>
        {
            var sheet = workbook.Worksheets.Add("Stats");
            sheet.Cell(1, 1).Value = "Player";
            sheet.Cell(1, 3).Value = "Avg Life";
            // An empty row is skipped: row indexes count the non-empty ones
            sheet.Cell(3, 1).Value = "Rayzyr";
            sheet.Cell(3, 2).Value = 21d;
            sheet.Cell(3, 3).Value = 25d / 86400;
            sheet.Cell(3, 3).Style.NumberFormat.Format = "\":\"ss";
            sheet.Cell(3, 4).Value = 3725d / 86400;
            sheet.Cell(3, 4).Style.NumberFormat.Format = "[h]:mm:ss";
            sheet.Cell(3, 5).Value = 43493d;
            sheet.Cell(3, 5).Style.NumberFormat.Format = "m/d/yyyy";
            sheet.Cell(3, 6).Value = 12.300000000000001;
            sheet.Cell(3, 7).Value = true;
            sheet.Cell(3, 8).Value = XLError.DivisionByZero;
            sheet.Cell(3, 9).Value = 167049601508048896d;
            var hidden = workbook.Worksheets.Add("Old");
            hidden.Cell(1, 1).Value = "x";
            hidden.Hide();
        });

        var workbook = Read(xlsx);

        var stats = workbook.Sheet("stats ")!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(workbook.Sheets.Select(s => (s.Name, s.Hidden)), Is.EqualTo(new[] { ("Stats", false), ("Old", true) }));
            Assert.That(stats.Rows, Has.Count.EqualTo(2));
            Assert.That(stats.Rows[0], Is.EqualTo(expected), "No trailing empty cells");
            Assert.That(stats.Rows[1][..8], Is.EqualTo(expectedArray));
            Assert.That(stats.Rows[1][8], Does.StartWith("1670496015080"), "A big integer has no exponent");
            Assert.That(stats.Cell(5, 5), Is.Empty);
            Assert.That(workbook.Sheet("Missing"), Is.Null);
        }
    }

    [Test]
    public void ErrorCells_AreWrittenAsTheSheetShowsThem()
    {
        var errors = new[] { XLError.NullValue, XLError.IncompatibleValue, XLError.CellReference, XLError.NameNotRecognized, XLError.NumberInvalid, XLError.NoValueAvailable };
        var xlsx = Build(workbook =>
        {
            var sheet = workbook.Worksheets.Add("Errors");
            for (var i = 0; i < errors.Length; i++)
                sheet.Cell(1, i + 1).Value = errors[i];
        });

        Assert.That(Read(xlsx).Sheet("Errors")!.Rows[0], Is.EqualTo(expectedArray0));
    }

    [Test]
    public void ATimestampColumn_OfUnformattedSerials_IsWrittenAsDates()
    {
        var xlsx = Build(workbook =>
        {
            var form = workbook.Worksheets.Add("Form Responses");
            form.Cell(1, 1).Value = "Timestamp";
            form.Cell(1, 2).Value = "Team";
            form.Cell(2, 1).Value = 45000.5;
            form.Cell(2, 2).Value = "Alpha";
            form.Cell(3, 1).Value = "1/2/2023 3:04:05";
            form.Cell(3, 2).Value = "Bravo";
            form.Cell(4, 2).Value = "No timestamp";
            form.Cell(5, 1).Value = 123.25;
            var other = workbook.Worksheets.Add("Other");
            other.Cell(1, 1).Value = "When";
            other.Cell(2, 1).Value = 45000.5;
        });

        var workbook = Read(xlsx);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(workbook.Sheet("Form Responses")!.Rows.Select(r => r[0]), Is.EqualTo(expectedArray1));
            Assert.That(workbook.Sheet("Other")!.Rows[1][0], Is.EqualTo("45000.5"), "Only a sheet headed Timestamp");
        }
    }

    [TestCase(double.NaN, "NaN")]
    [TestCase(double.PositiveInfinity, "Infinity")]
    public void NonNumbers_AreWrittenRaw(double number, string text)
        => Assert.That(SheetWorkbook.Number(number, "m/d/yyyy", 14), Is.EqualTo(text));

    [TestCase(30d / 86400, "mm:ss", 0, "00:30")]
    [TestCase(0.75, "h:mm am/pm", 0, "6:00 PM")]
    [TestCase(0.75, "h:mm:ss am/pm", 0, "6:00:00 PM")]
    [TestCase(43493.5, "m/d/yyyy h:mm", 0, "1/28/2019 12:00:00")]
    [TestCase(43493d, "m/d", 0, "1/28")]
    [TestCase(43493d, "m-d", 0, "1-28")]
    [TestCase(43493d, "d-m", 0, "28-1")]
    [TestCase(43493d, "m-d-yyyy", 0, "1-28-2019")]
    [TestCase(43493d, "mmmm d", 0, "January 28")]
    [TestCase(43493d, "dddd mmm d", 0, "Monday Jan 28")]
    [TestCase(43493.25, "m/d h:mm am/pm", 0, "1/28 6:00 AM")]
    [TestCase(43493.25, "m/d/yy h:mm am/pm", 0, "1/28/19 6:00 AM")]
    [TestCase(43493d, "General", 14, "1/28/2019")]
    [TestCase(90d / 86400, "\":\"ss", 0, "1:30")]
    [TestCase(-1d / 24, "hh\":\"mm\":\"ss", 0, "-01:00:00")]
    [TestCase(42d, "000000000", 0, "000000042")]
    [TestCase(1.5, null, 0, "1.5")]
    [TestCase(1.659090909, "General", 0, "1.659090909")]
    public void Numbers_AreWrittenByTheirFormat(double number, string? format, int formatId, string text)
        => Assert.That(SheetWorkbook.Number(number, format, formatId), Is.EqualTo(text));

    [Test]
    public void ACsv_IsOneSheet_AndAPage_IsNotAWorkbook()
    {
        var csv = SheetWorkbook.Read(Encoding.UTF8.GetBytes("﻿A,\"b, \"\"c\"\"\"\r\n\r\n1,\"two\nlines\"\n3"), "Game History")!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(csv.Sheets.Single().Name, Is.EqualTo("Game History"));
            Assert.That(csv.Sheets[0].Rows, Is.EqualTo(new[] { expectedArray2, expectedArray3, expectedArray4 }));
            Assert.That(SheetWorkbook.Read(Encoding.UTF8.GetBytes("<!doctype html><html></html>")), Is.Null);
            Assert.That(SheetWorkbook.Read(Encoding.UTF8.GetBytes("x"))!.Sheets[0].Name, Is.EqualTo("Sheet1"));
        }
    }

    [TestCase("1,234", 1234)]
    [TestCase(" 7 ", 7)]
    [TestCase("-", null)]
    [TestCase("#N/A", null)]
    [TestCase("", null)]
    [TestCase("abc", null)]
    public void Number(string text, int? number) => Assert.That(ArchiveCells.Number(text), Is.EqualTo((decimal?)number));

    [TestCase("1:02:05", "Time", 3725)]
    [TestCase("2:05", "Time", 125)]
    [TestCase("42.21", "Minutes", 2533)]
    [TestCase("90", "Seconds Played", 90)]
    [TestCase("", "Time", null)]
    [TestCase("x", "Time", null)]
    [TestCase("12", "Time (m)", 720)]
    [TestCase("2:05", "Minutes", 125)]
    [TestCase("2,899.00", "Time Played (Seconds)", 2899)]
    [TestCase(null, "Time", null)]
    [TestCase("x", "Minutes", null)]
    public void DurationSeconds(string? text, string header, int? seconds)
        => Assert.That(ArchiveCells.DurationSeconds(text, header), Is.EqualTo((decimal?)seconds));

    [Test]
    public void AverageLife_AndGamertagNotes()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(ArchiveCells.AverageLifeSeconds(":25"), Is.EqualTo(25m));
            Assert.That(ArchiveCells.AverageLifeSeconds("18"), Is.EqualTo(18m));
            Assert.That(ArchiveCells.AverageLifeSeconds(" "), Is.Null);
            Assert.That(ArchiveCells.Gamertag("Rayzyr (c) (to Tuna),"), Is.EqualTo(("Rayzyr", (string?)"to Tuna", (string?)"c")));
            Assert.That(ArchiveCells.Gamertag(null), Is.EqualTo(("", (string?)null, (string?)null)));
        }
    }

    [Test]
    public void SeasonStats_AreOneEntryPerTab_WithStintsNotesAndDefaults()
    {
        var workbook = Read(Workbook(
            ("Stats", [Row("Week totals"), Row("Player", "Team", "Games", "Kills", "Deaths", "K/D", "Avg Life", "Minutes", "Hammer Kills", "Time"),
                Row("Rayzyr (c)", "Tuna", 4, 40, 20, null, ":25", 42, 7, "1:00"),
                Row("Shadow (to Tuna)", "Bandits", 2, 10, 0),
                Row("Shadow", "Tuna", 2, 5, 5, 1.5),
                Row("Team Total", "Tuna", 8, 55, 25),
                Row(null, "Tuna", 1, 1, 1)]),
            ("Playoffs", [Row("Team", "", "Kills"), Row("Tuna", "Rayzyr", 3)])));
        var config = new HistoricalSourceConfig
        {
            Season = new SeasonDefaults { Name = "Winter League 2019", Game = "halo3", Format = "LeagueSeason" },
            Tabs = [new() { Name = "Stats", HeaderRow = 1 }, new() { Name = "Playoffs", IsPlayoffs = true, PlayerColumn = 1, TeamColumn = 0, CustomSeason = "WL19 Playoffs", Game = "reach" }, new() { Name = "Gone" }],
        };
        var warnings = new List<string>();

        var seasons = SeasonStatsParser.Parse("2019-wl19", config, workbook, warnings);

        var regular = seasons[0];
        using (Assert.EnterMultipleScope())
        {
            Assert.That(warnings, Is.EqualTo(expectedArray5));
            Assert.That(seasons.Select(s => (s.SeasonName, s.GameVersion, s.League, s.Division, s.SourceSheet, s.IsPlayoffs)), Is.EqualTo(new[]
            {
                ("Winter League 2019", "halo3", "AGLA", (string?)"Open", (string?)"Stats", false),
                ("WL19 Playoffs", "reach", "AGLA", "Open", "Playoffs", true),
            }));
            Assert.That(regular.Format, Is.EqualTo("LeagueSeason"));
            Assert.That(regular.Players.Select(p => (p.Gamertag, p.TeamName, p.StintIndex, p.TradeNote, p.RoleNote)), Is.EqualTo(new[]
            {
                ("Rayzyr", (string?)"Tuna", 1, (string?)null, (string?)"c"),
                ("Shadow", "Bandits", 1, "to Tuna", null),
                ("Shadow", "Tuna", 2, null, null),
            }), "Totals and rows without a player are left out; a gamertag seen again is a later stint");
            var rayzyr = regular.Players[0];
            Assert.That((rayzyr.Kills, rayzyr.Deaths, rayzyr.KdRatio, rayzyr.KdSpread, rayzyr.AverageLifeSeconds, rayzyr.TotalSecondsPlayed, rayzyr.HammerKills),
                Is.EqualTo(((decimal?)40, (decimal?)20, (decimal?)2m, (decimal?)20, (decimal?)25, (decimal?)60, (decimal?)7)), "A later Time column wins over Minutes");
            Assert.That((regular.Players[1].KdRatio, regular.Players[1].Goals, regular.Players[1].Score), Is.EqualTo(((decimal?)null, (decimal?)0, (decimal?)null)),
                "No K/D without deaths; counts default to 0, the rest to unknown");
            Assert.That(regular.Players[2].KdRatio, Is.EqualTo(1.5m), "The sheet's own K/D");
            Assert.That(seasons[1].Players.Single().Gamertag, Is.EqualTo("Rayzyr"), "Read from the configured columns");
        }
    }

    [Test]
    public void Champions_AreOneTitlePerRow_FromTheThirdRow()
    {
        var sheet = Read(Workbook(("AGLA Champions", [Row("AGLA Champions"), Row("Season", "Game", "League", "Team"),
            Row("Winter League 2019:", "MCC Halo 3", "-", "Tuna", "Rayzyr", "Shadow"),
            Row("Summer League 2021", "MCC Halo 3", "Pro", "Bandits", "A"),
            Row("No team", "MCC Halo 3", "Pro")]))).Sheet("AGLA Champions")!;

        var champions = ChampionsParser.Parse("history-agla-champions", "https://example.org/c", sheet);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((champions.SourceId, champions.SourceUrl), Is.EqualTo(("history-agla-champions", "https://example.org/c")));
            Assert.That(champions.Champions.Select(c => (c.Season, c.Game, c.Tier, c.Team, c.Captain)), Is.EqualTo(new[]
            {
                ("Winter League 2019", (string?)"MCC Halo 3", "Open", "Tuna", (string?)"Rayzyr"),
                ("Summer League 2021", "MCC Halo 3", "Pro", "Bandits", "A"),
            }));
            Assert.That(champions.Champions[0].Roster, Is.EqualTo(expected1));
        }
    }

    [Test]
    public void Champions_SkipsARowWithNoSeasonOrNoTeam_AndCompactsGapsInTheRoster()
    {
        var sheet = Read(Workbook(("AGLA Champions", [Row("AGLA Champions"), Row("Season", "Game", "League", "Team"),
            Row("", "MCC Halo 3", "Pro", "Ghost Team", "Someone"), // no season: skipped
            Row("No Team Season", "MCC Halo 3", "Pro", ""), // no team: skipped
            Row("Gap Season", "MCC Halo 3", "-", "Gaps", "First", "", "Third"), // a blank player mid-roster is compacted out
            Row("Empty Roster", "MCC Halo 3", "Pro", "NoOne")]))).Sheet("AGLA Champions")!;

        var champions = ChampionsParser.Parse("history-agla-champions", "https://example.org/c", sheet);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(champions.Champions.Select(c => c.Season), Is.EqualTo(expected22), "The two rows with neither a season nor a team are skipped");
            var gaps = champions.Champions[0];
            Assert.That(gaps.Captain, Is.EqualTo("First"));
            Assert.That(gaps.Roster, Is.EqualTo(expected23), "The blank player between them is left out, not kept as a gap");
            var empty = champions.Champions[1];
            Assert.That(empty.Captain, Is.Null, "No roster: no captain either");
            Assert.That(empty.Roster, Is.Empty);
        }
    }

    private static readonly string[] ChampionsAsTheirSeasonsName = ["Yung Humma", "Yeji's Toasted Banana Icey", "Tuna"];

    [Test]
    public void Champions_ATitleSpellingItsTeamAnotherWay_TakesTheNameTheRecordsConfigGives()
    {
        // The record's "Yung Hummu" (Winter League 2021 Pro) is the sheets' Yung Humma; its "Yeji's Iced Toasted Banana" (Summer
        // League 2021 Pro) the stats' Yeji's Toasted Banana Icey. A title by another name made a second team of the champion
        var sheet = Read(Workbook(("AGLA Champions", [Row("AGLA Champions"), Row("Season", "Game", "League", "Team"),
            Row("Winter League 2021", "MCC Halo 3", "Pro", "Yung Hummu", "ixGingy"),
            Row("Summer League 2021", "MCC Split", "Pro", "Yeji's Iced Toasted Banana", "xStarBlade"),
            Row("Winter League 2019", "MCC Halo 3", "-", "Tuna", "Rayzyr")]))).Sheet("AGLA Champions")!;
        var config = HistoricalSourceCatalog.Sources.Single(s => s.HistoricalSourceID == "history-agla-champions").Config!;

        var champions = ChampionsParser.Parse("history-agla-champions", "https://example.org/c", sheet, config);

        Assert.That(champions.Champions.Select(c => c.Team), Is.EqualTo(ChampionsAsTheirSeasonsName));
    }

    [Test]
    public void ChampionsTable_AndBracketTable_MergeIntoChampionsArchiveAndAttachNormalizedBrackets()
    {
        var aglaChampions = new HistoricalSourceConfig { ChampionsSheet = "AGLA Champions" };
        var hubConfig = new HistoricalSourceConfig
        {
            Season = new() { Name = "Hub", League = "AGLA", Game = "multi" },
            ChampionsTable = new() { Sheet = "Champions" },
            BracketTable = new() { Sheet = "Brackets", Stats = "Player_Stats" },
            Tables =
            [
                new()
                {
                    Sheet = "Player_Stats",
                    Game = "halo4",
                    SeasonColumn = "season_id",
                    StandingsSheet = "Standings",
                    Seasons = new()
                    {
                        ["eugbl-s17"] = new() { Name = "EUGBL Season 17", League = "EUGBL", Year = 2014 },
                    },
                },
            ],
        };

        var build = HistoricalArchiveBuilder.Build([
            Source("history-agla-champions", aglaChampions, Workbook(("AGLA Champions", [Row("AGLA"), Row("Season", "Game", "League", "Team"), Row("Winter League 2019", "Halo 3", "Open", "Tuna", "Rayzyr")]))),
            Source("history-grifballhub-db", hubConfig, Workbook(
                ("Champions", [
                    Row("league", "season_name", "game", "tier", "champion_team", "p1", "p2"),
                    Row("EUGBL", "EUGBL Season 17", "Halo 4", "Open", "Alpha Squad", "Cap1", "Mate2"),
                ]),
                ("Player_Stats", [Row("season_id", "gamertag", "team", "games played")]),
                ("Standings", [
                    Row("season_id", "team_name", "rank", "wins", "losses"),
                    Row("eugbl-s17", "Alpha Squad", 1, 5, 0),
                    Row("eugbl-s17", "Bravo", 2, 3, 2),
                ]),
                ("Brackets", [
                    Row("season_id", "bracket", "round", "seed_1", "team_1", "score_1", "seed_2", "team_2", "score_2", "winner"),
                    Row("eugbl-s17", "Winner", 1, 1, "Alpha Squad (Cap1)", 2, 2, "Bravo", 0, "Alpha Squad (Cap1)"),
                ]))),
        ]);

        var champions = build.Input.Championships!;
        var season = build.Input.Seasons!.Seasons.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(build.Warnings, Is.Empty);
            Assert.That(champions.Champions, Has.Count.EqualTo(2));
            Assert.That((champions.Champions[1].League, champions.Champions[1].SourceId, champions.Champions[1].Captain),
                Is.EqualTo(("EUGBL", "history-grifballhub-db", "Cap1")));
            Assert.That(season.Bracket!.Series.Select(s => (s.Home, s.Away, s.Winner)),
                Is.EqualTo(new[] { ("Alpha Squad", "Bravo", (Domain.League.SeasonMatchSide?)Domain.League.SeasonMatchSide.Home) }));
        }
    }

    [Test]
    public void ChampionsTable_AloneNamesTheRecord_AndATablesBracketIsLeftOutWithAWarning_WhenItsSeasonOrStatsTableIsNone()
    {
        var hubConfig = new HistoricalSourceConfig
        {
            Season = new() { Name = "Hub", League = "AGLA", Game = "multi" },
            ChampionsTable = new() { Sheet = "Champions" },
            BracketTable = new() { Sheet = "Brackets", Stats = "Player_Stats" },
            Tables =
            [
                new()
                {
                    Sheet = "Player_Stats",
                    Game = "halo4",
                    SeasonColumn = "season_id",
                    PlayoffsColumn = "playoffs",
                    StandingsSheet = "Standings",
                    Seasons = new()
                    {
                        ["eugbl-s16"] = new() { Name = "EUGBL Season 16", League = "EUGBL", Year = 2014 },
                        ["eugbl-s17"] = new() { Name = "EUGBL Season 17", League = "EUGBL", Year = 2014 },
                        ["eugbl-s18"] = new() { Name = "EUGBL Season 18", League = "EUGBL", Year = 2015 },
                    },
                },
            ],
        };
        var otherConfig = new HistoricalSourceConfig
        {
            Season = new() { Name = "Other", League = "AGLA", Game = "multi" },
            ChampionsTable = new() { Sheet = "Gone" },
            BracketTable = new() { Sheet = "Brackets", Stats = "Nope" },
            Tables =
            [
                new()
                {
                    Sheet = "Player_Stats",
                    Game = "halo4",
                    SeasonColumn = "season_id",
                    StandingsSheet = "Standings",
                    Seasons = new() { ["ggl-s1"] = new() { Name = "GGL Season 1", League = "GGL", Year = 2014 } },
                },
            ],
        };

        var build = HistoricalArchiveBuilder.Build([
            Source("history-grifballhub-db", hubConfig, Workbook(
                ("Champions", [
                    Row("league", "season_name", "game", "tier", "champion_team", "p1"),
                    Row("EUGBL", "EUGBL Season 17", "Halo 4", "Open", "Alpha Squad", "Cap1"),
                ]),
                ("Player_Stats", [
                    Row("season_id", "playoffs", "gamertag", "team", "games played"),
                    Row("eugbl-s17", 0, "Cap1", "Alpha Squad", 5),
                    Row("eugbl-s17", 1, "Cap1", "Alpha Squad", 2),
                ]),
                ("Standings", [
                    Row("season_id", "team_name", "rank", "wins", "losses"),
                    Row("eugbl-s16", "Charlie", 1, 4, 1),
                    Row("eugbl-s17", "Alpha Squad", 1, 5, 0),
                    Row("eugbl-s17", "Bravo", 2, 3, 2),
                ]),
                ("Brackets", [
                    Row("season_id", "bracket", "round", "seed_1", "team_1", "score_1", "seed_2", "team_2", "score_2", "winner"),
                    Row("eugbl-s17", "Winner", 1, 1, "Alpha Squad", 2, 2, "Bravo", 0, "Alpha Squad"),
                    Row("eugbl-s18", "Winner", 1, 1, "Delta", 2, 2, "Echo", 0, "Delta"),
                ]))),
            Source("history-other-db", otherConfig, Workbook(
                ("Player_Stats", [Row("season_id", "gamertag", "team", "games played")]),
                ("Standings", [Row("season_id", "team_name", "rank", "wins", "losses"), Row("ggl-s1", "Foxtrot", 1, 3, 0)]))),
        ]);

        var s17 = build.Input.Seasons!.Seasons.Single(s => s.SourceSheet == "Player_Stats#seugbl-s17" && !s.IsPlayoffs);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(build.Warnings, Has.Member("history-grifballhub-db: bracket for 'history-grifballhub-db/Player_Stats#seugbl-s18' not attached (no regular-season entry)"));
            Assert.That(build.Warnings, Has.Member("history-other-db: no sheet 'Gone'"));
            Assert.That(build.Warnings, Has.Member("history-other-db: bracket table 'Brackets' names no stats table 'Nope'"));
            Assert.That((build.Input.Championships!.SourceId, build.Input.Championships.Champions.Single().Team), Is.EqualTo(("history-grifballhub-db", "Alpha Squad")));
            Assert.That(s17.Bracket!.Series.Select(s => (s.Home, s.Away)), Is.EqualTo(new[] { ("Alpha Squad", "Bravo") }));
        }
    }

    [Test]
    public void WaypointGames_AreSplitIntoRegularAndPlayoffs_ByTheFirstColumn()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var c = Guid.NewGuid();
        var sheet = Read(Workbook(("Game History", [
            Row("Week 1", $"https://www.halowaypoint.com/halo-infinite/players/x/matches/{a}"),
            Row(null, $"https://halodatahive.com/Infinite/Match/{b} https://haloquery.com/matches/{c}", "notes"),
            Row("Playoffs", $"https://www.halowaypoint.com/halo-infinite/players/x/matches/{c.ToString().ToUpperInvariant()}"),
            Row(null, "https://www.halowaypoint.com/halo-infinite/players/x")]))).Sheet("Game History")!;
        var unparsed = new List<string>();

        var (regular, playoffs, schedule) = WaypointMatchParser.Parse(sheet, unparsed);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(regular, Is.EqualTo(new[] { a.ToString(), b.ToString(), c.ToString() }));
            Assert.That(playoffs, Is.EqualTo(new[] { c.ToString() }));
            Assert.That(schedule, Is.Empty, "No Home and Away columns");
            Assert.That(unparsed, Is.EqualTo(expected2));
            Assert.That(WaypointMatchParser.MatchIds("plain text"), Is.Empty);
        }
    }

    private static string Link(Guid match) => $"https://www.halowaypoint.com/halo-infinite/players/x/matches/{match}";

    private static (string MatchId, string Home, string Away)[] Games(List<ScheduledGame> schedule) => [.. schedule.Select(g => (g.MatchId, g.Home, g.Away))];

    [Test]
    public void WaypointMatchParser_GivesEachGameItsRowsHomeAndAwayNames()
    {
        var (a, b, c, d, e) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var sheet = Read(Workbook(("Game History", [
            Row("Week", "Home", "Away", "Match Link"),
            Row("Week 1", "Red Team", "Blue Team", $"{Link(a)} {Link(b)}"),
            Row(null, null, null, Link(c)),
            Row("Week 2", "Blue Team", "Gold Team", "TBD"),
            Row("Week 3", "TBD", "Gold Team", Link(d)),
            Row(null, null, null, Link(e)),
            Row("Week 4", "Gold Team", "gold team", Link(e)),
            Row("Week 5", "Gold Team"),
            Row(null, "Gold Team", "TBD", null, Link(d)),
        ]))).Sheet("Game History")!;

        var (regular, _, schedule) = WaypointMatchParser.Parse(sheet, []);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Games(schedule), Is.EqualTo(new[]
            {
                (a.ToString(), "Red Team", "Blue Team"),
                (b.ToString(), "Red Team", "Blue Team"),
                (c.ToString(), "Red Team", "Blue Team"),
            }), "A row with blank Home and Away is the row above's series; a row naming one side (TBD) or the same team twice names none");
            Assert.That(regular, Is.EqualTo(new[] { a, b, c, d, e, e, d }.Select(g => g.ToString())), "Every game is still the season's");
        }
    }

    [Test]
    public void WaypointMatchParser_TakesTheTeamColumns_OverScoreColumns()
    {
        var (a, b) = (Guid.NewGuid(), Guid.NewGuid());
        var withScores = Read(Workbook(("Game History", [
            Row("Match", "Home Team", "Home Score", "Away Score", "Away Team", "Link"),
            Row("M1", "Alpha Squad", "5", "2", "Beta Boys", Link(a)),
            Row("Week 2", "Home Team", "Home Score", "Away Score", "Away Team", "Link"),
            Row("M2", "Forfeit", "0", "5", "N/A", Link(b)),
        ]))).Sheet("Game History")!;
        var bareScores = Read(Workbook(("Game History", [
            Row("Week", "Home Team", "Home", "Away", "Away Team", "Link"),
            Row("Week 1", "Alpha Squad", "3", "1", "Beta Boys", Link(a)),
        ]))).Sheet("Game History")!;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Games(WaypointMatchParser.Parse(withScores, []).Schedule), Is.EqualTo(new[] { (a.ToString(), "Alpha Squad", "Beta Boys") }));
            Assert.That(Games(WaypointMatchParser.Parse(bareScores, []).Schedule), Is.EqualTo(new[] { (a.ToString(), "Alpha Squad", "Beta Boys") }),
                "'Home Team' and 'Away Team' are the teams, not the 'Home' and 'Away' scores beside them");
        }
    }

    [TestCase("Red Team", "Red Team")]
    [TestCase("  Rayzyr (c) ", "Rayzyr")]
    [TestCase("Bracket Busters", "Bracket Busters")]
    [TestCase("The Finalists", "The Finalists")]
    [TestCase("Semi Pros", "Semi Pros")]
    [TestCase("Quarterpounders", "Quarterpounders")]
    [TestCase("Weekend Warriors", "Weekend Warriors")]
    [TestCase("Playoff Bound", "Playoff Bound")]
    [TestCase("", null)]
    [TestCase("42", null)]
    [TestCase("vs", null)]
    [TestCase("TBD", null)]
    [TestCase("Week 5", null)]
    [TestCase("Playoffs", null)]
    [TestCase("Playoffs Round 1", null)]
    [TestCase("Grand Finals", null)]
    [TestCase("Semifinals", null)]
    [TestCase("Winners Bracket", null)]
    [TestCase("3 - 1 (OT)", null)]
    [TestCase("Sun 8pm", null)]
    [TestCase("8:00 PM", null)]
    [TestCase("https://www.halowaypoint.com/halo-infinite/players/x", null)]
    [TestCase("11111111-2222-3333-4444-555555555555", null)]
    public void WaypointMatchParser_TeamName_KeepsNamesAndSkipsCellsThatAreNotTeams(string cell, string? expected)
        => Assert.That(WaypointMatchParser.TeamName(cell), Is.EqualTo(expected));

    [Test]
    public void WaypointMatchParser_ShortensLongNames_LikeTheImport()
    {
        var match = Guid.NewGuid();
        var sheet = Read(Workbook(("Game History", [
            Row("Week", "Home", "Away", "Match Link"),
            Row("Week 1", new string('X', Team.TeamNameColumnLength + 5), "Red Team", Link(match)),
        ]))).Sheet("Game History")!;

        var (_, _, schedule) = WaypointMatchParser.Parse(sheet, []);

        Assert.That(Games(schedule), Is.EqualTo(new[] { (match.ToString(), new string('X', Team.TeamNameColumnLength), "Red Team") }));
    }

    [Test]
    public void WaypointMatchParser_FindsNoSchedule_WithoutHomeAndAwayColumns()
    {
        var sheet = Read(Workbook(("Game History", [
            Row("Week", "Team A", "Team B", "Match Link"),
            Row("Week 1", "Red Team", "Blue Team", Link(Guid.NewGuid())),
        ]))).Sheet("Game History")!;

        var (regular, _, schedule) = WaypointMatchParser.Parse(sheet, []);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(schedule, Is.Empty);
            Assert.That(regular, Has.Count.EqualTo(1));
        }
    }

    [Test]
    public void WaypointMatchParser_BareIds_ReadsWholeGuidCellsWhenEnabled()
    {
        var match = Guid.NewGuid();
        var sheet = Read(Workbook(("Game Links", [
            Row("Match #", "ID"),
            Row("1", match.ToString().ToUpperInvariant()),
            Row("2", "not-a-guid"),
        ]))).Sheet("Game Links")!;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(WaypointMatchParser.Parse(sheet, [], bareIds: false).Regular, Is.Empty);
            Assert.That(WaypointMatchParser.Parse(sheet, [], bareIds: true).Regular, Is.EqualTo(new[] { match.ToString() }));
        }
    }

    private static readonly object?[] CarnageHeader = Row("Player", "Team", "GamesPlayed", "Wins", "Loses", "Goals", "Kills", "Assists", "Deaths", "Betrayals", "HammerKills", "BombStops", "GameTime", "TimeStamp", "Game");
    private static readonly string[] expected = new[] { "Player", "", "Avg Life" };
    private static readonly string[] expectedArray = new[] { "Rayzyr", "21", ":25", "1:02:05", "1/28/2019", "12.3", "TRUE", "#DIV/0!" };
    private static readonly string[] expectedArray0 = new[] { "#NULL!", "#VALUE!", "#REF!", "#NAME?", "#NUM!", "#N/A" };
    private static readonly string[] expectedArray1 = new[] { "Timestamp", "3/15/2023 12:00:00", "1/2/2023 3:04:05", "", "123.25" };
    private static readonly string[] expectedArray2 = new[] { "A", "b, \"c\"" };
    private static readonly string[] expectedArray3 = new[] { "1", "two\nlines" };
    private static readonly string[] expectedArray4 = new[] { "3" };
    private static readonly string[] expectedArray5 = new[] { "2019-wl19: no sheet 'Gone', or it is empty" };

    private static object?[] Carnage(string player, int team, bool won, int kills, string? stamp, int gameTime = 600, string? game = null)
        => Row(player, team, 1, won ? 1 : 0, won ? 0 : 1, won ? 1 : 0, kills, 2, 9, 0, 5, 1, gameTime, stamp, game);

    [Test]
    public void CarnageGames_AreTheRowsSharingATimestamp_InTheirPhase()
    {
        const string first = "Mon Jul 11 18:02:15 2022";
        const string second = "Sun Nov  6 23:17:48 2022";
        var workbook = Read(Workbook(("Match_History", [
            CarnageHeader,
            Row(null, "Week 1"),
            Carnage("A (c)", 1, true, 40, first), Carnage("B", 1, true, 30, first), Carnage("C", 0, false, 20, first), Carnage("D", 0, false, 10, first, game: "Halo 4"),
            Row("Playoffs Round 1", 0, 0, 0, 0, 0, 0),
            Carnage("A", 0, true, 41, second), Carnage("C", 1, false, 21, second),
            // One side only: a partial copy
            Carnage("Z", 1, true, 5, "Tue Oct 18 07:51:40 2022"),
            Row("Broken", 0, 0, 0, 0, 0, 0)])));
        var warnings = new List<string>();
        var tab = new GamesTab { Sheet = "Match_History", Season = "h3/Stats", Game = "halo3" };

        var games = RecordedGameParser.Parse("h3", tab, workbook, warnings);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(warnings, Is.EqualTo(expected3));
            Assert.That(games.Select(g => (g.SourceKey, g.SeasonSourceId, g.GameVersion, g.PlayedAt, g.IsPlayoffs, g.IsScrim)), Is.EqualTo(new[]
            {
                ("h3/Match_History@20220711180215", "h3/Stats", "halo4", (DateTime?)new DateTime(2022, 7, 11, 18, 2, 15, DateTimeKind.Utc), false, false),
                ("h3/Match_History@20221106231748", "h3/Stats", "halo3", new DateTime(2022, 11, 6, 23, 17, 48, DateTimeKind.Utc), true, false),
            }), "A row's Game column names the game");
            var game = games[0];
            Assert.That(game.Players.Select(p => (p.Gamertag, p.Side, p.Kills, p.Deaths, p.Assists, p.Goals, p.HammerKills, p.CarrierKills, p.Betrayals)), Is.EqualTo(new[]
            {
                ("A", 2, 40, 9, 2, (int?)1, (int?)5, (int?)1, (int?)0), ("B", 2, 30, 9, 2, 1, 5, 1, 0), ("C", 1, 20, 9, 2, 0, 5, 1, 0), ("D", 1, 10, 9, 2, 0, 5, 1, 0),
            }));
            Assert.That(game.Teams.Select(t => (t.Side, t.Outcome, t.Score)), Is.EqualTo(new[] { (1, Outcomes.Lost, (int?)0), (2, Outcomes.Won, (int?)2) }));
        }
    }

    [Test]
    public void CarnageGames_WithoutATimestamp_EndWhenAPlayerOrASideComesBack_OrTheGameTimeJumps()
    {
        var workbook = Read(Workbook(("HR_MatchH", [
            Row("", "Team ID", "Games Played", "Wins", "Losses", "Kills", "Deaths", "Game Time", "TimeStamp"),
            Row("A", 1, 1, 1, 0, 5, 1, 600, 0), Row("B", 0, 1, 0, 1, 4, 2, 600, 0),
            // A comes back: a new game
            Row("A", 1, 1, 1, 0, 6, 1, 610, 0), Row("C", 0, 1, 0, 1, 1, 2, 610, 0),
            // Side 1 comes back after side 0: a new game
            Row("D", 1, 1, 0, 1, 2, 2, 610, 0), Row("E", 0, 1, 1, 0, 3, 2, 610, 0),
            // The game time jumps
            Row("F", 0, 1, 1, 0, 3, 2, 900, 0), Row("G", 1, 1, 0, 1, 3, 2, 900, 0)])));
        var tab = new GamesTab { Sheet = "HR_MatchH", Season = "late-league/S6", Game = "reach", Scrims = true };

        var games = RecordedGameParser.Parse("ll", tab, workbook, []);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(games.Select(g => string.Join(",", g.Players.Select(p => p.Gamertag))), Is.EqualTo(expected4));
            Assert.That(games.Select(g => g.SourceKey), Is.EqualTo(expected5));
            Assert.That(games.Select(g => (g.PlayedAt, g.IsScrim)), Is.All.EqualTo(((DateTime?)null, true)));
        }
    }

    /// <summary>The games of a sheet of rows without timestamps, each its players' names.</summary>
    private static IEnumerable<string> CarnagePlayers(List<string> warnings, params object?[][] rows)
        => RecordedGameParser.Parse("ll", new GamesTab { Sheet = "G", Season = "ll/S", Game = "halo3" }, Read(Workbook(("G", [CarnageHeader, .. rows]))), warnings)
            .Select(g => string.Join(",", g.Players.Select(p => p.Gamertag)));

    private static object?[] Untimed(string player, int team, int gameTime) => Carnage(player, team, team == 1, 10, null, gameTime);

    private static readonly string[] TwoJoinedGames = ["A,B,C,D", "E,F,G,H"];

    [Test]
    public void CarnageGames_ALateJoinerAfterItsGamesRows_IsOfThatGame_WhichLacksOneOfItsSide()
        => Assert.That(CarnagePlayers([],
            Untimed("A", 1, 1187), Untimed("B", 1, 1187), Untimed("C", 0, 1187), Untimed("D", 0, 1081),
            Untimed("E", 1, 629), Untimed("F", 1, 629), Untimed("G", 0, 629), Untimed("H", 0, 629)), Is.EqualTo(TwoJoinedGames));

    [Test]
    public void CarnageGames_ALateJoinerBeforeItsGamesRows_IsOfTheGameAfter()
        => Assert.That(CarnagePlayers([],
            Untimed("A", 1, 451), Untimed("B", 1, 451), Untimed("C", 0, 451), Untimed("D", 0, 451),
            Untimed("E", 1, 944), Untimed("F", 1, 1158), Untimed("G", 0, 1158), Untimed("H", 0, 1158)), Is.EqualTo(TwoJoinedGames));

    private static readonly string[] OneInterruptedGame = ["A,B,C,D,E,F,G,H"];

    [Test]
    public void CarnageGames_LateJoinersInTheMiddleOfAGame_DontSplitIt()
        => Assert.That(CarnagePlayers([],
            Untimed("A", 1, 1609), Untimed("B", 1, 1609), Untimed("C", 1, 1609), Untimed("D", 1, 1384), Untimed("E", 0, 1555),
            Untimed("F", 0, 1609), Untimed("G", 0, 1608), Untimed("H", 0, 1609)), Is.EqualTo(OneInterruptedGame));

    private static readonly string[] SecondOfTheSameSideFirst = ["A,B,C,D", "E,F,G,H"];

    [Test]
    public void CarnageGames_TheNextGame_StartingWithTheSideTheLastEndedOn_AFewSecondsOff_IsItsOwn()
        => Assert.That(CarnagePlayers([],
            Untimed("A", 0, 596), Untimed("B", 0, 596), Untimed("C", 1, 596), Untimed("D", 1, 596),
            Untimed("E", 1, 608), Untimed("F", 1, 608), Untimed("G", 0, 608), Untimed("H", 0, 607)), Is.EqualTo(SecondOfTheSameSideFirst));

    private static readonly string[] ThreeRunsLeftOut = ["ll/G: 3 games with only one side left out"];

    [Test]
    public void CarnageGames_RunsWithOneSideEach_AreNotJoinedToOneAnother()
    {
        var warnings = new List<string>();

        var games = CarnagePlayers(warnings, Untimed("A", 1, 600), Untimed("B", 1, 600), Untimed("A", 1, 500), Untimed("C", 0, 600)).ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(games, Is.Empty);
            Assert.That(warnings, Is.EqualTo(ThreeRunsLeftOut));
        }
    }

    private static readonly string[] TwoRunsLeftOut = ["ll/G: 2 games with only one side left out"];

    [Test]
    public void CarnageGames_TwoPartialCopiesOfDifferentTimes_AreNoGame()
    {
        var warnings = new List<string>();

        var games = CarnagePlayers(warnings, Untimed("A", 1, 500), Untimed("B", 1, 500), Untimed("C", 0, 900), Untimed("D", 0, 900)).ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(games, Is.Empty);
            Assert.That(warnings, Is.EqualTo(TwoRunsLeftOut));
        }
    }

    private static readonly string[] TheShorterGameOnly = ["B,C"];

    [Test]
    public void CarnageGames_AShorterGameBetweenTwoPartialCopies_IsItsOwn()
    {
        var warnings = new List<string>();

        var games = CarnagePlayers(warnings, Untimed("A", 1, 900), Untimed("B", 1, 300), Untimed("C", 0, 300), Untimed("D", 0, 900)).ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(games, Is.EqualTo(TheShorterGameOnly));
            Assert.That(warnings, Is.EqualTo(TwoRunsLeftOut));
        }
    }

    /// <summary>A whole game's rows: four a side (<paramref name="prefix"/>1 to 8), side 1's the winners.</summary>
    private static object?[][] Whole(string prefix, int gameTime, string? stamp = null)
        => [.. Enumerable.Range(1, 8).Select(i => Carnage(prefix + i, i <= 4 ? 1 : 0, i <= 4, 10, stamp, gameTime))];

    private static string Names(string prefix, params int[] numbers) => string.Join(",", numbers.Select(i => prefix + i));

    private static readonly string[] OneRunLeftOut = ["ll/G: 1 games with only one side left out"];

    [TestCase(600)]
    [TestCase(900)]
    public void CarnageGames_AShortRunBetweenTwoWholeGames_IsOfNeither(int nextGameTime)
    {
        var warnings = new List<string>();

        var games = CarnagePlayers(warnings, [.. Whole("A", 600), Untimed("X", 0, 77), .. Whole("B", nextGameTime)]).ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(games, Is.EqualTo(new[] { Names("A", 1, 2, 3, 4, 5, 6, 7, 8), Names("B", 1, 2, 3, 4, 5, 6, 7, 8) }));
            Assert.That(warnings, Is.EqualTo(OneRunLeftOut));
        }
    }

    [Test]
    public void CarnageGames_ALeaversSubstitute_AfterTheGamesRows_IsOfThatGame()
    {
        // Side 0 whole, side 1 three players, one who left after 400 seconds and the one who took the place for 590
        var warnings = new List<string>();

        var games = CarnagePlayers(warnings, [.. Whole("A", 1000)[4..], .. Whole("A", 1000)[..3], Untimed("Left", 1, 400), Untimed("Sub", 1, 590), .. Whole("B", 700)]).ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(games, Is.EqualTo(new[] { Names("A", 5, 6, 7, 8, 1, 2, 3) + ",Left,Sub", Names("B", 1, 2, 3, 4, 5, 6, 7, 8) }));
            Assert.That(warnings, Is.Empty);
        }
    }

    [Test]
    public void CarnageGames_ARunThatCouldBeEitherGames_IsOfNeither()
    {
        // The game before and the game after each lack a player of its side
        var warnings = new List<string>();

        var games = CarnagePlayers(warnings, [.. Whole("A", 1000)[4..], .. Whole("A", 1000)[..3], Untimed("X", 1, 500), .. Whole("B", 900)[..3], .. Whole("B", 900)[4..]]).ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(games, Is.EqualTo(new[] { Names("A", 5, 6, 7, 8, 1, 2, 3), Names("B", 1, 2, 3, 5, 6, 7, 8) }));
            Assert.That(warnings, Is.EqualTo(OneRunLeftOut));
        }
    }

    [TestCase(true, false)]
    [TestCase(false, true)]
    public void CarnageGames_ARunWhoseResultIsNotItsSides_IsNotJoined(bool lost, bool joined)
    {
        // Side 1 won the game before; a run of side 1 that lost is not its
        var warnings = new List<string>();

        var games = CarnagePlayers(warnings, [.. Whole("A", 1000)[4..], .. Whole("A", 1000)[..3], Carnage("X", 1, !lost, 10, null, 500)]).ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(games.Single().EndsWith(",X", StringComparison.Ordinal), Is.EqualTo(joined));
            Assert.That(warnings, Has.Count.EqualTo(joined ? 0 : 1));
        }
    }

    [Test]
    public void CarnageGames_RunsOfTwoPhases_AreNotJoined()
    {
        var warnings = new List<string>();

        var games = CarnagePlayers(warnings, [Untimed("X", 1, 500), Row("Playoffs", 0, 0, 0, 0, 0, 0), .. Whole("B", 900)[..3], .. Whole("B", 900)[4..]]).ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(games, Is.EqualTo(new[] { Names("B", 1, 2, 3, 5, 6, 7, 8) }));
            Assert.That(warnings, Is.EqualTo(OneRunLeftOut));
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void CarnageGames_ARowWithoutItsTimestamp_ButTheGamesTime_IsOfIt_AtItsEndOrInItsMiddle(bool inTheMiddle)
    {
        const string stamp = "Mon Aug 23 01:01:23 2021";
        var game = Whole("A", 774, stamp);
        var without = Carnage("X", 1, true, 10, null, 774);
        object?[][] rows = inTheMiddle ? [.. game[..2], without, .. game[2..3], .. game[4..]] : [.. game[4..], .. game[..3], without];
        var warnings = new List<string>();

        var games = CarnagePlayers(warnings, rows).ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(games.Single().Split(','), Has.Length.EqualTo(8).And.Member("X"));
            Assert.That(warnings, Is.Empty);
        }
    }

    private static readonly string[] OneStampedGame = ["A,B,C,D"];

    private const string AStamp = "Mon Aug 23 01:01:23 2021", ALaterStamp = "Mon Aug 23 01:20:36 2021";

    /// <summary>Two runs of both sides, of one game time, around a shorter run without a timestamp: one game only when they
    /// carry one timestamp.</summary>
    [TestCase(AStamp, AStamp, 1, 0)]
    [TestCase(AStamp, ALaterStamp, 2, 1)]
    [TestCase(null, null, 2, 1)]
    public void CarnageGames_TwoRunsOfBothSidesAroundARun_AreOneGame_OnlyOfOneTimestamp(string? first, string? second, int games, int leftOut)
    {
        // Without timestamps the second run starts with a player seen already, so it is a run of its own
        var again = second is null ? "A" : "E";
        var warnings = new List<string>();
        var parsed = RecordedGameParser.Parse("h3", new GamesTab { Sheet = "G", Season = "h3/S", Game = "halo3" }, Read(Workbook(("G", [CarnageHeader,
            Carnage("A", 1, true, 1, first, 774), Carnage("B", 0, false, 1, first, 774), Carnage("X", 1, true, 1, null, 500),
            Carnage(again, 1, true, 1, second, 774), Carnage("D", 0, false, 1, second, 774)]))), warnings);

        // Left on its own, the run between them has one side
        Assert.That((parsed.Count, warnings.Count), Is.EqualTo((games, leftOut)));
    }

    [Test]
    public void CarnageGames_ARowWithoutItsGameTime_PlayedTheWholeGame()
    {
        var games = CarnagePlayers([], [.. Whole("A", 1000)[4..7], Row("A8", 0, 1, 0, 1, 0, 10, 2, 9, 0, 5, 1, null, null, null), .. Whole("A", 1000)[..3], Untimed("X", 1, 500)]);

        Assert.That(games.Single().Split(','), Has.Length.EqualTo(8).And.Member("X"));
    }

    [TestCase(null, 600, false)]
    [TestCase(600, null, false)]
    [TestCase(null, 600, true)]
    [TestCase(600, null, true)]
    public void CarnageGames_ARunBesideAGame_EitherWithoutAGameTime_IsNotJoined(int? gameTime, int? runTime, bool runFirst)
    {
        object?[] Line(string player, int team, int? time) => Row(player, team, 1, team, 1 - team, 0, 10, 2, 9, 0, 5, 1, time, null, null);
        var warnings = new List<string>();

        object?[][] game = [Line("A", 1, gameTime), Line("B", 0, gameTime)];
        var run = Line("A", 1, runTime);

        var games = CarnagePlayers(warnings, runFirst ? [run, .. game] : [.. game, run]).ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(games, Is.EqualTo(OneGameOfTwo));
            Assert.That(warnings, Is.EqualTo(OneRunLeftOut));
        }
    }

    private static readonly string[] OneGameOfTwo = ["A,B"];

    [Test]
    public void CarnageGames_ALateJoinerWithoutATimestamp_InTheMiddleOfAStampedGame_IsOfIt()
    {
        const string stamp = "Mon Aug 23 01:01:23 2021";
        var games = RecordedGameParser.Parse("h3", new GamesTab { Sheet = "G", Season = "h3/S", Game = "halo3" }, Read(Workbook(("G", [CarnageHeader,
            Carnage("A", 1, true, 1, stamp, 774), Carnage("B", 0, false, 1, stamp, 774), Carnage("C", 1, true, 1, null, 500), Carnage("D", 0, false, 1, stamp, 774)]))), []);

        Assert.That(games.Select(g => string.Join(",", g.Players.Select(p => p.Gamertag))), Is.EqualTo(OneStampedGame));
    }

    private static readonly string[] StubLeftOut = ["h3/G: 1 games with only one side left out"];

    [Test]
    public void CarnageGames_ARowWithoutItsTimestamp_IsOfTheGameAfter_AndAStubOfAnotherTimestampStaysLeftOut()
    {
        // The game before is whole: the unstamped row can only be the next's
        const string first = "Mon Aug 23 01:01:23 2021", second = "Mon Aug 23 01:20:36 2021", stub = "Sat Jul 16 23:40:46 2022";
        var warnings = new List<string>();
        var workbook = Read(Workbook(("G", [CarnageHeader, .. Whole("A", 774, first),
            Carnage("C", 1, true, 1, null, 680), Carnage("D", 1, true, 1, second, 680), Carnage("E", 0, false, 1, second, 680), Carnage("G", 0, false, 1, second, 680),
            Carnage("F", 0, true, 1, stub, 77)])));

        var games = RecordedGameParser.Parse("h3", new GamesTab { Sheet = "G", Season = "h3/S", Game = "halo3" }, workbook, warnings);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(games.Select(g => (g.SourceKey, string.Join(",", g.Players.Select(p => p.Gamertag)))), Is.EqualTo(new[]
            {
                ("h3/G@20210823010123", Names("A", 1, 2, 3, 4, 5, 6, 7, 8)), ("h3/G@20210823012036", "C,D,E,G"),
            }));
            Assert.That(warnings, Is.EqualTo(StubLeftOut));
        }
    }

    [Test]
    public void CarnageGames_SharingATimestamp_GetTheirOwnKeys_AndASheetWithoutKillsHasNone()
    {
        const string stamp = "Mon Jul 11 18:02:15 2022";
        var workbook = Read(Workbook(
            ("Twice", [CarnageHeader, Carnage("A", 1, true, 1, stamp), Carnage("B", 0, false, 1, stamp), Carnage("C", 1, true, 1, "Mon Jul 11 18:30:00 2022"), Carnage("D", 0, false, 1, "Mon Jul 11 18:30:00 2022"),
                Carnage("E", 1, true, 1, stamp), Carnage("F", 0, false, 1, stamp)]),
            ("NoKills", [Row("Player", "Team"), Row("A", 1)])));

        var games = RecordedGameParser.Parse("w", new GamesTab { Sheet = "Twice", Season = "w/S", Game = "halo3" }, workbook, []);
        var warnings = new List<string>();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(games.Select(g => g.SourceKey), Is.EqualTo(expected6));
            Assert.That(RecordedGameParser.Parse("w", new GamesTab { Sheet = "NoKills", Season = "w/S", Game = "halo3" }, workbook, warnings), Is.Empty);
            Assert.That(RecordedGameParser.Parse("w", new GamesTab { Sheet = "Missing", Season = "w/S", Game = "halo3" }, workbook, warnings), Is.Empty);
            Assert.That(warnings, Is.EqualTo(expected7));
        }
    }

    private static readonly string[] OneSideLeftOut = ["w/NoTeams: 2 games with only one side left out"];
    private static readonly string[] GalvannOnly = ["Galvann"];

    [Test]
    public void CarnageGames_WithoutTeamsOrTimestamps_SplitAtAPlayerSeenAgain_AndOneSideIsLeftOut()
    {
        // No team column: every player is side 1, so each game has one side; a row of blanks marks nothing
        var workbook = Read(Workbook(("NoTeams", [Row("Player", "Kills", "Deaths"), Row("A", 5, 1), Row(" ", " "), Row("A", 3, 2)])));
        var warnings = new List<string>();

        var games = RecordedGameParser.Parse("w", new GamesTab { Sheet = "NoTeams", Season = "w/S", Game = "halo3" }, workbook, warnings);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(games, Is.Empty);
            Assert.That(warnings, Is.EqualTo(OneSideLeftOut));
        }
    }

    [Test]
    public void BlockGames_WinnerFirstTitlesWithNoPhase_AndNoGamesColumn_AreRegularSeasonGamesOfWhoPlayed()
    {
        // DJBluePDX's Game Results: "A over B 5-3 - host", one title spelling it "pver"; a Wins column but no Games one, each
        // side's totals row without a team, a "Postgame Page" banner over the header
        object?[] banner = Row(null, null, null, null, "Postgame Page 1");
        object?[] header = Row("Team", "Player", "Wins", "Minutes", "Goals", "Kills", "Assists", "Deaths", "Carrier Kill");
        var workbook = Read(Workbook(("Game Results", [
            Row("Nightfall over Poggies 5-3 - RandyJacksonBK"), banner, header,
            Row("Nightfall", "x Zeg x", 1, 33, 5, 158, 0, 133, 4),
            Row(null, null, 1, 33, 5, 158, 0, 133, 4),
            Row(":POGGIES:", "ASpence501", 0, 33, 3, 138, 1, 127, 2),
            Row("Totals:", null, 0, 33, 3, 138, 1, 127, 2),
            Row("BOGO Margs pver Fat Mav 5-1 - Nihilus NH"), banner, header,
            Row("BOGO Margs", "Judasey", 1, 22, 5, 103, 7, 79),
            Row("Fat Mav", "Regresser", 0, 22, 1, 75, 6, 109),
            Row("Fat Mav", "Benched", 0, 22)])));
        var warnings = new List<string>();

        var games = RecordedGameParser.Parse("djblue", new GamesTab { Sheet = "Game Results", Season = "djblue/Team Statistics", Game = "halo3", Layout = GamesLayout.Blocks }, workbook, warnings);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(games.Select(g => string.Join(" ", g.Teams.Select(t => $"{t.Name}:{t.Outcome}:{t.Score}"))), Is.EqualTo(DjBlueGames));
            Assert.That(games.Select(g => g.IsPlayoffs), Is.All.False);
            Assert.That(games.SelectMany(g => g.Players).Select(p => $"{p.Gamertag}:{p.CarrierKills}"), Is.EqualTo(DjBluePlayers), "Benched has no stats: he didn't play");
            Assert.That(warnings, Is.Empty);
        }
    }

    [Test]
    public void BlockGames_ATitleWithAnImpossibleDate_HasNoPlayedAt()
    {
        // 2/30 doesn't exist: BlockDate's ArgumentOutOfRangeException is caught and the game is dated null, not thrown
        object?[] header = Row("Team", "Player", "Games Played", "Wins", "Minutes", "Goals", "Kills", "Assists", "Deaths", "Carrier Kills");
        var workbook = Read(Workbook(("Game Results", [Row("Template"),
            Row("Week 1 - 2/30/19 - Tuna over Damage (5-2)"), header,
            Row("Tuna", "imShad (c)", 1, 1, 17.6, 0, 73, 1, 44, 2),
            Row("Damage", "godwit1ivy (c)", 1, 0, 16.5, 1, 56, 0, 62, 1)])));
        var warnings = new List<string>();

        var games = RecordedGameParser.Parse("wl19", new GamesTab { Sheet = "Game Results", Season = "wl19/Stats", Game = "halo3", Layout = GamesLayout.Blocks }, workbook, warnings);

        Assert.That(games.Single().PlayedAt, Is.Null);
    }

    [Test]
    public void BlockGames_ATitleWithNoHeaderAfterIt_IsNoGame()
    {
        var workbook = Read(Workbook(("Game Results", [Row("Template"), Row("Week 1 - 1/28/19 - Our Lady Tuna over Collateral Damage (5-2)"), Row("Not a header")])));
        var warnings = new List<string>();

        var games = RecordedGameParser.Parse("wl19", new GamesTab { Sheet = "Game Results", Season = "wl19/Stats", Game = "halo3", Layout = GamesLayout.Blocks }, workbook, warnings);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(games, Is.Empty);
            Assert.That(warnings, Is.Empty);
        }
    }

    [Test]
    public void StatsRows_BlankOrWithoutAGamertag_AreSkipped_AndADatesTabWithoutTimestampsDatesNothing()
    {
        var config = new HistoricalSourceConfig { Season = new SeasonDefaults { Name = "S" }, Tabs = [new() { Name = "Stats", DatesSheet = "Matches" }] };
        var xlsx = Workbook(
            ("Stats", [Row("Player", "Team", "Kills"), Row("Galvann", "Silly Kids", 5), Row(" ", " "), Row("(c)", "Silly Kids", 3)]),
            ("Matches", [Row("Player", "Kills"), Row("Galvann", 5)]));

        var season = SeasonStatsParser.Parse("s", config, Read(xlsx), []).Single();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(season.Players.Select(p => p.Gamertag), Is.EqualTo(GalvannOnly));
            Assert.That(season.FirstPlayedAt, Is.Null);
        }
    }

    [TestCase("Mon Jul 11 18:02:15 2022", 2022, 7, 11)]
    [TestCase("12/8/2020 17:32:20", 2020, 12, 8)]
    [TestCase("0", null, null, null)]
    [TestCase("", null, null, null)]
    public void Timestamps(string text, int? year, int? month, int? day)
        => Assert.That(RecordedGameParser.Timestamp(text)?.Date, Is.EqualTo(year is null ? (DateTime?)null : new DateTime(year.Value, month!.Value, day!.Value)));

    [Test]
    public void BlockGames_AreATitleThenEachTeamsPlayers()
    {
        object?[] header = Row("Team", "Player", "Games Played", "Wins", "Minutes", "Goals", "Kills", "Assists", "Deaths", "Carrier Kills");
        var workbook = Read(Workbook(("Game Results", [
            Row("Template"), header, Row(null, null, 0, 0), Row("Totals:", null, 0),
            Row("Week 1 - 1/28/19 - Our Lady Tuna over Collateral Damage (5-2) RECORDED https://xboxdvr.com/x"),
            Row(null, null, null, null, null, "Postgame Page 1"),
            header,
            Row("Our Lady Tuna", "imShad (c)", 1, 1, 17.6, 0, 73, 1, 44, 2),
            Row("Our Lady Tuna", "Benched", 0, 0, 0, 0, 0, 0, 0, 0),
            Row("Totals:", null, 1, 1),
            Row("Collateral Damage", "godwit1ivy (c)", 1, 0, 16.5, 1, 56, 0, 62, 1),
            Row("Sub", "Sherbetshake", 1, 0, 7.9, 0, 33, 0, 34, 0),
            Row("Playoffs Round 1 - Tuna tied Damage 5-5"),
            header,
            Row("Tuna", "imShad", 1, 0, 10, 2, 10, 0, 10, 0),
            Row(null, null, 1, 0, 10),
            Row("Damage", "godwit1ivy", 1, 0, 10, 3, 10, 0, 10, 0),
            Row("Week 2 - Forfeit over Nobody - NO STATS"), header])));
        var warnings = new List<string>();

        var games = RecordedGameParser.Parse("wl19", new GamesTab { Sheet = "Game Results", Season = "wl19/Stats", Game = "halo3", Layout = GamesLayout.Blocks }, workbook, warnings);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(warnings, Is.Empty);
            Assert.That(games.Select(g => (g.SourceKey, g.PlayedAt, g.IsPlayoffs)), Is.EqualTo(new[]
            {
                ("wl19/Game Results#4", (DateTime?)new DateTime(2019, 1, 28, 0, 0, 0, DateTimeKind.Utc), false),
                ("wl19/Game Results#12", null, true),
                ("wl19/Game Results#17", null, false),
            }));
            Assert.That(games[2].Teams.Select(t => (t.Name, t.Outcome)), Is.EqualTo(new[] { ((string?)"Forfeit", Outcomes.Won), ("Nobody", Outcomes.Lost) }),
                "A block without stats is its title's game");
            var first = games[0];
            Assert.That(first.Players.Select(p => (p.Gamertag, p.Side, p.Kills, p.Goals, p.CarrierKills)), Is.EqualTo(new[]
            {
                ("imShad", 1, 73, (int?)0, (int?)2), ("godwit1ivy", 2, 56, 1, 1), ("Sherbetshake", 2, 33, 0, 0),
            }), "A player who didn't play is left out; a sub plays for the side above them");
            Assert.That(first.Teams.Select(t => (t.Side, t.Name, t.Outcome, t.Score)), Is.EqualTo(new[]
            {
                (1, (string?)"Our Lady Tuna", Outcomes.Won, (int?)5), (2, "Collateral Damage", Outcomes.Lost, 2),
            }));
            Assert.That(games[1].Teams.Select(t => (t.Outcome, t.Score)), Is.All.EqualTo((Outcomes.Tie, (int?)5)));
        }
    }

    [Test]
    public void APlayersList_IsReadByItsHeaders()
    {
        var sheet = Read(Workbook(("Player Masterlist", [Row("Gamertag", "Discord", "Discord ID", "Location", "System"),
            Row("ACE B", "S1lent", "167049601508048896", "Central", "PC"), Row(null, "nobody"), Row("Solo")]))).Sheet("Player Masterlist")!;

        var players = PlayersListParser.Parse("late-league", sheet);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(players.Select(p => (p.Gamertag, p.DiscordUsername, p.DiscordId, p.Region, p.System, p.SourceKey)), Is.EqualTo(new[]
            {
                ("ACE B", (string?)"S1lent", (string?)"167049601508048896", (string?)"Central", (string?)"PC", (string?)"late-league/Player Masterlist"),
                ("Solo", null, null, null, null, "late-league/Player Masterlist"),
            }));
            Assert.That(players[0].DiscordUserId, Is.EqualTo(167049601508048896L));
            Assert.That(PlayersListParser.Parse("x", Read(Workbook(("P", [Row("Name"), Row("a")]))).Sheet("P")!), Is.Empty, "No Gamertag column");
            Assert.That(PlayersListParser.Parse("x", Read(Workbook(("P", [Row("Gamertag")]))).Sheet("P")!), Is.Empty);
        }
    }

    [Test]
    public void APlayersList_ASummaryRow_IsDropped_ButAGamertagContainingTheWordIsKept()
    {
        var sheet = Read(Workbook(("Player Masterlist", [Row("Gamertag", "Discord"),
            Row("Total", "x"), Row("Totals:", "y"), Row("Total Attacker", "z"), Row("Average Joe", "w")]))).Sheet("Player Masterlist")!;

        var players = PlayersListParser.Parse("late-league", sheet);

        Assert.That(players.Select(p => p.Gamertag), Is.EqualTo(KeptWordPlayers));
    }

    [Test]
    public void ARosterTable_GivesEachPlayerTheirTeam()
    {
        var sheet = Read(Workbook(("TeamInfo", [Row("Seed #", "Team Name", "Player Name", "Location"), Row("Seed 1", "Silly Kids", "Galvann (c)", "West"), Row("Seed 1", "Silly Kids", "e Jolts", "East"), Row("Seed 2", "Never Last", "Invayda Zim", "South")]))).Sheet("TeamInfo")!;

        var teams = RosterParser.Parse(sheet);

        Assert.That(teams, Is.EquivalentTo(new Dictionary<string, string>
        {
            [HistoricalKeys.Normalize("Galvann")] = "Silly Kids", [HistoricalKeys.Normalize("e Jolts")] = "Silly Kids", [HistoricalKeys.Normalize("Invayda Zim")] = "Never Last",
        }));
    }

    [Test]
    public void ADraftSheet_GivesEachPlayerTheirColumnsTeam_SkippingOtherRows_AndAPlayerOnTwoKeepsTheFirst()
    {
        var sheet = Read(Workbook(("Teams", [
            Row("Draft Sheet - presented by someone"),
            Row(null, "SEASON COMPLETE", "Seed 1"),
            Row("Team Name:", "Bears", "Beer"),
            Row("Record", "3-15", "16-2"),
            Row("Captain:", "a Bears Nutz", "Solace VIII"),
            Row("Current Grade", "E", "S"),
            Row("Player 2", "TommyWstSide", "Myst the Cold"),
            Row("1st Round:", "Galvann", "Solace VIII"),
            Row("Draft Pool"),
            Row("Gamertag", null, "Discord"),
            Row("Somebody Else", null, "someone#1")]))).Sheet("Teams")!;

        var teams = RosterParser.Parse(sheet);

        Assert.That(teams.OrderBy(t => t.Value).ThenBy(t => t.Key).Select(t => t.Value), Is.EqualTo(expected9));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(teams[HistoricalKeys.Normalize("Solace VIII")], Is.EqualTo("Beer"));
            Assert.That(teams[HistoricalKeys.Normalize("Galvann")], Is.EqualTo("Bears"));
            Assert.That(teams.ContainsKey(HistoricalKeys.Normalize("Somebody Else")), Is.False, "The draft pool is no team's");
        }
    }

    [TestCase("Team", "Gamertag")]
    [TestCase("Team", "Player")]
    [TestCase("Team Names", "Player")]
    public void ARosterTableHeadedTeamAndGamertag_SkipsARowMissingEither(string teamHeader, string playerHeader)
    {
        var sheet = Read(Workbook(("TeamInfo", [Row(teamHeader, playerHeader), Row("Silly Kids", "Galvann"), Row(null, "No Team"), Row("Never Last", null)]))).Sheet("TeamInfo")!;

        var teams = RosterParser.Parse(sheet);

        Assert.That(teams, Is.EquivalentTo(new Dictionary<string, string> { [HistoricalKeys.Normalize("Galvann")] = "Silly Kids" }));
    }

    [Test]
    public void ADraftSheetsBlocksSideBySide_EachKeepTheirTeams()
    {
        var sheet = Read(Workbook(("Draft", [
            Row("Team Name", "Bears", null, "Team Name", "Beer"),
            Row("Captain", "a Bears Nutz", null, "Captain", "Solace VIII")]))).Sheet("Draft")!;

        var teams = RosterParser.Parse(sheet);

        Assert.That(teams, Is.EquivalentTo(new Dictionary<string, string>
        {
            [HistoricalKeys.Normalize("a Bears Nutz")] = "Bears", [HistoricalKeys.Normalize("Solace VIII")] = "Beer",
        }));
    }

    [Test]
    public void ADraftSheetsNamelessTeams_AreNamedAfterTheirCaptains_EvenWhenTheTeamNameRowIsOnlyItsLabel()
    {
        var sheet = Read(Workbook(("Legacy Draft Sheet", [
            Row(null, "Team Name:"),
            Row(null, "Captain", "ActiveHate", "Sauted Smurf (c)"),
            Row(null, "Player 1", "Havoc Puppies", "MuNgO PuNgO")]))).Sheet("Legacy Draft Sheet")!;

        var teams = RosterParser.Parse(sheet);

        Assert.That(teams, Is.EquivalentTo(new Dictionary<string, string>
        {
            [HistoricalKeys.Normalize("ActiveHate")] = "ActiveHate", [HistoricalKeys.Normalize("Havoc Puppies")] = "ActiveHate",
            [HistoricalKeys.Normalize("Sauted Smurf")] = "Sauted Smurf", [HistoricalKeys.Normalize("MuNgO PuNgO")] = "Sauted Smurf",
        }));
    }

    [Test]
    public void ADraftSheetWithDuoCaptains_MapsBothCaptainsWithPlayerAliases()
    {
        var sheet = Read(Workbook(("Pro Team Chart", [
            Row("Team Name:", "The Menz Fan Club (MFC)"),
            Row("Captain", "Hells/Scullen"),
            Row("1st Round:", "Solace"),
            Row("2nd Round:", "Kuanic (zahils)")]))).Sheet("Pro Team Chart")!;
        var names = new Dictionary<string, string> { ["Hells"] = "Hells Angel cx", ["Scullen"] = "Scullen cx", ["Solace"] = "Solace VIII" };

        var teams = RosterParser.Parse(sheet, null, names);

        Assert.That(teams, Is.EquivalentTo(new Dictionary<string, string>
        {
            [HistoricalKeys.Normalize("Hells Angel cx")] = "The Menz Fan Club (MFC)",
            [HistoricalKeys.Normalize("Scullen cx")] = "The Menz Fan Club (MFC)",
            [HistoricalKeys.Normalize("Solace VIII")] = "The Menz Fan Club (MFC)",
            [HistoricalKeys.Normalize("Kuanic")] = "The Menz Fan Club (MFC)",
        }));
    }

    [Test]
    public void ARosterInAnotherSource_FillsTheTeamOfItsSeasonsPlayersWhoseStatsNameNone()
    {
        List<HistoricalSourceContent> sources =
        [
            Source("stats", new HistoricalSourceConfig { Season = new SeasonDefaults { Name = "Summer League 2025", Game = "infinite" }, Tabs = [new() { Name = "Stats" }] },
                Workbook(("Stats", [Row("Player", "Team", "Games", "Kills"), Row("A", null, 4, 10), Row("B", null, 4, 5), Row("C", "Own Team", 4, 1), Row("D", null, 4, 1)]))),
            Source("draft", new HistoricalSourceConfig { Rosters = [new() { Sheet = "Draft", Season = "stats" }, new() { Sheet = "Missing", Season = "stats" }, new() { Sheet = "Draft", Season = "nothing" }] },
                Workbook(("Draft", [Row("Team Name:", null, "The   Beer"), Row("Captain:", "A", "B"), Row("Player 2", "C", null)]))),
        ];

        var build = HistoricalArchiveBuilder.Build(sources, new HashSet<string> { "draft" });

        var teams = build.Input.Seasons.Seasons.Single().Players.ToDictionary(p => p.Gamertag, p => p.TeamName);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(teams, Is.EqualTo(new Dictionary<string, string?> { ["A"] = "A", ["B"] = "The Beer", ["C"] = "Own Team", ["D"] = null }));
            Assert.That(build.Seasons, Is.EquivalentTo(expected10), "The roster's season is the changed source's");
            Assert.That(build.Warnings, Does.Contain("draft: roster 'Missing' not read (no such sheet)"));
            Assert.That(build.Warnings, Does.Contain("draft: roster 'Draft' not read (no season from nothing)"));
        }
    }

    [Test]
    public void StandingsInItsOwnAndAnotherSource_GoOnTheirSeasonsRegularSeason()
    {
        List<HistoricalSourceContent> sources =
        [
            Source("stats", new HistoricalSourceConfig
                {
                    Season = new SeasonDefaults { Name = "Summer League 2025", Game = "infinite" },
                    Tabs = [new() { Name = "Stats" }, new() { Name = "Playoff Stats", IsPlayoffs = true }],
                    Standings = [new() { Sheet = "Standings", Ranked = true }],
                },
                Workbook(("Stats", [Row("Player", "Team", "Games", "Kills"), Row("A", "Alpha", 4, 10)]),
                    ("Playoff Stats", [Row("Player", "Team", "Games", "Kills"), Row("A", "Alpha", 2, 3)]),
                    ("Standings", [Row("Team", "Wins", "Losses"), Row("Alpha", 9, 1), Row("Bravo", 1, 9)]))),
            Source("chart", new HistoricalSourceConfig
                {
                    Standings = [new() { Sheet = "Team Chart", Season = "stats", Layout = StandingsLayout.Columns, Anchor = "Team Name:" },
                        new() { Sheet = "Missing", Season = "stats" }, new() { Sheet = "Team Chart", Season = "nothing", Layout = StandingsLayout.Columns }],
                },
                Workbook(("Team Chart", [Row("Playoff Ending", "1st", "2nd"), Row("Team Name:", "Alpha", "Bravo")]))),
        ];

        var build = HistoricalArchiveBuilder.Build(sources, new HashSet<string> { "chart" });

        var regular = build.Input.Seasons.Seasons.Single(s => !s.IsPlayoffs);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(regular.Teams.Select(t => (t.TeamName, t.Rank, t.Finish, t.Wins, t.Losses)), Is.EqualTo(new (string, int?, int?, int?, int?)[]
            {
                ("Alpha", 1, null, 9, 1), ("Bravo", 2, null, 1, 9), ("Alpha", null, 1, null, null), ("Bravo", null, 2, null, null),
            }));
            Assert.That(build.Input.Seasons.Seasons.Single(s => s.IsPlayoffs).Teams, Is.Empty);
            Assert.That(build.Seasons, Is.EquivalentTo(StatsAndPlayoffStats), "The standings' season is the changed source's");
            Assert.That(build.Warnings, Does.Contain("chart: standings 'Missing' not read (no such sheet, or no table)"));
            Assert.That(build.Warnings, Does.Contain("chart: standings 'Team Chart' not read (no season from nothing)"));
        }
    }

    [Test]
    public void AStandingsTeamSpelledAlmostAsTheStatsTeam_TakesTheStatsName()
    {
        List<HistoricalSourceContent> sources =
        [
            Source("stats", new HistoricalSourceConfig
                {
                    Season = new SeasonDefaults { Name = "Fall League 2024", Game = "infinite" },
                    Tabs = [new() { Name = "Stats" }],
                    Standings = [new() { Sheet = "Standings", Ranked = true }],
                },
                Workbook(("Stats", [Row("Player", "Team", "Games", "Kills"), Row("A", "Chemical Imbalance", 4, 10), Row("B", "Like Clockwork", 4, 1), Row("C", "Alpha", 4, 1),
                        Row("D", "Puffy Grifbussy", 4, 1), Row("E", "Buff Oily Men (& Women)", 4, 1), Row("F", "SML08 All Stars + Kazink", 4, 1)]),
                    ("Standings", [Row("Team", "Wins", "Losses"), Row("Chemical Inbalance", 15, 3), Row("like  clockwork!", 14, 4), Row("Bravo", 1, 9), Row("Alpah Team", 1, 9),
                        Row("Puffy Grifbussy (WINNER)", 9, 1), Row("Buff Oily Men (& Women)", 5, 5), Row("SML08 All Stars and Kazink", 4, 6), Row("(TBD)", 0, 0)]))),
        ];

        var teams = HistoricalArchiveBuilder.Build(sources).Input.Seasons.Seasons.Single().Teams.Select(t => t.TeamName);

        Assert.That(teams, Is.EqualTo(StatsNamesOfStandingsTeams),
            "A few letters off, the same letters, or the name without a note in brackets is the stats' team; a team no stats name, or one further off, keeps its own name");
    }

    [Test]
    public void AwardsInItsOwnAndAnotherSource_GoOnTheirSeasonsRegularSeason_AsTheSeasonSpellsItsPlayersAndTeams()
    {
        List<HistoricalSourceContent> sources =
        [
            Source("stats", new HistoricalSourceConfig
                {
                    Season = new SeasonDefaults { Name = "Winter League 2023", Game = "infinite" },
                    Tabs = [new() { Name = "Stats" }, new() { Name = "Playoff Stats", IsPlayoffs = true }],
                    Awards = [new() { Sheet = "Records", Layout = AwardsLayout.Records }],
                },
                Workbook(("Stats", [Row("Player", "Team", "Games", "Kills"), Row("yLuxe", "Ram Ranch", 4, 10), Row("Sisum", "WYLASS", 4, 1)]),
                    ("Playoff Stats", [Row("Player", "Team", "Games", "Kills"), Row("yLuxe", "Ram Ranch", 2, 3)]),
                    ("Records", [Row("category", "description", "record_value", "holder", "team_or_captain"),
                        Row("Individual", "Most Kills", 134, "SISUM", "wylass"), Row("Team Records", "Most Goals", 9, "Ram  Ranch", "yLuxe")]))),
            Source("book", new HistoricalSourceConfig
                {
                    Awards =
                    [
                        new() { Sheet = "Record Book", Layout = AwardsLayout.Seasons, Awards = new() { ["MVP"] = "" }, Seasons = new() { ["Season 1"] = "stats", ["Season 2"] = "nothing" } },
                        new() { Sheet = "Missing", Season = "stats" },
                        new() { Sheet = "Empty", Season = "stats" },
                        new() { Sheet = "Achievements", Season = "stats" },
                    ],
                },
                Workbook(("Record Book", [Row("WL23 Season 1 Champions", "MVP: YLUXE"), Row("SL24 Season 2 Champions", "MVP: Someone")]), ("Empty", [Row("")]),
                    ("Achievements", [Row("Divine Blade"), Row("Newbie")]))),
        ];

        var build = HistoricalArchiveBuilder.Build(sources, new HashSet<string> { "book" });

        var regular = build.Input.Seasons.Seasons.Single(s => !s.IsPlayoffs);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(regular.Awards.Select(a => (a.Name, a.Winner, a.IsTeam, a.Team, a.Value)), Is.EqualTo(new (string, string, bool, string?, string?)[]
            {
                ("Most Kills", "Sisum", false, "WYLASS", "134"), ("Team Most Goals", "Ram Ranch", true, null, "9"), ("MVP", "yLuxe", false, null, null), ("Divine Blade", "Newbie", false, null, null),
            }), "A winner who is none of the season's players keeps their name");
            Assert.That(build.Input.Seasons.Seasons.Single(s => s.IsPlayoffs).Awards, Is.Empty);
            Assert.That(build.Seasons, Is.EquivalentTo(StatsAndPlayoffStats), "The awards' season is the changed source's");
            Assert.That(build.Warnings, Does.Contain("book: awards 'Record Book' not read (no season from nothing)"));
            Assert.That(build.Warnings, Does.Contain("book: awards 'Missing' not read (no such sheet)"));
            Assert.That(build.Warnings, Does.Contain("book: awards 'Empty' not read (no awards in it)"));
        }
    }

    [Test]
    public void ABracketInAnotherSource_GoesOnItsSeasonsRegularSeason_ItsTeamsUnderTheSeasonsNames()
    {
        List<HistoricalSourceContent> sources =
        [
            Source("stats", new HistoricalSourceConfig
                {
                    Season = new SeasonDefaults { Name = "Winter League 2025", Game = "infinite" },
                    Tabs = [new() { Name = "Stats" }, new() { Name = "Playoff Stats", IsPlayoffs = true }],
                },
                Workbook(("Stats", [Row("Player", "Team", "Games", "Kills"), Row("A", "Like Clockwork", 4, 10), Row("B", "Chemical Imbalance", 4, 1)]),
                    ("Playoff Stats", [Row("Player", "Team", "Games", "Kills"), Row("A", "Like Clockwork", 2, 3)]))),
            Source("schedule", new HistoricalSourceConfig
                {
                    Brackets =
                    [
                        new() { Sheet = "Playoffs", Season = "stats", Slots = [new() { Round = 1, Home = "C3", Away = "C5", Score = "C4", Winner = "E4", HomeSeed = "B3", AwaySeed = "B5" }] },
                        new() { Sheet = "Missing", Season = "stats" },
                        new() { Sheet = "Playoffs", Season = "nothing" },
                    ],
                },
                // Rows 1 and 2 are empty: the cells are the sheet's own
                Workbook(("Playoffs", [Row(), Row(), Row(null, "S1", "Like Clockwork (Sab)"), Row(null, null, "vs (2-1)", null, "Chemical Inbalance"), Row(null, "S2", "Chemical Inbalance (Chem)")]))),
        ];

        var build = HistoricalArchiveBuilder.Build(sources, new HashSet<string> { "schedule" });

        var series = build.Input.Seasons.Seasons.Single(s => !s.IsPlayoffs).Bracket!.Series.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((series.Home, series.Away, series.HomeSeed, series.AwaySeed, series.HomeWins, series.AwayWins, series.Winner),
                Is.EqualTo(("Like Clockwork", "Chemical Imbalance", (int?)1, (int?)2, (int?)1, (int?)2, (SeasonMatchSide?)SeasonMatchSide.Away)));
            Assert.That(build.Input.Seasons.Seasons.Single(s => s.IsPlayoffs).Bracket, Is.Null);
            Assert.That(build.Seasons, Is.EquivalentTo(StatsAndPlayoffStats), "The bracket's season is the changed source's");
            Assert.That(build.Warnings, Does.Contain("schedule: no bracket sheet 'Missing'"));
            Assert.That(build.Warnings, Does.Contain("schedule: bracket 'Playoffs' not read (no season from nothing)"));
        }
    }

    [Test]
    public void ABracketTeamTheTemplatesPlaceholderNames_TakesItsAlias()
    {
        // H3 Action 2022: the schedule's PLAYOFFS seeds RDG NHL's never-named team as "Team Name", a template's placeholder elsewhere
        List<HistoricalSourceContent> sources =
        [
            Source("stats", new HistoricalSourceConfig
                {
                    Season = new SeasonDefaults { Name = "2022 H3 Action League", Game = "halo3" },
                    Tabs = [new() { Name = "Stats" }],
                },
                Workbook(("Stats", [Row("Player", "Team", "Games", "Kills"), Row("A", "Alpha", 4, 10), Row("R", "RDG NHL", 4, 1)]))),
            Source("schedule", new HistoricalSourceConfig
                {
                    Brackets = [new() { Sheet = "PLAYOFFS", Season = "stats", Slots = [new() { Round = 1, Home = "C3", Away = "C5", Score = "C4", Winner = "E4", HomeSeed = "B3", AwaySeed = "B5" }],
                        Aliases = new() { ["Team Name"] = "RDG NHL" } }],
                },
                Workbook(("PLAYOFFS", [Row(), Row(), Row(null, "3rd", "Alpha"), Row(null, null, "vs (2-0)", null, "Alpha"), Row(null, "6th", "Team Name")]))),
        ];

        var series = HistoricalArchiveBuilder.Build(sources).Input.Seasons.Seasons.Single().Bracket!.Series.Single();

        Assert.That((series.Home, series.Away), Is.EqualTo(("Alpha", "RDG NHL")));
    }

    [Test]
    public void ABracketInItsSeasonsOwnWorkbook_GoesOnItsTab_AndRoundTabsOfNoSeasonAreWarned()
    {
        List<HistoricalSourceContent> sources =
        [
            Source("own", new HistoricalSourceConfig
                {
                    Season = new SeasonDefaults { Name = "Respawn Series", Game = "halo4" },
                    Tabs = [new() { Name = "Stats" }, new() { Name = "Other", CustomSeason = "Other Series" }],
                    Brackets =
                    [
                        new() { Rounds = [new() { Sheet = "Round 1", Round = 1 }], Tab = "Stats", Aliases = new() { ["B Team"] = "Bravo" } },
                        new() { Rounds = [new() { Sheet = "Round 1", Round = 1 }], Season = "nothing" },
                    ],
                },
                Workbook(("Stats", [Row("Player", "Team", "Games", "Kills"), Row("A", "Alpha", 1, 1), Row("B", "Bravo", 1, 1)]),
                    ("Other", [Row("Player", "Team", "Games", "Kills"), Row("C", "Charlie", 1, 1)]),
                    ("Round 1", [Row("Seed", "Team Name", "Player", "Wins"), Row(1, "Alpha", "A", 1), Row(2, "B Team", "B", 0)]))),
        ];

        var everything = HistoricalArchiveBuilder.Build(sources);
        var otherChanged = HistoricalArchiveBuilder.Build(sources, new HashSet<string> { "elsewhere" });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(everything.Input.Seasons.Seasons.Single(s => s.SourceSheet == "Stats").Bracket!.Series.Select(x => (x.Home, x.Away, x.Winner)),
                Is.EqualTo(new (string, string, SeasonMatchSide?)[] { ("Alpha", "Bravo", SeasonMatchSide.Home) }));
            Assert.That(everything.Input.Seasons.Seasons.Single(s => s.SourceSheet == "Other").Bracket, Is.Null);
            Assert.That(everything.Warnings, Does.Contain("own: bracket 'Round 1' not read (no season from nothing)"));
            Assert.That(otherChanged.Seasons, Is.Empty, "Nothing of an unchanged source");
        }
    }

    private static HistoricalSourceContent StandingsSeason(object?[][] stats, params (string Sheet, StandingsTab Tab, object?[][] Rows)[] standings)
        => Source("s", new HistoricalSourceConfig
            {
                Season = new SeasonDefaults { Name = "Winter League 2025", Game = "infinite" },
                Tabs = [new() { Name = "Stats" }],
                Standings = [.. standings.Select(s => s.Tab)],
            },
            Workbook([("Stats", stats), .. standings.Select(s => (s.Sheet, s.Rows))]));

    [Test]
    public void AStandingsCaptain_IsKept_OnlyWhenTheSeasonsStatsHaveThatPlayer()
    {
        // "Team (captain)" gives a nickname as often as a gamertag: a nickname would make a placeholder player. A gamertag
        // is the stats' spelling of it
        var source = StandingsSeason(
            [Row("Player", "Team", "Games", "Kills"), Row("Ace", "Alpha", 4, 1), Row("Bee", "Bravo", 4, 1)],
            ("Standings", new StandingsTab { Sheet = "Standings", CaptainInName = true }, [Row("Team", "Wins", "Losses"), Row("Alpha (ace)", 9, 1), Row("Bravo (Beezy)", 1, 9)]));

        var teams = HistoricalArchiveBuilder.Build([source]).Input.Seasons.Seasons.Single().Teams;

        Assert.That(teams.Select(t => (t.TeamName, t.Captain)), Is.EqualTo(CaptainOnlyIfAPlayer));
    }

    private static readonly (string, string?)[] Sl25Captains =
    [
        ("Junkyard Dogs", "NKOTB4evah"), ("Cosmic Oblivion", "KindredDaedric"), ("Murder Incorporated", "MasterSquirre"), ("Cosmic Oblivion", "KindredDaedric"),
    ];

    [Test]
    public void AStandingsCaptain_TheTabNamesByANickname_IsThePlayerItsConfigNames()
    {
        // SL25's Team Chart names Junkyard Dogs' captain "Nkot" (NKOTB4evah: the owner confirmed it, #496) and Cosmic
        // Oblivion's "DaedricKindred", its standings "(Daedric)" (KindredDaedric, the season's only Daedric): no player of the
        // stats by those names, so neither team had a captain
        List<HistoricalSourceContent> sources =
        [
            Source("2025-octane-sl25-bid-stats", new HistoricalSourceConfig
                {
                    Season = new SeasonDefaults { Name = "Spring League 2025 (Octane Bid)", Game = "infinite" },
                    Tabs = [new() { Name = "Regular Season Stats Sheet stat" }],
                },
                Workbook(("Regular Season Stats Sheet stat", [Row("Player", "Team", "Games", "Kills"), Row("NKOTB4evah", null, 4, 1), Row("KindredDaedric", null, 4, 1), Row("MasterSquirre", null, 4, 1)]))),
            Source("2025-octane-sl25-bid-schedule", HistoricalSourceCatalog.Sources.Single(s => s.HistoricalSourceID == "2025-octane-sl25-bid-schedule").Config,
                Workbook(
                    ("Team Chart", [Row(null, "Season Standings", "14th", "9th", "8th"), Row(null, "Team Name:", "Junkyard Dogs", "Cosmic Oblivion", "Murder Incorporated"),
                        Row(null, "Captain:", "Nkot", "DaedricKindred", "MasterSquirre")]),
                    ("Schedule ListStandings", [Row("Team Standings", "Wins", "Loss"), Row("Cosmic Oblivion (Daedric)", 9, 10)]))),
        ];

        var teams = HistoricalArchiveBuilder.Build(sources).Input.Seasons.Seasons.Single(s => !s.IsPlayoffs).Teams;

        Assert.That(teams.Select(t => (t.TeamName, t.Captain)), Is.EquivalentTo(Sl25Captains));
    }

    [Test]
    public void AStandingsTeamWhoseNumberDiffers_IsNoStatsTeamALetterAway()
    {
        var source = StandingsSeason(
            [Row("Player", "Team", "Games", "Kills"), Row("A", "Team 1", 4, 1)],
            ("Standings", new StandingsTab { Sheet = "Standings" }, [Row("Team", "Wins", "Losses"), Row("Team 1", 9, 1), Row("Team 10", 1, 9)]));

        var teams = HistoricalArchiveBuilder.Build([source]).Input.Seasons.Seasons.Single().Teams;

        Assert.That(teams.Select(t => t.TeamName), Is.EqualTo(TeamOneAndTen));
    }

    [Test]
    public void APlaceholderTeamName_TheConfigNames_IsThatTeam_InTheRostersAndTheStandings()
    {
        // H3 Action 2022: RDG NHL's team was never named, its rows say "Team Name" in TeamInfo and on the Teams tab ("TEAM NAME" on
        // the draft's Big Board: the config's name is any case and spacing of it)
        List<HistoricalSourceContent> sources =
        [
            Source("h3", new HistoricalSourceConfig
                {
                    Season = new SeasonDefaults { Name = "2022 H3 Action League", Game = "halo3" },
                    Tabs = [new() { Name = "Stats" }],
                    RosterSheets = ["TeamInfo"],
                    Standings = [new() { Sheet = "Teams", Layout = StandingsLayout.Columns }],
                    TeamNames = new() { ["Team Name"] = "RDG NHL" },
                },
                Workbook(("Stats", [Row("Player", "Team", "Games", "Kills"), Row("RDG NHL", 1, 4, 10), Row("DlGITAL PAIN", 1, 4, 9), Row("Myst the Cold", 1, 4, 2), Row("AJ DaJuiceMayne", 0, 4, 5)]),
                    ("TeamInfo", [Row("Team Name", "Player Name"), Row("THE BOYS SZN 3", "AJ DaJuiceMayne"), Row("Team Name", "RDG NHL"), Row("Team Name", "DlGITAL PAIN"), Row("TEAM  NAME", "Myst the Cold")]),
                    ("Teams", [Row("Team Name", "The Boys Szn 3", "Team Name"), Row("Record", "4-16", "12-8 (0-2)"), Row("Captain", "AJ DaJuiceMayne", "RDG NHL")]))),
        ];

        var season = HistoricalArchiveBuilder.Build(sources).Input.Seasons.Seasons.Single();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(season.Players.Select(p => (p.Gamertag, p.TeamName)), Is.EquivalentTo(PlaceholderTeamsPlayers));
            Assert.That(season.Teams.Select(t => (t.TeamName, t.Wins, t.Losses, t.Captain)), Is.EqualTo(PlaceholderTeamsStandings));
        }
    }

    [Test]
    public void AStandingsPlaceholderTeam_TheConfigDoesNotName_IsNoTeam_NotOneALetterAway()
    {
        var source = StandingsSeason(
            [Row("Player", "Team", "Games", "Kills"), Row("A", "Team Game", 4, 1)],
            ("Teams", new StandingsTab { Sheet = "Teams", Layout = StandingsLayout.Columns }, [Row("Team Name", "Team Game", "Team Name"), Row("Record", "9-1", "1-9")]));

        var teams = HistoricalArchiveBuilder.Build([source]).Input.Seasons.Seasons.Single().Teams;

        Assert.That(teams.Select(t => (t.TeamName, t.Wins, t.Losses)), Is.EqualTo(TeamGameOnly), "\"Team Name\" is a placeholder: never Team Game's second record");
    }

    [Test]
    public void AStandingsSheetWithNoTable_IsNotRead_WithAWarning()
    {
        var source = StandingsSeason(
            [Row("Player", "Team", "Games", "Kills"), Row("A", "Alpha", 4, 1)],
            ("Teams", new StandingsTab { Sheet = "Teams", Layout = StandingsLayout.Columns }, [Row("Notes only")]));

        var build = HistoricalArchiveBuilder.Build([source]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(build.Input.Seasons.Seasons.Single().Teams, Is.Empty);
            Assert.That(build.Warnings, Does.Contain("s: standings 'Teams' not read (no such sheet, or no table)"));
        }
    }

    [Test]
    public void TwoStandingsTabsOfASeason_SpellingATeamTwoWays_GiveItOneName()
    {
        // The stats name no team: the second tab takes the first tab's name
        var source = StandingsSeason(
            [Row("Player", "Team", "Games", "Kills"), Row("A", null, 4, 1)],
            ("Draft Sheet", new StandingsTab { Sheet = "Draft Sheet", Layout = StandingsLayout.Columns, Anchor = "Team Name:" }, [Row("Season Standings", 1), Row("Team Name:", "Team Alfa")]),
            ("Standings", new StandingsTab { Sheet = "Standings" }, [Row("Team", "Wins", "Losses"), Row("Team Alpha", 9, 1)]));

        var teams = HistoricalArchiveBuilder.Build([source]).Input.Seasons.Seasons.Single().Teams;

        Assert.That(teams.Select(t => t.TeamName), Is.EqualTo(TeamAlfaTwice));
    }

    [Test]
    public void AWorkbookOfStandingsWithNoStats_IsASeasonOfItsTeams_TheirCaptainsAndRostersAsTheSheetNamesThem()
    {
        // SL20 Console Reach: a Rosters tab and a Standings tab, no stats. A workbook whose standings are another season's
        // makes no season of its own
        List<HistoricalSourceContent> sources =
        [
            Source("reach", new HistoricalSourceConfig
                {
                    Season = new SeasonDefaults { Name = "Spring League 2020 (Reach Console)", Titles = "Spring League 2020 (Console)", Game = "reach", Division = "Console", Format = "LeagueSeason" },
                    Standings = [new() { Sheet = "Rosters" }, new() { Sheet = "Standings", Ranked = true }],
                },
                Workbook(("Rosters", [Row("Team", "Captain", "Player 1", "Player 2"), Row("No Way Out", "Ire Paroxysm (Hide)", "oDhmon", "SIMQ"), Row("2 Hype Crew", "WreckinNerds", "Trespa5s")]),
                    ("Standings", [Row("Team", "Wins", "Losses"), Row("No Way Out", 5, 0), Row("2 Hypre Crew", 2, 3)]))),
            Source("chart", new HistoricalSourceConfig
                {
                    Season = new SeasonDefaults { Name = "Somebody else's", Game = "reach" },
                    Standings = [new() { Sheet = "Standings", Season = "nowhere" }],
                },
                Workbook(("Standings", [Row("Team", "Wins", "Losses"), Row("No Way Out", 5, 0)]))),
        ];

        var season = HistoricalArchiveBuilder.Build(sources).Input.Seasons.Seasons.Single();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((season.SeasonName, season.SourceSheet, season.League, season.Division, season.Titles, season.Players.Count),
                Is.EqualTo(("Spring League 2020 (Reach Console)", "Rosters", "AGLA", "Console", "Spring League 2020 (Console)", 0)));
            Assert.That(season.Teams.Select(t => (t.TeamName, t.Captain, string.Join(",", t.Roster), t.Rank, t.Wins)), Is.EqualTo(ReachConsoleTeams),
                "The roster's captain without the nickname after it; the standings' teams by the rosters' names");
        }
    }

    [Test]
    public void ARosterTabOfASeasonWithStats_KeepsOnlyItsPlayers_AndACaptainWithANicknameIsTheirPlayer()
    {
        // A nickname or a typo in a Player N column would be a placeholder player: the stats' players are the season's
        var source = StandingsSeason(
            [Row("Player", "Team", "Games", "Kills"), Row("Ire Paroxysm", "No Way Out", 4, 1), Row("oDhmon", "No Way Out", 4, 1)],
            ("Rosters", new StandingsTab { Sheet = "Rosters" }, [Row("Team", "Captain", "Player 1", "Player 2"), Row("No Way Out", "Ire Paroxysm (Hide)", "ODHMON", "Hidey")]));

        var team = HistoricalArchiveBuilder.Build([source]).Input.Seasons.Seasons.Single().Teams.Single();

        Assert.That((team.Captain, string.Join(",", team.Roster)), Is.EqualTo(("Ire Paroxysm", "oDhmon")));
    }

    [Test]
    public void ATeamWithAndWithoutANote_InTwoTabs_IsOneTeam_AndItsCaptainsPlaceholderTakesThatName()
    {
        // SL24: the standings "Puffy Grifbussy (WINNER)" with its captain X, the draft sheet "Puffy Grifbussy", the stats "X's Team"
        var source = StandingsSeason(
            [Row("Player", "Team", "Games", "Kills"), Row("X", "X's Team", 4, 1)],
            ("Standings", new StandingsTab { Sheet = "Standings" }, [Row("Team", "Captain", "Wins", "Losses"), Row("Puffy Grifbussy (WINNER)", "X", 9, 1)]),
            ("Draft Sheet", new StandingsTab { Sheet = "Draft Sheet", Layout = StandingsLayout.Columns, Anchor = "Team Name:" }, [Row("Season Standings", 3), Row("Team Name:", "Puffy Grifbussy")]));

        var season = HistoricalArchiveBuilder.Build([source]).Input.Seasons.Seasons.Single();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(season.Teams.Select(t => t.TeamName).Distinct().Count(), Is.EqualTo(1), "One team, whichever tab comes first");
            Assert.That(season.Players.Single().TeamName, Is.EqualTo(season.Teams[0].TeamName), "The placeholder is that team");
        }
    }

    [Test]
    public void StandingsOfOneOfAWorkbooksSeasons_GoOnThatSeason_ByItsTab()
    {
        List<HistoricalSourceContent> sources =
        [
            Source("sml21", new HistoricalSourceConfig
                {
                    Season = new SeasonDefaults { Name = "Summer League 2021", Game = "halo3" },
                    Tabs = [new() { Name = "Pro Stats", CustomSeason = "Summer League 2021 (Pro)" }, new() { Name = "Ammy Stats", CustomSeason = "Summer League 2021 (Amateur)" }],
                    Standings = [new() { Sheet = "Ammy Standings", Tab = "Ammy Stats", Ranked = true }],
                },
                Workbook(("Pro Stats", [Row("Player", "Team", "Games", "Kills"), Row("A", "Alpha", 4, 1)]),
                    ("Ammy Stats", [Row("Player", "Team", "Games", "Kills"), Row("B", "Bravo", 4, 1)]),
                    ("Ammy Standings", [Row("Team", "Wins", "Losses"), Row("Bravo", 7, 1), Row("Alpha", 1, 7)]))),
        ];

        var build = HistoricalArchiveBuilder.Build(sources, new HashSet<string> { "sml21" });

        var seasons = build.Input.Seasons.Seasons.ToDictionary(s => s.SourceSheet!, s => s.Teams.Select(t => t.TeamName).ToList());
        using (Assert.EnterMultipleScope())
        {
            Assert.That(seasons["Ammy Stats"], Is.EqualTo(BravoThenAlpha), "Its own season's, Alpha the Amateur standings' own name (the Pro's Alpha is another season's)");
            Assert.That(seasons["Pro Stats"], Is.Empty);
        }
    }

    [Test]
    public void TheStatsCaptainsPlaceholderTeam_TakesTheStandingsNameOfThatCaptainsTeam()
    {
        // WL23: the stats name a team by its captain, the standings by its name and captain, or by its captain alone
        List<HistoricalSourceContent> sources =
        [
            Source("stats", new HistoricalSourceConfig
                {
                    Season = new SeasonDefaults { Name = "Winter League 2023", Game = "infinite" },
                    Tabs = [new() { Name = "Stats" }, new() { Name = "Playoff Stats", IsPlayoffs = true }],
                    Standings = [new() { Sheet = "Standings", Anchor = "Team Standings", Ranked = true, CaptainInName = true }],
                },
                Workbook(("Stats", [Row("Player", "Team", "Games", "Kills"), Row("A", "OREOTHECAT's Team", 4, 10), Row("B", "oreothecat's team", 4, 1), Row("C", "Mystery Heroes", 4, 1), Row("D", "Trespa5s's Team", 4, 1), Row("E", null, 4, 1)]),
                    ("Playoff Stats", [Row("Player", "Team", "Games", "Kills"), Row("A", "OREOTHECAT's Team", 1, 1)]),
                    ("Standings", [Row("Team Standings", "Wins", "Loss"), Row("Mystery Heroes (Holy Morals)", 16, 4), Row("THE WINNERS TEAM (OREOTHECAT)", 0, 12), Row("Trespa5s", 2, 16)]))),
        ];

        var seasons = HistoricalArchiveBuilder.Build(sources).Input.Seasons.Seasons;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(seasons.SelectMany(s => s.Players).Select(p => (p.Gamertag, p.TeamName)), Is.EqualTo(PlaceholderTeamsRenamed));
            Assert.That(seasons.Single(s => !s.IsPlayoffs).Teams.Select(t => t.TeamName), Is.EqualTo(MysteryHeroesThenTheWinners));
        }
    }

    [Test]
    public void APivotTablesSumOfColumn_IsItsStat()
    {
        var config = new HistoricalSourceConfig { Season = new SeasonDefaults { Name = "S" }, Tabs = [new() { Name = "Halo Infinite Stats" }] };
        var xlsx = Workbook(("Halo Infinite Stats", [Row("Name", "SUM of Games Played", "SUM of kd ratio2", "Kills"), Row("A", 23, 1.5, 1597)]));

        var player = SeasonStatsParser.Parse("s", config, Read(xlsx), []).Single().Players.Single();

        Assert.That((player.Gamertag, player.GamesPlayed), Is.EqualTo(("A", 23m)));
    }

    [Test]
    public void AStatsTabsTeamColumnOfGameSides_IsNoTeam_TheRosterTabsGiveIt_AndItsTimeStampsDateTheEntry()
    {
        var xlsx = Workbook(
            ("Halo 4 Stats", [
                Row("Player", "Team", "GamesPlayed", "Wins", "Loses", "Kills", "TimeStamp"),
                Row("Galvann", 1, 4, 3, 1, 50, "Tue Oct 18 08:01:46 2022"),
                Row("Invayda Zim", 0, 4, 1, 3, 40, "Mon Oct  17 21:15:00 2022"),
                Row("Sub Player", 1, 1, 0, 1, 5, "not a date")]),
            ("TeamInfo", [Row("Team Name", "Player Name"), Row("Silly Kids", "Galvann"), Row("Never Last", "Invayda Zim")]));
        var config = new HistoricalSourceConfig { Season = new SeasonDefaults { Name = "GWL Tournament Series #1", League = "GWL", Game = "halo4" }, Tabs = [new() { Name = "Halo 4 Stats" }], RosterSheets = ["TeamInfo", "Missing"] };
        var warnings = new List<string>();

        var season = SeasonStatsParser.Parse("gwl", config, Read(xlsx), warnings).Single();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(season.Players.Select(p => (p.Gamertag, p.TeamName)), Is.EqualTo(new[] { ("Galvann", "Silly Kids"), ("Invayda Zim", "Never Last"), ("Sub Player", (string?)null) }));
            Assert.That((season.FirstPlayedAt, season.LastPlayedAt), Is.EqualTo(((DateTime?)new DateTime(2022, 10, 17, 21, 15, 0, DateTimeKind.Utc), (DateTime?)new DateTime(2022, 10, 18, 8, 1, 46, DateTimeKind.Utc))));
            Assert.That(warnings, Is.EqualTo(expected11));
        }
    }

    private static readonly (string, string?)[] OnlyTheNamedTeamsPlayers = [("ixGingy", "Natural Wonders"), ("yLuxe", "Nets Dimension"), ("Numbered", "3")];

    [Test]
    public void ARowWhoseTeamIsANumber_InATabThatNamesItsTeams_IsNoPlayersLine()
    {
        // FL21's stats end with the hosts who played no game, their Team cell a game side ("0 | ixjaga"); SML20's playoff
        // bracket sits below its stats, under the same columns ("4 | Bank Your Items!": a seed and a team, its "3" a medals
        // cell). Neither is a team, and neither row a player's line. A row that played games is a line whatever its Team says
        var xlsx = Workbook(("Stats", [
            Row("Team", "Player", "GamesPlayed", "Wins", "Kills", "Medals"),
            Row("Natural Wonders", "ixGingy", 10, 8, 746, 900),
            Row("Nets Dimension", "yLuxe", 8, 3, 567, 600),
            Row(0, "ixjaga", 0, 0, 0, 0),
            Row(1, "RandyJacksonBK", 0, 0, 0, 0),
            Row(4, "Bank Your Items!", null, null, null, 3),
            Row(3, "Numbered", 2, 1, 50, 60)]));
        var config = new HistoricalSourceConfig { Season = new SeasonDefaults { Name = "Fall League 2021 (Pro)", Game = "halo3" }, Tabs = [new() { Name = "Stats" }] };

        var season = SeasonStatsParser.Parse("sml21", config, Read(xlsx), []).Single();

        Assert.That(season.Players.Select(p => (p.Gamertag, p.TeamName)), Is.EqualTo(OnlyTheNamedTeamsPlayers));
    }

    [Test]
    public void AnUnheadedTeamColumn_IsReadWhereTheConfigSays_BesideAHeadedPlayerColumn()
    {
        var config = new HistoricalSourceConfig { Season = new SeasonDefaults { Name = "Winter League 2021 (Rookie)" }, Tabs = [new() { Name = "Individual Stats", TeamColumn = 0 }] };
        var xlsx = Workbook(("Individual Stats", [Row(null, "Player", "Games", "Kills"), Row("Godras Angels", "Noble", 4, 124), Row("8th Place", "Fox Fahrenheit", 5, 125)]));

        var season = SeasonStatsParser.Parse("rookie", config, Read(xlsx), []).Single();

        Assert.That(season.Players.Select(p => (p.Gamertag, p.TeamName)), Is.EqualTo(new[] { ("Noble", (string?)"Godras Angels"), ("Fox Fahrenheit", "8th Place") }));
    }

    [Test]
    public void AnotherTabsTimestamps_DateASeason_AndAYearStandsInWhenNothingDatesIt()
    {
        var config = new HistoricalSourceConfig
        {
            Tabs =
            [
                new() { Name = "S5 Stats", CustomSeason = "Late League Season 5 (Halo 3)", DatesSheet = "H3S5_MatchH" },
                new() { Name = "S6 Stats", CustomSeason = "Late League Season 6 (Halo 3)", Year = 2021 },
                new() { Name = "S4 Stats", CustomSeason = "Late League Season 4 (Halo 3)", DatesSheet = "Missing" },
            ],
        };
        var stats = new object?[][] { Row("Player", "Games", "Kills"), Row("Galvann", 3, 40) };
        var xlsx = Workbook(("S5 Stats", stats), ("S6 Stats", stats), ("S4 Stats", stats),
            ("H3S5_MatchH", [Row("Timestamp", "Player"), Row("Tue Dec 8 17:32:19 2020", "Galvann"), Row("Sat Jan 30 03:10:00 2021", "Galvann"), Row("not a date", "x")]));
        var warnings = new List<string>();

        var seasons = SeasonStatsParser.Parse("late-league", config, Read(xlsx), warnings);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((seasons[0].FirstPlayedAt, seasons[0].LastPlayedAt), Is.EqualTo(((DateTime?)new DateTime(2020, 12, 8, 17, 32, 19, DateTimeKind.Utc), (DateTime?)new DateTime(2021, 1, 30, 3, 10, 0, DateTimeKind.Utc))));
            Assert.That((seasons[1].FirstPlayedAt, seasons[1].SourceYear), Is.EqualTo(((DateTime?)null, (int?)2021)));
            Assert.That(warnings, Does.Contain("late-league: no sheet 'Missing'"));
            Assert.That(config.SheetNames(), Does.Contain("H3S5_MatchH"));
        }
    }

    [Test]
    public void ARealTeamColumn_IsKept_AndTheRosterOnlyFillsAGap()
    {
        var xlsx = Workbook(
            ("Stats", [Row("Player", "Team", "Kills"), Row("Galvann", "Silly Kids", 5), Row("Invayda Zim", null, 4)]),
            ("TeamInfo", [Row("Team Name", "Player Name"), Row("Roster Team", "Galvann"), Row("Never Last", "Invayda Zim")]));
        var config = new HistoricalSourceConfig { Season = new SeasonDefaults { Name = "S" }, Tabs = [new() { Name = "Stats" }], RosterSheets = ["TeamInfo"] };

        var season = SeasonStatsParser.Parse("s", config, Read(xlsx), []).Single();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(season.Players.Select(p => p.TeamName), Is.EqualTo(expected12));
            Assert.That((season.FirstPlayedAt, season.LastPlayedAt), Is.EqualTo(((DateTime?)null, (DateTime?)null)), "No TimeStamp column");
        }
    }

    [Test]
    public void RepeatingHeaders_AndExcludedTeamNames_AreFiltered_AndRosterDoesNotReviveExcludedNames()
    {
        var xlsx = Workbook(
            ("Stats", [
                Row("Player", "Team", "Kills"),
                Row("Galvann", "Silly Kids", 5),
                Row("Player", "Team", "Kills"),
                Row("Gamertag", "Team Name", "Kills"),
                Row("Players", "Teams", "Kills"),
                Row("Name", "Sub", "Kills"),
                Row("SubPlayer", "Subs", 4),
                Row("SubPlayer2", "Substitute", 3),
            ]),
            ("TeamInfo", [
                Row("Team Name", "Player Name"),
                Row("Subs", "SubPlayer"),
                Row("RealTeam", "SubPlayer2"),
            ]));
        var config = new HistoricalSourceConfig { Season = new SeasonDefaults { Name = "S" }, Tabs = [new() { Name = "Stats" }], RosterSheets = ["TeamInfo"] };

        var season = SeasonStatsParser.Parse("s", config, Read(xlsx), []).Single();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(season.Players.Select(p => p.Gamertag), Is.EqualTo(expected13));
            Assert.That(season.Players.Select(p => p.TeamName), Is.EqualTo(new[] { "Silly Kids", null, "RealTeam" }));
        }
    }

    [TestCase("Tue Oct 18 08:01:46 2022", "2022-10-18T08:01:46")]
    [TestCase("Mon Sep  5 02:36:41 2022", "2022-09-05T02:36:41")]
    [TestCase("1/28/2019", "2019-01-28T00:00:00")]
    [TestCase("1999-01-01", null)]
    [TestCase("", null)]
    [TestCase("TRUE", null)]
    public void ATimeStampCell_IsReadAsUtc(string cell, string? expected)
        => Assert.That(SeasonStatsParser.PlayedAt(cell), Is.EqualTo(expected is null ? (DateTime?)null : DateTime.SpecifyKind(DateTime.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), DateTimeKind.Utc)));

    [Test]
    public void AWorkbook_ReadForSomeTabs_HasOnlyThose()
    {
        var xlsx = Workbook(("Stats", [Row("Player"), Row("Rayzyr")]), ("Notes", [Row("x")]), (" Champions ", [Row("Season")]));

        var workbook = SheetWorkbook.Read(xlsx, sheets: name => name.Trim() is "Stats" or "Champions")!;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(workbook.Sheets.Select(s => s.Name), Is.EqualTo(expected14), "The other tabs are never read");
            Assert.That(workbook.Sheet("Stats")!.Rows, Has.Count.EqualTo(2));
        }
    }

    [Test]
    public void ASourcesConfig_NamesEveryTabItsImportReads()
    {
        var config = new HistoricalSourceConfig
        {
            Tabs = [new() { Name = " Stats " }],
            Tables = [new() { Sheet = "hr_pstats", Game = "reach", Players = new() { Sheet = "h_players", Key = "playerid", Column = "gamertag" }, Teams = new() { Sheet = "gb_teamindex", Key = "teamid", Column = "teamname" } }],
            Waypoint = [new() { Sheet = "Match History", Season = "s" }],
            Games = [new() { Sheet = "Game Results", Season = "s/Stats", Game = "halo3" }],
            RosterSheets = ["TeamInfo"],
            Rosters = [new() { Sheet = "Draft Sheet", Season = "s" }],
            ChampionsSheet = "AGLA Champions",
            PlayersSheet = "Player Masterlist",
        };

        var names = config.SheetNames();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(names, Is.EquivalentTo(expected15));
            Assert.That(names, Does.Contain("STATS").IgnoreCase, "Any case, as SheetWorkbook.Sheet finds a tab");
        }
    }

    [Test]
    public void TheBuilder_TakingOneSourceAtATime_BuildsWhatBuildingThemAllAtOnceDoes()
    {
        var builder = new HistoricalArchiveBuilder();
        foreach (var source in Sources())
            builder.Add(source);
        var oneAtATime = builder.Finish();
        var allAtOnce = HistoricalArchiveBuilder.Build(Sources());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(System.Text.Json.JsonSerializer.Serialize(oneAtATime.Input), Is.EqualTo(System.Text.Json.JsonSerializer.Serialize(allAtOnce.Input)));
            Assert.That(oneAtATime.Warnings, Is.EqualTo(allAtOnce.Warnings));
        }
    }

    private static HistoricalSourceContent Source(string id, HistoricalSourceConfig? config, byte[] content, int snapshotId = 1)
        => new(HistoricalTestData.Source(id, $"https://example.org/{id}", config?.ToJson()), snapshotId, content);

    private static List<HistoricalSourceContent> Sources()
    {
        var match = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var playoff = Guid.Parse("66666666-2222-3333-4444-555555555555");
        return
        [
            Source("stats", new HistoricalSourceConfig
            {
                Season = new SeasonDefaults { Name = "Winter League 2023", Game = "infinite" },
                Tabs = [new() { Name = "Stats" }, new() { Name = "Playoff Stats", IsPlayoffs = true }],
                Games = [new() { Sheet = "Match_History", Season = "stats/Stats", Game = "halo3" }],
            }, Workbook(
                ("Playoff Stats", StatsTab(("A", "Tuna", 3))),
                ("Stats", StatsTab(("A", "Tuna", 10), ("B", "Bandits", 5))),
                ("Match_History", [CarnageHeader, Carnage("A", 1, true, 1, "Mon Jul 11 18:02:15 2022"), Carnage("B", 0, false, 1, "Mon Jul 11 18:02:15 2022")]))),
            Source("schedule", new HistoricalSourceConfig { Waypoint = [new() { Sheet = "Game History", Season = "stats" }, new() { Sheet = "Missing", Season = "stats" }, new() { Sheet = "Game History", Season = "nothing" }] },
                Workbook(("Game History", [
                    Row("Week 1", $"https://www.halowaypoint.com/halo-infinite/players/x/matches/{match}", $"https://www.halowaypoint.com/halo-infinite/players/x/matches/{playoff}"),
                    Row("Finals", $"https://www.halowaypoint.com/halo-infinite/players/x/matches/{playoff}"),
                    Row(null, "https://www.halowaypoint.com/halo-infinite/players/x")]))),
            Source("champions", new HistoricalSourceConfig { ChampionsSheet = "AGLA Champions" },
                Workbook(("AGLA Champions", [Row("x"), Row("y"), Row("Winter League 2023", "Infinite", "-", "Tuna", "A")]))),
            Source("late-league", new HistoricalSourceConfig { PlayersSheet = "Player Masterlist" },
                Workbook(("Player Masterlist", [Row("Gamertag", "Discord ID"), Row("A", "123")]))),
            Source("backup", null, Encoding.UTF8.GetBytes("<html></html>")),
            Source("broken", new HistoricalSourceConfig { ChampionsSheet = "Nope", PlayersSheet = "Nope" }, Workbook(("Other", [Row("x")]))),
            Source("page", new HistoricalSourceConfig(), Encoding.UTF8.GetBytes("<html></html>")),
            Source("corrupt", new HistoricalSourceConfig(), [0x50, 0x4b, 0x03, 0x04, 0x00, 0x01]),
        ];
    }

    [Test]
    public void TheArchive_IsBuiltFromEverySource()
    {
        var build = HistoricalArchiveBuilder.Build(Sources());

        var input = build.Input;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(build.Seasons, Is.Null, "A full build is every season");
            Assert.That(input.Seasons.Seasons.Select(s => HistoricalKeys.SeasonSourceId(s.SourceWorkbook!, s.SourceSheet!)), Is.EqualTo(expected16));
            Assert.That(input.WaypointMatches!.Keys, Is.EqualTo(expected17), "Under the season's regular-season key");
            Assert.That(input.WaypointMatches["stats/Stats"].Regular, Is.EqualTo(expected18));
            Assert.That(input.WaypointMatches["stats/Stats"].Playoffs, Is.EqualTo(expected19), "Listed as both, it is a playoff game");
            Assert.That(input.Championships!.Champions.Single().Team, Is.EqualTo("Tuna"));
            Assert.That(input.Championships.SourceUrl, Is.EqualTo("https://example.org/champions"));
            Assert.That(input.RecordedGames!.Single().SeasonSourceId, Is.EqualTo("stats/Stats"));
            Assert.That(input.Players!.Single().DiscordId, Is.EqualTo("123"));
            Assert.That(input.Catalog!.Sources.Select(s => s.Id), Does.Contain("stats").And.Contain("backup"));
            Assert.That(build.Warnings, Does.Contain("schedule: Waypoint games of 'Missing' not read (no such sheet)"));
            Assert.That(build.Warnings, Does.Contain("schedule: Waypoint games of 'Game History' not read (no season from nothing)"));
            Assert.That(build.Warnings, Does.Contain("schedule: a link without a match ID, Game History: https://www.halowaypoint.com/halo-infinite/players/x"));
            Assert.That(build.Warnings, Does.Contain("broken: no sheet 'Nope'"));
            Assert.That(build.Warnings, Does.Contain("page: its snapshot is not a workbook"));
            Assert.That(build.Warnings.Any(w => w.StartsWith("corrupt: could not be read")), Is.True);
        }
    }

    [Test]
    public void OnlyTheSeasonsOfChangedSources_AreAskedFor()
    {
        var schedule = HistoricalArchiveBuilder.Build(Sources(), new HashSet<string> { "schedule" });
        var stats = HistoricalArchiveBuilder.Build(Sources(), new HashSet<string> { "stats" });
        var champions = HistoricalArchiveBuilder.Build(Sources(), new HashSet<string> { "champions" });
        var players = HistoricalArchiveBuilder.Build(Sources(), new HashSet<string> { "late-league" });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(schedule.Seasons, Is.EquivalentTo(expected20), "Its Waypoint games' season");
            Assert.That(schedule.Input.Players, Is.Null, "The players list didn't change");
            Assert.That(schedule.Input.Seasons.Seasons, Has.Count.EqualTo(2), "Every source is parsed: a season is imported whole");
            Assert.That(stats.Seasons, Is.EquivalentTo(expected21));
            Assert.That(champions.Seasons, Is.Null, "Titles are of every season");
            Assert.That(players.Seasons, Is.Empty);
            Assert.That(players.Input.Players, Has.Count.EqualTo(1));
        }
    }

    [Test]
    public void HistoricalArchiveBuilder_PutsTheScheduleUnderTheSeasonsWaypointMatches()
    {
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());
        var sources = new List<HistoricalSourceContent>
        {
            Source("stats", new HistoricalSourceConfig
            {
                Season = new SeasonDefaults { Name = "Winter League 2025", Game = "infinite" },
                Tabs = [new() { Name = "Stats" }],
            }, Workbook(("Stats", StatsTab(("A", null, 10))))),
            Source("schedule", new HistoricalSourceConfig
            {
                Waypoint = [new() { Sheet = "Game History", Season = "stats" }, new() { Sheet = "Old History", Season = "stats" }]
            }, Workbook(
                ("Game History", [
                    Row("Week", "Home", "Away", "Link"),
                    Row("Week 1", "Team Alpha", "Team Bravo", Link(first)),
                ]),
                ("Old History", [
                    Row("Week", "Home", "Away", "Link"),
                    Row("Week 1", "Team Bravo", "Team Alpha", Link(first)),
                    Row("Week 2", "Team Alpha", "Team Charlie", Link(second)),
                ]))),
        };

        var build = HistoricalArchiveBuilder.Build(sources);
        var matches = build.Input.WaypointMatches!.Single().Value;

        Assert.That(matches.Schedule.OrderBy(g => g.MatchId == first.ToString() ? 0 : 1).Select(g => (g.MatchId, g.Home, g.Away)), Is.EqualTo(new[]
        {
            (first.ToString(), "Team Alpha", "Team Bravo"),
            (second.ToString(), "Team Alpha", "Team Charlie"),
        }), "A game in two tabs keeps the first tab's row");
    }

    [Test]
    public void TheCatalog_HasEverySourceOnce_AndItsConfigsPointAtRealSeasons()
    {
        var sources = HistoricalSourceCatalog.Sources;
        var stats = sources.Where(s => s.Config?.Tabs.Count > 0)
            .SelectMany(s => s.Config!.Tabs.Select(t => HistoricalKeys.SeasonSourceId(s.HistoricalSourceID, t.Name))).ToHashSet();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(sources.Select(s => s.HistoricalSourceID), Is.Unique);
            Assert.That(sources.Where(s => s.Kind == HistoricalSourceKind.GoogleSheet).Select(s => s.SheetKey), Has.None.Null);
            Assert.That(sources.Where(s => s.IsDead && !s.Enabled).Select(s => s.HistoricalSourceID), Is.Empty,
                "A dead entry leaves Enabled alone, so reviving it is the one IsDead edit");
            Assert.That(sources.SelectMany(s => s.Config?.Games ?? Enumerable.Empty<GamesTab>()).Select(g => g.Season), Is.SubsetOf(stats), "Games go to a season a stats tab makes");
            Assert.That(sources.SelectMany(s => s.Config?.Waypoint ?? Enumerable.Empty<WaypointTab>()).Select(w => w.Season).Distinct(),
                Is.SubsetOf(sources.Where(s => s.Config?.Tabs.Count > 0).Select(s => s.HistoricalSourceID)));
            Assert.That(sources.Count(s => s.Config?.ChampionsSheet is not null), Is.EqualTo(1));
            Assert.That(sources.Single(s => s.Kind == HistoricalSourceKind.YouTubeChannel).Enabled, Is.True, "Kept for the VODs to come");
            Assert.That(stats, Has.Count.EqualTo(70),
                "The seasons the Node compiler made, the DJBluePDX Summer Series, the GrifballHub archive's since, and the 2026 SML26/WL26 seasons; not SML21's copies of WL21 Legacy's Playoff Stats");
        }
    }

    [Test]
    public void AConfig_RoundTripsAsJson()
    {
        var config = HistoricalSourceCatalog.Sources.Single(s => s.HistoricalSourceID == "late-league-aspence-main").Config!;

        var back = HistoricalSourceConfig.FromJson(config.ToJson())!;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(back.Tabs.Select(t => (t.Name, t.Game, t.CustomSeason)), Is.EqualTo(config.Tabs.Select(t => (t.Name, t.Game, t.CustomSeason))));
            Assert.That(back.Games.Select(g => (g.Sheet, g.Scrims, g.Layout)), Is.EqualTo(config.Games.Select(g => (g.Sheet, g.Scrims, g.Layout))));
            Assert.That(back.PlayersSheet, Is.EqualTo("Player Masterlist"));
            Assert.That(HistoricalSourceConfig.FromJson(null), Is.Null);
            Assert.That(config.ToJson(), Does.Contain("\"Carnage\""), "Enums as names");
        }
    }

    [Test]
    public void ChampionsParser_SetsSourceOnItems_AndParseTableWarnsWhenRequiredColumnsMissing()
    {
        var listSheet = new SheetTable
        {
            Name = "AGLA Champions",
            Rows =
            [
                ["Season", "Game", "Tier", "Team", "Captain"],
                [],
                ["Summer League 2016", "Halo 5", "Open", "Impulse", "KID TONGA 1"],
            ],
        };
        var tableSheet = new SheetTable
        {
            Name = "Champions",
            Rows =
            [
                ["league", "tier", "p1"],
                ["GGL", "Open", "PlayerOne"],
            ],
        };

        var warnings = new List<string>();
        var parsedList = ChampionsParser.Parse("history-agla-champions", "https://example.test/champs", listSheet);
        var parsedTable = ChampionsParser.ParseTable("history-grifballhub-db", "https://example.test/hub", tableSheet, warnings);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(parsedList.Champions.Single().SourceId, Is.EqualTo("history-agla-champions"));
            Assert.That(parsedList.Champions.Single().SourceUrl, Is.EqualTo("https://example.test/champs"));
            Assert.That(parsedTable.Champions, Is.Empty);
            Assert.That(warnings, Has.Some.Contains("missing required season or team columns"));
        }
    }

    [Test]
    public void ChampionsParser_ATablesChampion_IsNamedAsItsSourcesConfigNamesTheTeam()
    {
        var tableSheet = new SheetTable
        {
            Name = "Champions",
            Rows =
            [
                ["league", "season_name", "tier", "champion_team"],
                ["GGL", "Season 3", "Open", "Yung Hummu"],
            ],
        };
        var config = new HistoricalSourceConfig { TeamNames = new() { ["Yung Hummu"] = "Yung Humma" } };

        var parsed = ChampionsParser.ParseTable("history-grifballhub-db", "https://example.test/hub", tableSheet, config: config);

        Assert.That(parsed.Champions.Single().Team, Is.EqualTo("Yung Humma"), "as the champions record's are (#534)");
    }

    private static readonly string[] ChampionsTableWarnings =
    [
        "hub/Empty: champions table has no data rows",
        "hub/No Team: champions table is missing required season or team columns",
    ];

    [Test]
    public void ChampionsParser_ParseTable_SkipsRowsWithoutSeasonOrTeam_DefaultsTheTier_AndWarnsOnATableItCannotRead()
    {
        var tableSheet = new SheetTable
        {
            Name = "Champions",
            Rows =
            [
                ["season_name", "tier", "champion_team", "p1", "league", "game"],
                ["Season 3", "-", "Alpha", "PlayerOne", "", ""],
                ["Season 4", "", "Bravo", "", "GGL", "Halo 4"],
                ["", "Open", "Charlie", "PlayerTwo", "", ""],
                ["Season 5", "Open", "", "PlayerThree", "", ""],
                ["Season 6", "Pro", "Golf", "", "", ""],
            ],
        };
        var empty = new SheetTable { Name = "Empty", Rows = [["season_name", "champion_team"]] };
        var noTeam = new SheetTable { Name = "No Team", Rows = [["season_name", "tier"], ["Season 3", "Open"]] };
        var warnings = new List<string>();

        var parsed = ChampionsParser.ParseTable("hub", null, tableSheet, warnings);
        var unread = new[]
        {
            ChampionsParser.ParseTable("hub", null, empty, warnings),
            ChampionsParser.ParseTable("hub", null, noTeam, warnings),
            ChampionsParser.ParseTable("hub", null, empty),
            ChampionsParser.ParseTable("hub", null, noTeam),
        };

        using (Assert.EnterMultipleScope())
        {
            Assert.That(parsed.Champions.Select(c => (c.Season, c.Tier, c.Team, c.League, c.Game, c.Captain)), Is.EqualTo(new[]
            {
                ("Season 3", "Open", "Alpha", (string?)null, (string?)null, (string?)"PlayerOne"),
                ("Season 4", "Open", "Bravo", "GGL", "Halo 4", null),
                ("Season 6", "Pro", "Golf", null, null, null),
            }));
            Assert.That(unread.Select(u => u.Champions.Count), Has.All.EqualTo(0));
            Assert.That(warnings, Is.EqualTo(ChampionsTableWarnings), "a table read without a warnings list warns of nothing");
        }
    }
}
