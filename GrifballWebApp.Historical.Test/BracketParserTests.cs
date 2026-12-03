using GrifballWebApp.Domain.League;
using GrifballWebApp.Historical.Import;
using GrifballWebApp.Historical.Parsing;
using GrifballWebApp.Historical.Sources;
using GrifballWebApp.Infrastructure.Excel;
using SeriesRow = (GrifballWebApp.Domain.League.Bracket Bracket, int Round, int Number, string Home, string Away, int? HomeSeed, int? AwaySeed, int? HomeWins, int? AwayWins, GrifballWebApp.Domain.League.SeasonMatchSide? Winner);

namespace GrifballWebApp.Historical.Test;

/// <summary>BracketParser on the archive's bracket layouts (the sheets' own, made-up teams): a drawn bracket cell by cell,
/// and a tab per round of game rows.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public class BracketParserTests
{
    private static readonly string[] NoPlayoffsSheet = ["wb: no bracket sheet 'Playoffs'"];
    private static readonly string[] NoSheetNamed = ["wb: no bracket sheet ''"];
    private static readonly string[] OddTeamAndMissingTab =
    [
        "wb: bracket round 'Round 1' has a team without an opponent (Charlie); left out",
        "wb: no bracket round sheet 'Round 3'",
    ];

    private readonly List<string> _warnings = [];

    /// <summary>A sheet of these cells by reference, its empty rows left out as a workbook's are.</summary>
    private static SheetTable Cells(string name, params (string Reference, string Value)[] cells)
    {
        static (int Row, int Column) Parse(string reference)
        {
            var letters = new string([.. reference.TakeWhile(char.IsLetter)]);
            return (int.Parse(reference[letters.Length..]), letters.Aggregate(0, (n, c) => n * 26 + c - 'A' + 1) - 1);
        }
        var parsed = cells.Select(c => (Place: Parse(c.Reference), c.Value)).ToList();
        var numbers = parsed.Select(c => c.Place.Row).Distinct().Order().ToList();
        var rows = numbers.Select(n =>
        {
            var row = new string[parsed.Where(c => c.Place.Row == n).Max(c => c.Place.Column) + 1];
            Array.Fill(row, "");
            foreach (var (place, value) in parsed.Where(c => c.Place.Row == n))
                row[place.Column] = value;
            return row;
        }).ToList();
        return new SheetTable { Name = name, Rows = rows, RowNumbers = numbers };
    }

    private static SheetWorkbook Workbook(params SheetTable[] sheets) => new() { Sheets = [.. sheets] };

    private ArchiveBracket Parse(BracketTab tab, params SheetTable[] sheets) => BracketParser.Parse("wb", tab, Workbook(sheets), _warnings)!;

    private static SeriesRow Row(ArchiveBracketSeries s)
        => (s.Bracket, s.Round, s.Number, s.Home, s.Away, s.HomeSeed, s.AwaySeed, s.HomeWins, s.AwayWins, s.Winner);

    [Test]
    public void Cells_TheInfiniteTemplate_ReadsSeedsWinnersAndTheWinnersScoreFirst_ByesLeftOut()
    {
        // Seed 1 had a BYE (its quarter-final's cells are empty); 4 beat 5 2-1 though its score cell reads winner first
        var sheet = Cells("Playoffs",
            ("C4", "vs (0-0)"), ("G5", "Alpha"),
            ("B8", "S4"), ("C8", "Delta"), ("C10", "vs (2-1)"), ("B11", "S5"), ("C11", "Echo"), ("G8", "Echo"), ("G7", "vs (2-0)"),
            ("J11", "Echo (Cap)"), ("L13", "Echo"));
        var tab = new BracketTab
        {
            Sheet = "Playoffs",
            Slots =
            [
                new() { Round = 1, Home = "C2", Away = "C5", Score = "C4", Winner = "G5", HomeSeed = "B2", AwaySeed = "B5" },
                new() { Round = 1, Home = "C8", Away = "C11", Score = "C10", Winner = "G8", HomeSeed = "B8", AwaySeed = "B11" },
                new() { Round = 2, Home = "G5", Away = "G8", Score = "G7", Winner = "J11" },
                new() { Round = 3, Home = "J11", Away = "J14", Winner = "L13" },
            ],
        };

        var series = Parse(tab, sheet).Series.Select(Row);

        Assert.That(series, Is.EqualTo(new SeriesRow[]
        {
            (Bracket.Winner, 1, 1, "Delta", "Echo", 4, 5, 1, 2, SeasonMatchSide.Away),
            (Bracket.Winner, 2, 2, "Alpha", "Echo", null, null, 0, 2, SeasonMatchSide.Away),
        }), "The final's other side is empty: not played");
    }

    [Test]
    public void Cells_SeedsInNamesScoresNamingTheWinnerAndEachSidesOwnWins()
    {
        var sheet = Cells("Bracket",
            ("A1", "Rated R (4)"), ("A3", "Hammers (5)"), ("A2", "3-1 Rated R"),
            ("B1", "Beer - Seed 1"), ("B3", "Zeg - seed 5/6"), ("C1", "2"), ("C3", "0"),
            ("D1", "Team Name"), ("D3", "Match 9 (If Needed)"),
            ("E1", "Alpha"), ("E3", "Bravo"), ("F1", "1"), ("F3", "1"), ("G1", "Bravo"));
        var tab = new BracketTab
        {
            Sheet = "Bracket",
            SeedsInNames = true,
            Slots =
            [
                new() { Round = 1, Home = "A1", Away = "A3", Score = "A2" },
                new() { Round = 1, Home = "B1", Away = "B3", HomeScore = "C1", AwayScore = "C3" },
                new() { Round = 1, Home = "D1", Away = "D3" },
                new() { Round = 2, Home = "E1", Away = "E3", HomeScore = "F1", AwayScore = "F3", Winner = "G1" },
            ],
        };

        var series = Parse(tab, sheet).Series.Select(Row);

        Assert.That(series, Is.EqualTo(new SeriesRow[]
        {
            (Bracket.Winner, 1, 1, "Rated R", "Hammers", 4, 5, 3, 1, SeasonMatchSide.Home),
            (Bracket.Winner, 1, 2, "Beer", "Zeg", 1, null, 2, 0, SeasonMatchSide.Home),
            (Bracket.Winner, 2, 3, "Alpha", "Bravo", null, null, 1, 1, SeasonMatchSide.Away),
        }), "Placeholders are no team; a seed shared by two is none");
    }

    [Test]
    public void Cells_AScoreNothingNamesTheWinnerOf_IsLeftOut_AndTheWinnerIsTheTeamThatPlaysOn()
    {
        var sheet = Cells("Bracket", ("A1", "Alpha"), ("A3", "Bravo"), ("A2", "vs (2-0)"), ("B1", "Bravo"), ("B3", "Charlie"), ("C1", "Delta"), ("C3", "Echo"), ("C2", "2-1"));
        var tab = new BracketTab
        {
            Sheet = "Bracket",
            Slots =
            [
                new() { Round = 1, Home = "A1", Away = "A3", Score = "A2" },
                new() { Round = 2, Home = "B1", Away = "B3" },
                new() { Round = 3, Home = "C1", Away = "C3", Score = "C2" },
            ],
        };

        var series = Parse(tab, sheet).Series.Select(s => (s.Home, s.HomeWins, s.AwayWins, s.Winner));

        Assert.That(series, Is.EqualTo(new (string, int?, int?, SeasonMatchSide?)[]
        {
            ("Alpha", 0, 2, SeasonMatchSide.Away),
            ("Bravo", null, null, null),
            ("Delta", null, null, null),
        }), "Bravo plays on; nothing says who won the last two");
    }

    [Test]
    public void Cells_AGrandFinalWithASuddenDeath_WasWonByTheLosersBracketsTeam_TheLosersBracketNumberedFromOne()
    {
        var sheet = Cells("Playoffs", ("A1", "Alpha"), ("A2", "Bravo"), ("B1", "Charlie"), ("B2", "Bravo"), ("C1", "Alpha"), ("C2", "Charlie"), ("D1", "Charlie"));
        var tab = new BracketTab
        {
            Sheet = "Playoffs",
            Slots =
            [
                new() { Round = 1, Home = "A1", Away = "A2", Winner = "C1" },
                new() { Bracket = Bracket.Loser, Round = 1, Home = "B1", Away = "B2", Winner = "C2" },
                new() { Bracket = Bracket.GrandFinal, Round = 2, Home = "C1", Away = "C2" },
                new() { Bracket = Bracket.GrandFinalSuddenDeath, Round = 3, Home = "C1", Away = "C2", Winner = "D1" },
            ],
        };

        var series = Parse(tab, sheet).Series.Select(s => (s.Bracket, s.Number, s.Winner));

        Assert.That(series, Is.EqualTo(new (Bracket, int, SeasonMatchSide?)[]
        {
            (Bracket.Winner, 1, SeasonMatchSide.Home),
            (Bracket.Loser, 1, SeasonMatchSide.Home),
            (Bracket.GrandFinal, 2, SeasonMatchSide.Away),
            (Bracket.GrandFinalSuddenDeath, 3, SeasonMatchSide.Away),
        }));
    }

    [Test]
    public void Cells_NoSuchSheet_IsNoBracket_Warned()
    {
        var bracket = BracketParser.Parse("wb", new BracketTab { Sheet = "Playoffs" }, Workbook(), _warnings);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(bracket, Is.Null);
            Assert.That(_warnings, Is.EqualTo(NoPlayoffsSheet));
        }
    }

    private static SheetTable Round(string name, params string[][] rows) => new() { Name = name, Rows = [["Seed", "Team Name", "Player", "Wins"], .. rows] };

    private static string[] Line(string seed, string team, string player, string wins) => [seed, team, player, wins];

    [Test]
    public void Rounds_PairTheTeamsRuns_ReadTheLosersBracket_AndTheGrandFinalsSuddenDeath()
    {
        var round1 = Round("Round 1",
            Line("1", "Alpha", "a1", "1"), Line("1", "Alpha", "a2", "1"), Line("4", "Delta", "d1", "0"), Line("", "", "d2", "0"),
            // A forfeit: no wins on either side, Bravo plays on
            Line("Seed 2", "Bravo", "b1", ""), Line("Seed 2", "Bravo", "b2", ""), Line("Seed 3", "Charlie", "c1", ""), Line("Seed 3", "Charlie", "c2", ""),
            ["Losers Bracket: Round 1"],
            // Charlie's game: one of Delta's players listed under Echo in the middle of it
            Line("4", "Delta", "d1", "1"), Line("5", "Echo", "e1", "1"), Line("4", "Delta", "d2", "1"), Line("3", "Charlie", "c1", "0"), Line("3", "Charlie", "c2", "0"));
        var finals = Round("Finals",
            Line("1", "Alpha", "a1", "0"), Line("1", "Alpha", "a2", "0"), Line("2", "Bravo", "b1", "1"), Line("2", "Bravo", "b2", "1"),
            Line("1", "Alpha", "a1", "1"), Line("1", "Alpha", "a2", "1"), Line("2", "Bravo", "b1", "0"), Line("2", "Bravo", "b2", "0"),
            ["Losers Bracket: Round 2"],
            Line("3", "Charlie", "c1", "1"), Line("3", "Charlie", "c2", "1"), Line("4", "Delta", "d1", "0"), Line("4", "Delta", "d2", "0"));
        var tab = new BracketTab { Rounds = [new() { Sheet = "Round 1", Round = 1 }, new() { Sheet = "Finals", Round = 2, Bracket = Bracket.GrandFinal }] };

        var series = Parse(tab, round1, finals).Series.Select(Row);

        Assert.That(series, Is.EqualTo(new SeriesRow[]
        {
            (Bracket.Winner, 1, 1, "Alpha", "Delta", 1, 4, 1, 0, SeasonMatchSide.Home),
            (Bracket.Winner, 1, 2, "Bravo", "Charlie", 2, 3, null, null, SeasonMatchSide.Home),
            (Bracket.Loser, 1, 1, "Delta", "Charlie", 4, 3, 1, 0, SeasonMatchSide.Home),
            (Bracket.Loser, 2, 2, "Charlie", "Delta", 3, 4, 1, 0, SeasonMatchSide.Home),
            (Bracket.GrandFinal, 2, 3, "Alpha", "Bravo", 1, 2, 0, 1, SeasonMatchSide.Away),
            (Bracket.GrandFinalSuddenDeath, 3, 4, "Alpha", "Bravo", 1, 2, 1, 0, SeasonMatchSide.Home),
        }), "The grand final's tab: its losers' round first; a second game of its teams is the sudden death");
    }

    [Test]
    public void Rounds_AGrandFinalsSecondGame_StartingWithTheFirstsLastTeam_IsItsOwn()
    {
        // GWL Tournament Series #1's Finals: Bravo's rows of the first game, then Bravo's again of the second
        var finals = Round("Finals", [.. Team("1", "Alpha", "a", "1"), .. Team("2", "Bravo", "b", "0"),
            // A blank team cell is the team above's, and a row naming no player one more of its team's
            .. Team("2", "Bravo", "b", "1")[..2], Line("", "", "b3", "1"), Line("2", "Bravo", "b4", "1"), .. Team("1", "Alpha", "a", "0"), Line("1", "Alpha", "", "0")]);

        var series = Parse(new BracketTab { Rounds = [new() { Sheet = "Finals", Round = 5, Bracket = Bracket.GrandFinal }] }, finals).Series.Select(Row);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(series, Is.EqualTo(new SeriesRow[]
            {
                (Bracket.GrandFinal, 5, 1, "Alpha", "Bravo", 1, 2, 1, 0, SeasonMatchSide.Home),
                (Bracket.GrandFinalSuddenDeath, 6, 2, "Bravo", "Alpha", 2, 1, 1, 0, SeasonMatchSide.Home),
            }));
            Assert.That(_warnings, Is.Empty);
        }
    }

    /// <summary>A team's game in a round tab: a row for each of its four players.</summary>
    private static string[][] Team(string seed, string team, string players, string wins)
        => [.. Enumerable.Range(1, 4).Select(i => Line(seed, team, players + i, wins))];

    // A row copied inside a team's rows or after its whole team's, and two rows of a name that is no one player's
    [TestCase("a1,a2,a2,a3,a4")]
    [TestCase("a1,a2,a3,a4,a4")]
    [TestCase("a1,a2,a3,a4,a1,a2,a3")]
    [TestCase("a1,Sub,Sub,a4")]
    [TestCase("0,0,a3,a4")]
    public void Rounds_ARepeatedName_DoesNotSplitItsTeamsRows(string alpha)
    {
        var round1 = Round("Round 1", [.. alpha.Split(',').Select(player => Line("1", "Alpha", player, "1")), .. Team("2", "Bravo", "b", "0"),
            .. Team("3", "Charlie", "c", "1"), .. Team("4", "Delta", "d", "0")]);

        var series = Parse(new BracketTab { Rounds = [new() { Sheet = "Round 1", Round = 1 }] }, round1).Series.Select(s => (s.Home, s.Away));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(series, Is.EqualTo(new[] { ("Alpha", "Bravo"), ("Charlie", "Delta") }));
            Assert.That(_warnings, Is.Empty);
        }
    }

    [Test]
    public void Rounds_EachSeries_NamesItsTeamsRows()
    {
        // Row 1 the header; Alpha and Delta rows 2 to 5 (Delta's second player under a blank team cell), the losers' header row
        // 6, then Delta rows 7 and 9 around a stray Echo row 8, Charlie rows 10 and 11
        var round1 = Round("Round 1",
            Line("1", "Alpha", "a1", "1"), Line("1", "Alpha", "a2", "1"), Line("4", "Delta", "d1", "0"), Line("", "", "d2", "0"),
            ["Losers Bracket: Round 1"],
            Line("4", "Delta", "d1", "1"), Line("5", "Echo", "e1", "1"), Line("4", "Delta", "d2", "1"), Line("3", "Charlie", "c1", "0"), Line("3", "Charlie", "c2", "0"));

        var origins = Parse(new BracketTab { Rounds = [new() { Sheet = "Round 1", Round = 1 }] }, round1).Series.Select(s => (s.Origin?.Sheet, s.Origin?.Cells)).ToList();

        Assert.That(origins, Is.EqualTo(new[] { ((string?)"Round 1", (string?)"A2:D5"), ("Round 1", "A7:D11") }), "from the home team's first row to the away team's last");
    }

    [Test]
    public void Rounds_ATeamWithoutAnOpponent_IsLeftOut_Warned_AndAMissingTabIsNoBracket()
    {
        var round1 = Round("Round 1", Line("1", "Alpha", "a1", "1"), Line("2", "Bravo", "b1", "0"), Line("3", "Charlie", "c1", "0"));
        var noHeader = new SheetTable { Name = "Round 2", Rows = [["nothing here"]] };

        var bracket = Parse(new BracketTab { Rounds = [new() { Sheet = "Round 1", Round = 1 }, new() { Sheet = "Round 2", Round = 2 }] }, round1, noHeader);
        var missing = BracketParser.Parse("wb", new BracketTab { Rounds = [new() { Sheet = "Round 3", Round = 3 }] }, Workbook(round1), _warnings);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(bracket.Series.Select(s => (s.Home, s.Away)), Is.EqualTo(new[] { ("Alpha", "Bravo") }));
            Assert.That(missing, Is.Null);
            Assert.That(_warnings, Is.EqualTo(OddTeamAndMissingTab));
        }
    }

    [Test]
    public void Cells_WhatTheCellsLeaveUnsaid_StaysUnsaid()
    {
        var sheet = Cells("Bracket",
            // A winner cell naming neither side, and a score that is no score
            ("A1", "Alpha"), ("A3", "Bravo"), ("A2", "TBD"), ("A4", "Zulu"),
            // Even wins of their own cells
            ("B1", "Charlie"), ("B3", "Delta"), ("C1", "1"), ("C3", "1"),
            // A score naming its winner after the winner cell said it, and wins of nothing in their own cells
            ("D1", "Echo"), ("D3", "Foxtrot"), ("D2", "2-0 Foxtrot"), ("D4", "Echo"), ("E1", "0"), ("E3", "0"),
            // A score naming nobody
            ("F1", "Golf"), ("F3", "Hotel"), ("F2", "2-1"),
            // A score of nothing
            ("G1", "India"), ("G3", "Juliet"), ("G2", "vs (0-0)"),
            // More wins for the away side in their own cells; none at all and no score cell
            ("H1", "Kilo"), ("H3", "Lima"), ("I1", "0"), ("I3", "2"),
            ("J1", "Mike"), ("J3", "November"), ("K1", "0"), ("K3", "0"));
        var tab = new BracketTab
        {
            Sheet = "Bracket",
            Slots =
            [
                new() { Round = 1, Home = "A1", Away = "A3", Score = "A2", Winner = "A4" },
                new() { Round = 1, Home = "B1", Away = "B3", Score = "B2", HomeScore = "C1", AwayScore = "C3", Winner = "B4" },
                new() { Round = 1, Home = "D1", Away = "D3", Score = "D2", HomeScore = "E1", AwayScore = "E3", Winner = "D4", BestOf = 3 },
                new() { Round = 1, Home = "F1", Away = "F3", Score = "F2" },
                new() { Round = 1, Home = "G1", Away = "G3", Score = "G2" },
                new() { Round = 1, Home = "H1", Away = "H3", HomeScore = "I1", AwayScore = "I3" },
                new() { Round = 1, Home = "J1", Away = "J3", HomeScore = "K1", AwayScore = "K3" },
            ],
        };

        var series = Parse(tab, sheet).Series.Select(s => (s.Home, s.HomeWins, s.AwayWins, s.Winner, s.BestOf));

        Assert.That(series, Is.EqualTo(new (string, int?, int?, SeasonMatchSide?, int?)[]
        {
            ("Alpha", null, null, null, null),
            ("Charlie", 1, 1, null, null),
            ("Echo", 2, 0, SeasonMatchSide.Home, 3),
            ("Golf", null, null, null, null),
            ("India", null, null, null, null),
            ("Kilo", 0, 2, SeasonMatchSide.Away, null),
            ("Mike", null, null, null, null),
        }), "Echo's winner cell wins over its score's name; 1-1 and 0-0 decide nothing");
    }

    [Test]
    public void Cells_AWinnersCellWithItsSeed_IsItsSide_AndWinsSayingOtherwiseAreLeftOut()
    {
        var sheet = Cells("Bracket",
            ("A1", "Like Clockwork - seed 4"), ("A3", "Beer - Seed 1"), ("A2", "vs (2-1)"), ("B2", "Beer - Seed 1"),
            ("C1", "Alpha"), ("C3", "Bravo"), ("D1", "1"), ("D3", "2"), ("E2", "Alpha"));
        var tab = new BracketTab
        {
            Sheet = "Bracket",
            SeedsInNames = true,
            Slots =
            [
                new() { Round = 1, Home = "A1", Away = "A3", Score = "A2", Winner = "B2" },
                new() { Round = 1, Home = "C1", Away = "C3", HomeScore = "D1", AwayScore = "D3", Winner = "E2" },
            ],
        };

        var series = Parse(tab, sheet).Series.Select(s => (s.Home, s.HomeWins, s.AwayWins, s.Winner));

        Assert.That(series, Is.EqualTo(new (string, int?, int?, SeasonMatchSide?)[]
        {
            ("Like Clockwork", 1, 2, SeasonMatchSide.Away),
            ("Alpha", null, null, SeasonMatchSide.Home),
        }), "The winner's cell is the sheet's word: 1-2 cells against it are a typo");
    }

    [Test]
    public void Cells_NoSheetNamed_IsNoBracket_Warned()
    {
        var bracket = BracketParser.Parse("wb", new BracketTab(), Workbook(), _warnings);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(bracket, Is.Null);
            Assert.That(_warnings, Is.EqualTo(NoSheetNamed));
        }
    }

    [Test]
    public void Rounds_ALosersSeriesWithoutAWinner_IsWonByTheTeamThatPlaysOnInTheLosersBracket()
    {
        // No Seed or Wins column; rows before any team are nobody's; a losers' header without a round is the tab's round
        var round = new SheetTable
        {
            Name = "Round 1",
            Rows =
            [
                ["Team Name", "Player"], ["", "nobody"],
                ["Alpha", "a1"], ["Bravo", "b1"],
                ["Losers Bracket"],
                ["Charlie", "c1"], ["Delta", "d1"],
                ["Losers Bracket: Round 2"],
                ["Bravo", "b1"], ["Delta", "d1"],
                ["Losers Bracket: Round 3"],
                ["Delta", "d1"], ["Echo", "e1"],
            ],
        };

        var series = Parse(new BracketTab { Rounds = [new() { Sheet = "Round 1", Round = 1 }] }, round).Series
            .Select(s => (s.Bracket, s.Round, s.Home, s.HomeSeed, s.Winner));

        Assert.That(series, Is.EqualTo(new (Bracket, int, string, int?, SeasonMatchSide?)[]
        {
            (Bracket.Winner, 1, "Alpha", null, null),
            (Bracket.Loser, 1, "Charlie", null, SeasonMatchSide.Away),
            (Bracket.Loser, 2, "Bravo", null, SeasonMatchSide.Away),
            (Bracket.Loser, 3, "Delta", null, null),
        }), "Alpha and Bravo: a winners' series, and Bravo plays on only in the losers' bracket");
    }

    [TestCase("S3", 3)]
    [TestCase("Seed 6", 6)]
    [TestCase("1st", 1)]
    [TestCase("4", 4)]
    [TestCase("2.0", 2)]
    [TestCase("S1/2", null)]
    [TestCase("", null)]
    [TestCase("0", null)]
    [TestCase("1.5", null)]
    [TestCase("-1", null)]
    [TestCase("S0", null)]
    [TestCase("abc", null)]
    public void Seed_ReadsTheSheetsWaysOfWritingOne(string cell, int? seed)
    {
        Assert.That(BracketParser.Seed(cell), Is.EqualTo(seed));
    }

    private static readonly string[] ExpectedParsedTableKeys = ["hub/Player_Stats#seugbl-s17"];

    [Test]
    public void ParseTable_ReadsNormalizedBracketRows_GroupedByCanonicalSeason()
    {
        var stats = new StatsTable
        {
            Sheet = "Player_Stats",
            Game = "halo4",
            SeasonColumn = "season_id",
            Seasons = new()
            {
                ["eugbl-s17"] = new() { Name = "EUGBL Season 17", League = "EUGBL" },
            },
        };
        var sheet = new SheetTable
        {
            Name = "Brackets",
            Rows =
            [
                ["season_id", "bracket", "round", "seed_1", "team_1", "score_1", "seed_2", "team_2", "score_2", "winner"],
                ["eugbl-s17", "GrandFinal", "2", "1", "Alpha", "2", "2", "Bravo", "1", "Alpha"],
                ["eugbl-s17", "Winner", "1", "1", "Alpha", "2", "4", "Charlie", "0", "Alpha"],
                ["eugbl-s17", "Loser", "1", "2", "Bravo", "", "3", "Delta", "", "Bravo"],
                ["other-season", "Winner", "1", "1", "X", "2", "2", "Y", "0", "X"],
            ],
        };

        var parsed = BracketParser.ParseTable("hub", new BracketTableConfig { Sheet = "Brackets", Stats = "Player_Stats" }, stats, Workbook(sheet), _warnings);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_warnings, Is.Empty);
            Assert.That(parsed.Keys, Is.EqualTo(ExpectedParsedTableKeys));
            var series = parsed["hub/Player_Stats#seugbl-s17"].Series;
            Assert.That(series.Select(s => (s.Bracket, s.Round, s.Number, s.Home, s.Away, s.HomeWins, s.AwayWins, s.Winner)), Is.EqualTo(new[]
            {
                (Bracket.Winner, 1, 1, "Alpha", "Charlie", (int?)2, (int?)0, (SeasonMatchSide?)SeasonMatchSide.Home),
                (Bracket.Loser, 1, 1, "Bravo", "Delta", null, null, (SeasonMatchSide?)SeasonMatchSide.Home),
                (Bracket.GrandFinal, 2, 2, "Alpha", "Bravo", 2, 1, (SeasonMatchSide?)SeasonMatchSide.Home),
            }), "Winners/Losers/GrandFinal ordering and per-side numbering match BracketParser");
        }
    }

    private static StatsTable EugblStats() => new()
    {
        Sheet = "Player_Stats",
        Game = "halo4",
        SeasonColumn = "season_id",
        Seasons = new() { ["eugbl-s17"] = new() { Name = "EUGBL Season 17", League = "EUGBL" } },
    };

    [Test]
    public void ParseTable_ReadsEachKindOfRound_SkipsRowsWithoutBothTeams_AndKeepsAScoreOnlyWhenItAgreesWithTheWinner()
    {
        var sheet = new SheetTable
        {
            Name = "Brackets",
            Rows =
            [
                ["season_id", "bracket", "round", "seed_1", "team_1", "score_1", "seed_2", "team_2", "score_2", "winner"],
                ["eugbl-s17", "Winner", "", "", "Alpha", "2", "", "Bravo", "1", ""],
                ["eugbl-s17", "Loser", "0", "3", "", "", "4", "Delta", "", ""],
                ["eugbl-s17", "Loser", "1", "3", "Charlie", "", "4", "", "", ""],
                ["eugbl-s17", "Grand Final Sudden Death", "3", "1", "Alpha", "1", "2", "Charlie", "0", "Alpha"],
                ["eugbl-s17", "Grand Final", "2", "1", "Alpha", "3", "2", "Charlie", "0", "Alpha"],
                ["eugbl-s17", "Loser", "1", "3", "Charlie", "2", "4", "Delta", "0", "Charlie"],
                ["eugbl-s17", "Loser", "2", "5", "Echo", "0", "6", "Foxtrot", "2", "Echo"],
                ["eugbl-s17", "", "2", "7", "Golf", "1", "8", "Hotel", "1", ""],
                ["eugbl-s17", "Winner", "3", "", "India", "0", "", "Juliet", "0", ""],
            ],
        };

        var series = BracketParser.ParseTable("hub", new BracketTableConfig { Sheet = "Brackets", Stats = "Player_Stats" }, EugblStats(), Workbook(sheet), _warnings)
            ["hub/Player_Stats#seugbl-s17"].Series;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_warnings, Is.Empty);
            Assert.That(series.Select(s => (s.Bracket, s.Round, s.Number, s.Home, s.Away, s.HomeSeed)), Is.EqualTo(new[]
            {
                (Bracket.Winner, 1, 1, "Alpha", "Bravo", (int?)null),
                (Bracket.Winner, 2, 2, "Golf", "Hotel", 7),
                (Bracket.Winner, 3, 3, "India", "Juliet", null),
                (Bracket.Loser, 1, 1, "Charlie", "Delta", 3),
                (Bracket.Loser, 2, 2, "Echo", "Foxtrot", 5),
                (Bracket.GrandFinal, 2, 4, "Alpha", "Charlie", 1),
                (Bracket.GrandFinalSuddenDeath, 3, 5, "Alpha", "Charlie", 1),
            }));
            Assert.That((series[0].HomeWins, series[0].AwayWins, series[0].Winner), Is.EqualTo(((int?)2, (int?)1, (SeasonMatchSide?)SeasonMatchSide.Home)),
                "a score names the winner the table doesn't");
            Assert.That((series[1].HomeWins, series[1].AwayWins), Is.EqualTo(((int?)1, (int?)1)), "a tied score is kept");
            Assert.That((series[2].HomeWins, series[2].AwayWins), Is.EqualTo(((int?)null, (int?)null)), "a score of no games is none");
            Assert.That((series[4].HomeWins, series[4].AwayWins, series[4].Winner), Is.EqualTo(((int?)null, (int?)null, (SeasonMatchSide?)SeasonMatchSide.Home)),
                "a score that says the other side won is left out");
        }
    }

    [Test]
    public void ParseTable_FindsColumnsByTheirOtherNames_AndAScoreDecidesASeriesNoWinnerColumnNames()
    {
        var sheet = new SheetTable
        {
            Name = "Brackets",
            Rows =
            [
                ["season", "home", "away", "score_1", "score_2"],
                ["eugbl-s17", "Alpha", "Bravo", "1", "2"],
            ],
        };

        var series = BracketParser.ParseTable("hub", new BracketTableConfig { Sheet = "Brackets", Stats = "Player_Stats" }, EugblStats(), Workbook(sheet), _warnings)
            ["hub/Player_Stats#seugbl-s17"].Series;

        Assert.That(series.Select(s => (s.Bracket, s.Round, s.Home, s.Away, s.HomeSeed, s.AwaySeed, s.HomeWins, s.AwayWins, s.Winner)), Is.EqualTo(new[]
        {
            (Bracket.Winner, 1, "Alpha", "Bravo", (int?)null, (int?)null, (int?)1, (int?)2, (SeasonMatchSide?)SeasonMatchSide.Away),
        }));
    }

    [Test]
    public void ParseTable_ARoundOfNoneIsTheFirst_OneScoreIsNone_AndATiedScoreStaysBesideANamedWinner()
    {
        var sheet = new SheetTable
        {
            Name = "Brackets",
            Rows =
            [
                ["season_id", "bracket", "round", "team_1", "score_1", "team_2", "score_2", "winner"],
                ["eugbl-s17", "Winner", "-1", "Kilo", "2", "Lima", "", "Kilo"],
                ["eugbl-s17", "Winner", "2", "Mike", "1", "November", "1", "November"],
            ],
        };

        var series = BracketParser.ParseTable("hub", new BracketTableConfig { Sheet = "Brackets", Stats = "Player_Stats" }, EugblStats(), Workbook(sheet), _warnings)
            ["hub/Player_Stats#seugbl-s17"].Series;

        Assert.That(series.Select(s => (s.Round, s.Home, s.HomeWins, s.AwayWins, s.Winner)), Is.EqualTo(new[]
        {
            (1, "Kilo", (int?)null, (int?)null, (SeasonMatchSide?)SeasonMatchSide.Home),
            (2, "Mike", 1, 1, SeasonMatchSide.Away),
        }));
    }

    private static readonly string[] BracketTableSheets = ["Missing", "Header Only", "No Home", "No Teams"];

    private static readonly string[] BracketTableWarnings =
    [
        "hub: no bracket sheet 'Missing'",
        "hub: bracket sheet 'No Home' is missing required season or team columns",
        "hub: bracket sheet 'No Teams' is missing required season or team columns",
    ];

    [Test]
    public void ParseTable_ASheetThatIsNotThere_HasNoRows_OrNamesNoTeams_ReadsNoBracket()
    {
        var headerOnly = new SheetTable { Name = "Header Only", Rows = [["season_id", "team_1", "team_2"]] };
        var noTeams = new SheetTable { Name = "No Teams", Rows = [["season_id", "team_1"], ["eugbl-s17", "Alpha"]] };
        var noHome = new SheetTable { Name = "No Home", Rows = [["season_id", "team_2"], ["eugbl-s17", "Bravo"]] };
        var workbook = Workbook(headerOnly, noHome, noTeams);

        var parsed = BracketTableSheets
            .Select(name => BracketParser.ParseTable("hub", new BracketTableConfig { Sheet = name, Stats = "Player_Stats" }, EugblStats(), workbook, _warnings))
            .ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(parsed.Select(p => p.Count), Has.All.EqualTo(0));
            Assert.That(_warnings, Is.EqualTo(BracketTableWarnings));
        }
    }

    private static readonly string[] NoRecordsSheet = ["wb: no records sheet 'Missing'"];

    [Test]
    public void Cells_AFinalNoCellDecides_GoesToTheSideWhosePlayoffRecordCouldNotHaveLostIt()
    {
        // H4 Bid 2022: "Beer - Seed 1 vs (2-0) Forklift Certified - Seed 3" and no champion's cell. The Teams tab writes each
        // team's record over its playoffs' ("16-2 (4-0)", "12-6 (4-2)"): Beer lost no playoff game, so it can't have lost the
        // final 2-0; Forklift Certified lost two
        var bracket = Cells("PLAYOFFS",
            ("C5", "Like Clockwork - seed 4"), ("C6", "vs (2-0)"), ("C7", "Beer - Seed 1"), ("D7", "Beer - Seed 1"),
            ("D8", "vs (2-0)"), ("D9", "Forklift Certified - Seed 3"));
        var teams = Cells("Teams",
            ("A1", "Seed 4"), ("B1", "Seed 1"), ("C1", "Seed 3"),
            ("A2", "Like Clockwork"), ("B2", "Beer"), ("C2", "Forklift Certified"),
            ("A3", "11-7 (2-3)"), ("B3", "16-2 (4-0)"), ("C3", "12-6 (4-2)"));
        var tab = new BracketTab
        {
            Sheet = "PLAYOFFS",
            SeedsInNames = true,
            RecordsSheet = "Teams",
            Slots =
            [
                new() { Round = 3, Home = "C5", Away = "C7", Score = "C6", Winner = "D7", BestOf = 3 },
                new() { Round = 4, Home = "D7", Away = "D9", Score = "D8", BestOf = 3 },
            ],
        };

        var series = Parse(tab, bracket, teams).Series.Select(Row);

        Assert.That(series, Is.EqualTo(new SeriesRow[]
        {
            (Bracket.Winner, 3, 1, "Like Clockwork", "Beer", 4, 1, 0, 2, SeasonMatchSide.Away),
            (Bracket.Winner, 4, 2, "Beer", "Forklift Certified", 1, 3, 2, 0, SeasonMatchSide.Home),
        }));
    }

    [Test]
    public void Cells_PlayoffRecords_DecideOnlyASeriesOneSideCouldNotHaveLost()
    {
        // Bravo lost no playoff game: Alpha lost the 2-0. Charlie and Delta each lost one, too few to have lost a 2-1: the
        // records can't tell. Foxtrot has no record. A tie breaker's game ("(0-1*)") isn't the playoffs' (Golf played no
        // other), and a record under no name is nobody's. Hotel's two unmarked brackets say no one record: it has none, so
        // Kilo's two losses decide nothing. Both tabs' "Indy" is the season's India by the tab's alias: India lost none,
        // Juliett two
        var bracket = Cells("Playoffs",
            ("A1", "Alpha"), ("A2", "vs (2-0)"), ("A3", "Bravo"),
            ("C1", "Charlie"), ("C2", "vs (2-1)"), ("C3", "Delta"),
            ("E1", "Echo"), ("E2", "vs (2-0)"), ("E3", "Foxtrot"),
            ("G1", "Hotel"), ("G2", "vs (2-0)"), ("G3", "Kilo"),
            ("I1", "Indy"), ("I2", "vs (2-0)"), ("I3", "Juliett"));
        var records = Cells("Teams",
            ("A1", "Alpha"), ("B1", "Bravo"), ("C1", "Charlie"), ("D1", "Delta"), ("E1", "Echo"), ("G1", "Golf"),
            ("H1", "Hotel"), ("I1", "Indy"), ("J1", "Juliett"), ("K1", "Kilo"),
            ("A2", "3-1 (2-2) (0-1*)"), ("B2", "3-1 (2-0)"), ("C2", "5-0 (2-1)"), ("D2", "4-1 (2-1)"), ("E2", "2-2 (0-0)"),
            ("F2", "1-1 (0-2)"), ("G2", "1-0 (1-0*)"),
            ("H2", "3-3 (2-2) (1-0)"), ("I2", "3-3 (2-0)"), ("J2", "3-3 (2-2)"), ("K2", "3-3 (2-2)"));
        var tab = new BracketTab
        {
            Sheet = "Playoffs",
            RecordsSheet = "Teams",
            Aliases = new() { ["Indy"] = "India" },
            Slots =
            [
                new() { Round = 1, Home = "A1", Away = "A3", Score = "A2" }, new() { Round = 1, Home = "C1", Away = "C3", Score = "C2" },
                new() { Round = 1, Home = "E1", Away = "E3", Score = "E2" }, new() { Round = 1, Home = "G1", Away = "G3", Score = "G2" },
                new() { Round = 1, Home = "I1", Away = "I3", Score = "I2" },
            ],
        };

        var series = Parse(tab, bracket, records).Series.Select(Row);

        Assert.That(series, Is.EqualTo(new SeriesRow[]
        {
            (Bracket.Winner, 1, 1, "Alpha", "Bravo", null, null, 0, 2, SeasonMatchSide.Away),
            (Bracket.Winner, 1, 2, "Charlie", "Delta", null, null, null, null, null),
            (Bracket.Winner, 1, 3, "Echo", "Foxtrot", null, null, null, null, null),
            (Bracket.Winner, 1, 4, "Hotel", "Kilo", null, null, null, null, null),
            (Bracket.Winner, 1, 5, "India", "Juliett", null, null, 2, 0, SeasonMatchSide.Home),
        }));
    }

    [Test]
    public void Cells_ARecordsSheetNotInTheWorkbook_IsWarned_AndDecidesNothing()
    {
        var bracket = Cells("Playoffs", ("A1", "Alpha"), ("A2", "vs (2-0)"), ("A3", "Bravo"));
        var tab = new BracketTab { Sheet = "Playoffs", RecordsSheet = "Missing", Slots = [new() { Round = 1, Home = "A1", Away = "A3", Score = "A2" }] };

        var series = Parse(tab, bracket).Series;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(series.Single().Winner, Is.Null);
            Assert.That(_warnings, Is.EqualTo(NoRecordsSheet));
        }
    }
}
