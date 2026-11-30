using System.Globalization;
using System.Text.RegularExpressions;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Historical.Import;
using GrifballWebApp.Historical.Sources;
using GrifballWebApp.Infrastructure.Excel;

namespace GrifballWebApp.Historical.Parsing;

/// <summary>
/// A season's playoff bracket from its sheets (<see cref="BracketTab"/>): a drawn bracket read cell by cell, or a tab per
/// round of game rows. Each series' winner is the side whose name went on to the cell its config names (the next round's,
/// the champion's), else the one its score names or gives more wins, else the one of its teams that plays on in the
/// bracket (a forfeit: no games, but the winner plays the next round). A grand final followed by its sudden death was
/// won by the losers' bracket's team (else there would have been none). A score is the winner's first ("vs (2-1)"), so
/// a score whose winner nothing says is left out.
/// </summary>
public static partial class BracketParser
{
    /// <summary>A Grifball team's players on the field: a round tab's rows of one team's game, at least.</summary>
    private const int TeamSize = 4;

    /// <summary>What a side's cell says when no team is there yet (a template's placeholders).</summary>
    private static readonly HashSet<string> Placeholders = new(StringComparer.OrdinalIgnoreCase) { "team name", "tbd", "winner", "loser", "bye", "vs", "champion", "champions" };

    private sealed class Draft
    {
        public Bracket Bracket { get; set; }
        public int Round { get; set; }
        public required string Home { get; init; }
        public required string Away { get; init; }
        public int? HomeSeed { get; init; }
        public int? AwaySeed { get; init; }
        public int? HomeWins { get; set; }
        public int? AwayWins { get; set; }
        public SeasonMatchSide? Winner { get; set; }
        public int? BestOf { get; init; }
        /// <summary>A score whose winner its cells don't say: the winner's wins and the loser's, for once it is known.</summary>
        public (int Winner, int Loser)? Unplaced { get; set; }
        /// <summary>The cells it was read from.</summary>
        public ArchiveOrigin? Origin { get; set; }
    }

    /// <summary>The bracket; null (a warning says why) when its tab isn't in the workbook.</summary>
    public static ArchiveBracket? Parse(string sourceId, BracketTab tab, SheetWorkbook workbook, List<string> warnings)
    {
        var drafts = tab.Rounds.Count > 0 ? FromRounds(sourceId, tab, workbook, warnings) : FromCells(sourceId, tab, workbook, warnings);
        return drafts is null ? null : BuildBracket(drafts, decided =>
        {
            // A final no cell decides: the side whose playoff record could not have lost it (#534)
            if (tab.RecordsSheet is not { } recordsSheet)
                return;
            if (workbook.Sheet(recordsSheet) is { } records)
                DecideByPlayoffLosses(decided, PlayoffLosses(records, tab.Aliases));
            else
                warnings.Add($"{sourceId}: no records sheet '{recordsSheet}'");
        });
    }

    /// <summary>Normalized playoff brackets from a database table (<see cref="BracketTableConfig"/>), keyed by each season's
    /// stats-table source ID (<c>{sourceId}/{stats.Sheet}#s{season_id}</c>).</summary>
    public static Dictionary<string, ArchiveBracket> ParseTable(string sourceId, BracketTableConfig config, StatsTable stats, SheetWorkbook workbook, List<string> warnings)
    {
        var sheet = workbook.Sheet(config.Sheet);
        if (sheet is null)
        {
            warnings.Add($"{sourceId}: no bracket sheet '{config.Sheet}'");
            return [];
        }
        if (sheet.Rows.Count < 2)
            return [];

        var header = sheet.Rows[0];
        var seasonCol = ColumnIndex(header, stats.SeasonColumn, "season_id", "season");
        var bracketCol = ColumnIndex(header, "bracket");
        var roundCol = ColumnIndex(header, "round");
        var seed1Col = ColumnIndex(header, "seed_1", "seed1");
        var team1Col = ColumnIndex(header, "team_1", "team1", "home");
        var score1Col = ColumnIndex(header, "score_1", "score1");
        var seed2Col = ColumnIndex(header, "seed_2", "seed2");
        var team2Col = ColumnIndex(header, "team_2", "team2", "away");
        var score2Col = ColumnIndex(header, "score_2", "score2");
        var winnerCol = ColumnIndex(header, "winner");
        if (seasonCol < 0 || team1Col < 0 || team2Col < 0)
        {
            warnings.Add($"{sourceId}: bracket sheet '{config.Sheet}' is missing required season or team columns");
            return [];
        }

        var canonicalIds = StatsTableParser.CanonicalSeasonIds(stats);
        var bySeason = new Dictionary<string, List<Draft>>(StringComparer.OrdinalIgnoreCase);
        var originOf = ArchiveOrigin.RowOf(sourceId, sheet);
        foreach (var row in sheet.Rows.Skip(1))
        {
            var rawSeason = ArchiveCells.TableValue(row, seasonCol);
            if (rawSeason is null || !canonicalIds.TryGetValue(rawSeason, out var canonicalId))
                continue;
            var (home, _) = Side(ArchiveCells.TableValue(row, team1Col) ?? "", seedsInNames: false);
            var (away, _) = Side(ArchiveCells.TableValue(row, team2Col) ?? "", seedsInNames: false);
            if (home is null || away is null)
                continue;

            var draft = TableDraft(row, home, away, bracketCol, roundCol, seed1Col, seed2Col);
            draft.Origin = originOf(row);
            TableResult(draft, row, winnerCol, score1Col, score2Col);

            if (!bySeason.TryGetValue(canonicalId, out var list))
                bySeason[canonicalId] = list = [];
            list.Add(draft);
        }

        return bySeason.ToDictionary(
            kv => Application.Historical.HistoricalKeys.SeasonSourceId(sourceId, $"{stats.Sheet}#s{kv.Key}"),
            kv => BuildBracket([.. kv.Value.OrderBy(TableBracketOrder).ThenBy(d => d.Round)]),
            StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>A table row's series: its bracket, round (1 when none) and seeds.</summary>
    private static Draft TableDraft(string[] row, string home, string away, int bracketCol, int roundCol, int seed1Col, int seed2Col)
    {
        var bracket = ParseBracketKind(ArchiveCells.TableValue(row, bracketCol));
        var round = ArchiveCells.TableInt(row, roundCol) is > 0 and var parsedRound ? parsedRound : 1;
        var seed1 = ArchiveCells.TableValue(row, seed1Col) is { } s1 ? Seed(s1) : null;
        var seed2 = ArchiveCells.TableValue(row, seed2Col) is { } s2 ? Seed(s2) : null;
        return new Draft
        {
            Bracket = bracket,
            Round = round,
            Home = home,
            Away = away,
            HomeSeed = seed1,
            AwaySeed = seed2,
        };
    }

    /// <summary>A table row's winner and score: the winner its column names, else the side the score gives more wins; a
    /// score that disagrees with the named winner is left out.</summary>
    private static void TableResult(Draft draft, string[] row, int winnerCol, int score1Col, int score2Col)
    {
        if (ArchiveCells.TableValue(row, winnerCol) is { } winnerText)
            draft.Winner = SideOf(draft, winnerText);
        if (ArchiveCells.TableInt(row, score1Col) is { } hs && ArchiveCells.TableInt(row, score2Col) is { } aws && hs + aws > 0)
        {
            if (draft.Winner is null || SideWithMore(hs, aws) is not { } more || more == draft.Winner)
                (draft.HomeWins, draft.AwayWins) = (hs, aws);
            draft.Winner ??= SideWithMore(hs, aws);
        }
    }

    /// <summary>A table series' place in bracket order: the winners' bracket, the losers', the grand final, its sudden death.</summary>
    private static int TableBracketOrder(Draft d)
        => d.Bracket is Bracket.GrandFinalSuddenDeath ? 3 : d.Bracket is Bracket.GrandFinal ? 2 : d.Bracket is Bracket.Loser ? 1 : 0;

    private static int ColumnIndex(string[] header, params string[] candidates)
    {
        foreach (var candidate in candidates)
        {
            var key = ArchiveCells.HeaderKey(candidate);
            var index = Array.FindIndex(header, h => ArchiveCells.HeaderKey(h) == key);
            if (index >= 0)
                return index;
        }
        return -1;
    }

    private static Bracket ParseBracketKind(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return Bracket.Winner;
        var key = ArchiveCells.HeaderKey(text);
        if (key.Contains("suddendeath", StringComparison.Ordinal))
            return Bracket.GrandFinalSuddenDeath;
        if (key.Contains("grandfinal", StringComparison.Ordinal))
            return Bracket.GrandFinal;
        if (key.Contains("loser", StringComparison.Ordinal))
            return Bracket.Loser;
        return Bracket.Winner;
    }

    /// <param name="drafts">The series as read, in bracket order.</param>
    /// <param name="decideMore">What else decides a series, once the cells have (a tab's records sheet).</param>
    private static ArchiveBracket BuildBracket(List<Draft> drafts, Action<List<Draft>>? decideMore = null)
    {
        Decide(drafts);
        decideMore?.Invoke(drafts);
        foreach (var draft in drafts.Where(d => d.Unplaced is not null && d.Winner is not null))
            (draft.HomeWins, draft.AwayWins) = draft.Winner is SeasonMatchSide.Home ? (draft.Unplaced!.Value.Winner, draft.Unplaced.Value.Loser) : (draft.Unplaced!.Value.Loser, draft.Unplaced.Value.Winner);
        var winners = 0;
        var losers = 0;
        return new ArchiveBracket
        {
            Series = [.. drafts.Select(d => new ArchiveBracketSeries
            {
                Bracket = d.Bracket,
                Round = d.Round,
                // The app's numbering: the losers' bracket from 1 again, the grand final on from the winners' bracket
                Number = d.Bracket is Bracket.Loser ? ++losers : ++winners,
                Home = d.Home,
                Away = d.Away,
                HomeSeed = d.HomeSeed,
                AwaySeed = d.AwaySeed,
                HomeWins = d.HomeWins,
                AwayWins = d.AwayWins,
                Winner = d.Winner,
                BestOf = d.BestOf,
                Origin = d.Origin,
            })],
        };
    }

    private static List<Draft>? FromCells(string sourceId, BracketTab tab, SheetWorkbook workbook, List<string> warnings)
    {
        if (tab.Sheet is null || workbook.Sheet(tab.Sheet) is not { } sheet)
        {
            warnings.Add($"{sourceId}: no bracket sheet '{tab.Sheet}'");
            return null;
        }
        var drafts = new List<Draft>();
        // An alias before the placeholders: a team never named ("Team Name", H3 Action 2022's RDG NHL) is a team
        string Aliased(string cell) => tab.Aliases.GetValueOrDefault(cell.Trim()) ?? cell;
        foreach (var slot in tab.Slots)
        {
            var (home, homeSeed) = Side(Aliased(sheet.At(slot.Home)), tab.SeedsInNames);
            var (away, awaySeed) = Side(Aliased(sheet.At(slot.Away)), tab.SeedsInNames);
            // A BYE, or a series not played (yet)
            if (home is null || away is null)
                continue;
            var draft = new Draft
            {
                Bracket = slot.Bracket,
                Round = slot.Round,
                Home = home,
                Away = away,
                HomeSeed = slot.HomeSeed is null ? homeSeed : Seed(sheet.At(slot.HomeSeed)),
                AwaySeed = slot.AwaySeed is null ? awaySeed : Seed(sheet.At(slot.AwaySeed)),
                BestOf = slot.BestOf,
                // Its two team cells, and the box between them
                Origin = new ArchiveOrigin(sourceId, sheet.Name, $"{slot.Home.Trim().ToUpperInvariant()}:{slot.Away.Trim().ToUpperInvariant()}", $"{sheet.At(slot.Home)} vs. {sheet.At(slot.Away)}"),
            };
            Score(draft, sheet, slot, tab.SeedsInNames);
            drafts.Add(draft);
        }
        return drafts;
    }

    /// <summary>The series' winner and wins from its cells.</summary>
    private static void Score(Draft draft, SheetTable sheet, BracketSlotCells slot, bool seedsInNames)
    {
        // The winner's cell carries a seed as its side's does ("Beer - Seed 1")
        if (slot.Winner is not null && Side(sheet.At(slot.Winner), seedsInNames).Name is { } winner)
            draft.Winner = SideOf(draft, winner);
        if (slot.HomeScore is not null && slot.AwayScore is not null
            && ArchiveCells.Number(sheet.At(slot.HomeScore)) is decimal home && ArchiveCells.Number(sheet.At(slot.AwayScore)) is decimal away
            && home + away > 0)
        {
            // Wins that say the other side won than the winner's cell (a cell typed wrong) are left out
            if (draft.Winner is null || SideWithMore(home, away) is not { } more || more == draft.Winner)
                (draft.HomeWins, draft.AwayWins) = ((int)home, (int)away);
            draft.Winner ??= SideWithMore(home, away);
            return;
        }
        if (slot.Score is null || ScorePattern().Match(sheet.At(slot.Score)) is not { Success: true } score)
            return;
        var (first, second) = (int.Parse(score.Groups["first"].Value, CultureInfo.InvariantCulture), int.Parse(score.Groups["second"].Value, CultureInfo.InvariantCulture));
        if (first + second == 0)
            return;
        if (score.Groups["named"].Value.Trim() is { Length: > 0 } named)
            draft.Winner ??= SideOf(draft, named);
        // The winner's first: its sides are placed once the winner is known (a score nothing says the winner of is left out)
        draft.Unplaced = (Math.Max(first, second), Math.Min(first, second));
    }

    private static List<Draft>? FromRounds(string sourceId, BracketTab tab, SheetWorkbook workbook, List<string> warnings)
    {
        var drafts = new List<Draft>();
        foreach (var round in tab.Rounds)
        {
            if (workbook.Sheet(round.Sheet) is not { } sheet)
            {
                warnings.Add($"{sourceId}: no bracket round sheet '{round.Sheet}'");
                return null;
            }
            // A tab's winners' bracket (or grand final) is played before its losers' round, but a grand final after it
            drafts.AddRange(RoundSeries(sourceId, sheet, round, warnings).OrderBy(d => d.Bracket is Bracket.Loser ? (round.Bracket is Bracket.GrandFinal ? 0 : 1) : (round.Bracket is Bracket.GrandFinal ? 1 : 0)));
        }
        return drafts;
    }

    /// <summary>A round tab's series: its sections (the winners' rows, then each "Losers Bracket: Round N"), each a run of
    /// teams' rows paired off in order.</summary>
    private static List<Draft> RoundSeries(string sourceId, SheetTable sheet, BracketRoundTab round, List<string> warnings)
    {
        var header = sheet.Rows.FindIndex(r => r.Any(c => ArchiveCells.HeaderKey(c) == "teamname"));
        if (header < 0)
            return [];
        var columns = sheet.Rows[header].Select(ArchiveCells.HeaderKey).ToList();
        var drafts = new List<Draft>();
        var between = ArchiveOrigin.BetweenOf(sourceId, sheet);
        foreach (var (section, rows) in Sections(sheet.Rows.Skip(header + 1), round))
            drafts.AddRange(Pair(sourceId, sheet.Name, between, section, Runs(Blocks(rows, columns)), warnings));
        return drafts;
    }

    /// <summary>A round tab's rows by section: the tab's own bracket first, then each losers' round its header starts.</summary>
    private static List<((Bracket Bracket, int Round) Section, List<string[]> Rows)> Sections(IEnumerable<string[]> rows, BracketRoundTab round)
    {
        var sections = new List<((Bracket Bracket, int Round) Section, List<string[]> Rows)> { ((round.Bracket, round.Round), []) };
        foreach (var row in rows)
        {
            var first = row.Length > 0 ? row[0].Trim() : "";
            if (first.StartsWith("Losers Bracket", StringComparison.OrdinalIgnoreCase))
                sections.Add(((Bracket.Loser, LosersRound(first) ?? round.Round), []));
            else
                sections[^1].Rows.Add(row);
        }
        return sections;
    }

    private static int? LosersRound(string header)
        => RoundPattern().Match(header) is { Success: true } m ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : null;

    /// <summary>A section's runs of rows of one team: its seed (its first row's) and its wins. A row without its team's name
    /// is the team above's; rows before any team are nobody's. A player who comes back after a run of a whole team, with a
    /// whole team's rows of theirs from there on, starts the team's next game's run (a grand final's two games, the
    /// second's first team the first's last); any other repeated name (a row copied, two "Sub"s) is one more of the run.</summary>
    private static List<Run> Blocks(List<string[]> rows, List<string> columns)
    {
        var (seedColumn, teamColumn, winsColumn, playerColumn) = (columns.IndexOf("seed"), columns.IndexOf("teamname"), columns.IndexOf("wins"), columns.IndexOf("player"));
        var blocks = new List<Run>();
        var players = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? team = null;
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            team = NonEmpty(Cell(row, teamColumn)) ?? team;
            if (team is null)
                continue;
            var player = NonEmpty(Cell(row, playerColumn));
            var again = player is not null && players.Contains(player) && blocks[^1].Team == team && blocks[^1].Rows >= TeamSize
                && WholeTeamFrom(rows, i, teamColumn, team);
            if (again || blocks.Count == 0 || blocks[^1].Team != team)
                players.Clear();
            if (player is not null)
                players.Add(player);
            AddRow(blocks, again, team, Seed(Cell(row, seedColumn)), ArchiveCells.Number(Cell(row, winsColumn)) ?? 0, row);
        }
        return blocks;
    }

    /// <summary>Whether a team's rows from one on are at least a whole team's.</summary>
    private static bool WholeTeamFrom(List<string[]> rows, int from, int teamColumn, string team)
        => rows.Skip(from).TakeWhile(row => (NonEmpty(Cell(row, teamColumn)) ?? team) == team).Take(TeamSize).Count() == TeamSize;

    private static string Cell(string[] row, int column) => column >= 0 && column < row.Length ? row[column] : "";

    private static string? NonEmpty(string cell) => string.IsNullOrWhiteSpace(cell) ? null : cell.Trim();

    /// <summary>A player's row: one more of its team's run of rows, or the start of the next run.</summary>
    private static void AddRow(List<Run> blocks, bool anotherGame, string team, int? seed, decimal wins, string[] row)
    {
        if (!anotherGame && blocks.Count > 0 && blocks[^1].Team == team)
            blocks[^1] = blocks[^1] with { Rows = blocks[^1].Rows + 1, Wins = blocks[^1].Wins + wins, Last = row };
        else
            blocks.Add(new Run(team, seed, 1, wins, row, row));
    }

    /// <summary>The teams' runs: a run inside another team's rows (a player listed under another team in the middle of a
    /// game's, <see cref="IsStray"/>) is that team's.</summary>
    private static List<Run> Runs(List<Run> blocks)
    {
        var runs = new List<Run>();
        for (var i = 0; i < blocks.Count; i++)
        {
            if (IsStray(runs, blocks, i))
            {
                runs[^1] = runs[^1] with { Rows = runs[^1].Rows + blocks[i + 1].Rows, Wins = runs[^1].Wins + blocks[i + 1].Wins, Last = blocks[i + 1].Last };
                i++;
                continue;
            }
            runs.Add(blocks[i]);
        }
        return runs;
    }

    /// <summary>A section's games: its runs two by two, a game each. A grand final's second game of its teams is its sudden death.</summary>
    /// <summary>A team's run of rows in a round tab: its name, seed, rows and wins, and its first and last rows (its series' cells).</summary>
    private readonly record struct Run(string Team, int? TeamSeed, int Rows, decimal Wins, string[] First, string[] Last);

    private static List<Draft> Pair(string sourceId, string sheet, Func<string[], string[], ArchiveOrigin> between, (Bracket Bracket, int Round) section, List<Run> runs, List<string> warnings)
    {
        if (runs.Count % 2 == 1)
            warnings.Add($"{sourceId}: bracket round '{sheet}' has a team without an opponent ({runs[^1].Team}); left out");
        var games = new List<Draft>();
        for (var i = 0; i + 1 < runs.Count; i += 2)
        {
            var (home, away) = (runs[i], runs[i + 1]);
            var winner = SideWithMore(home.Wins, away.Wins);
            var suddenDeath = section.Bracket is Bracket.GrandFinal && i > 0;
            games.Add(new Draft
            {
                Bracket = suddenDeath ? Bracket.GrandFinalSuddenDeath : section.Bracket,
                Round = suddenDeath ? section.Round + 1 : section.Round,
                Home = home.Team,
                Away = away.Team,
                HomeSeed = home.TeamSeed,
                AwaySeed = away.TeamSeed,
                // One game
                HomeWins = GameWon(winner, SeasonMatchSide.Home),
                AwayWins = GameWon(winner, SeasonMatchSide.Away),
                Winner = winner,
                BestOf = 1,
                // From the home team's first row to the away team's last
                Origin = between(home.First, away.Last),
            });
        }
        return games;
    }

    /// <summary>The side with more wins; null for even wins.</summary>
    private static SeasonMatchSide? SideWithMore(decimal home, decimal away)
        => home == away ? null : home > away ? SeasonMatchSide.Home : SeasonMatchSide.Away;

    /// <summary>A side's wins of a game: 1 for its winner, 0 for its loser, none without one.</summary>
    private static int? GameWon(SeasonMatchSide? winner, SeasonMatchSide side) => winner is null ? null : winner == side ? 1 : 0;

    /// <summary>A single row between two runs of the same team's, which together are no more than a team's four: a player
    /// listed under another team in the middle of that team's game (two games of the same teams are two runs of four).</summary>
    private static bool IsStray(List<Run> runs, List<Run> blocks, int i)
        => runs.Count > 0 && i + 1 < blocks.Count && blocks[i].Rows == 1 && runs[^1].Team == blocks[i + 1].Team && runs[^1].Rows + blocks[i + 1].Rows <= 4;

    /// <summary>
    /// The winners the sheets leave unsaid: a series' team that plays on in the bracket (its winners' bracket and grand
    /// final for a winners' bracket series; anywhere later for a losers' one) when its opponent doesn't, and the losers'
    /// bracket's team of a grand final that went to a sudden death.
    /// </summary>
    private static void Decide(List<Draft> drafts)
    {
        for (var i = 0; i < drafts.Count; i++)
        {
            var draft = drafts[i];
            if (draft.Winner is not null)
                continue;
            if (draft.Bracket is Bracket.GrandFinal && drafts.Skip(i + 1).Any(d => d.Bracket is Bracket.GrandFinalSuddenDeath))
            {
                draft.Winner = SeasonMatchSide.Away;
                continue;
            }
            var later = drafts.Skip(i + 1).Where(d => draft.Bracket is Bracket.Loser || d.Bracket is not Bracket.Loser).ToList();
            bool PlaysOn(string team) => later.Any(d => Same(d.Home, team) || Same(d.Away, team));
            var (home, away) = (PlaysOn(draft.Home), PlaysOn(draft.Away));
            // A series without a winner has even wins, if any: whoever plays on won it
            if (home != away)
                draft.Winner = home ? SeasonMatchSide.Home : SeasonMatchSide.Away;
        }
    }

    /// <summary>Each team's playoff losses from a tab of the teams' records (<see cref="BracketTab.RecordsSheet"/>): a record
    /// cell under the team's name (as the bracket tab's aliases name it), the season's then the playoffs' in brackets
    /// ("16-2 (4-0)"). A tie breaker's game, "(1-0*)", isn't the playoffs'. A record without brackets (no playoffs), with two
    /// unmarked ones (which is the playoffs'?) or under no name is no one's.</summary>
    private static List<(string Team, int Losses)> PlayoffLosses(SheetTable sheet, Dictionary<string, string> aliases)
    {
        var losses = new List<(string, int)>();
        for (var r = 1; r < sheet.Rows.Count; r++)
        {
            for (var c = 0; c < sheet.Rows[r].Length; c++)
            {
                var cell = sheet.Rows[r][c].Trim();
                var name = sheet.Cell(r - 1, c).Trim();
                var team = aliases.GetValueOrDefault(name) ?? name;
                if (team.Length == 0 || !RecordWithPlayoffsPattern().IsMatch(cell))
                    continue;
                var playoffs = PlayoffRecordPattern().Matches(cell);
                if (playoffs.Count == 1)
                    losses.Add((team, int.Parse(playoffs[0].Groups["losses"].Value, CultureInfo.InvariantCulture)));
            }
        }
        return losses;
    }

    /// <summary>
    /// The winners of series whose score is known but not whose it is, from the teams' playoff losses: its loser lost as many
    /// games as its winner won, so a side with fewer playoff losses than that won it, when the other side has enough (H4 Bid
    /// 2022's final: Beer, 0 losses, over Forklift Certified, 2, in a 2-0). Nothing is decided when both sides could have
    /// lost it, neither could, or a side has no record.
    /// </summary>
    private static void DecideByPlayoffLosses(List<Draft> drafts, List<(string Team, int Losses)> losses)
    {
        int? Of(string team) => losses.Where(l => Same(l.Team, team)).Select(l => (int?)l.Losses).FirstOrDefault();
        foreach (var draft in drafts.Where(d => d.Winner is null && d.Unplaced is not null))
        {
            var lostBy = draft.Unplaced!.Value.Winner;
            if (Of(draft.Home) is not int home || Of(draft.Away) is not int away)
                continue;
            if (home < lostBy && away >= lostBy)
                draft.Winner = SeasonMatchSide.Home;
            else if (away < lostBy && home >= lostBy)
                draft.Winner = SeasonMatchSide.Away;
        }
    }

    /// <summary>A side's team and the seed its name carries ("Rated R (4)", "Beer - Seed 1"); no team for an empty cell or
    /// a template's placeholder ("Team Name", "Match 3").</summary>
    public static (string? Name, int? Seed) Side(string cell, bool seedsInNames)
    {
        var text = cell.Trim();
        if (text.Length == 0 || Placeholders.Contains(text) || MatchLabelPattern().IsMatch(text))
            return (null, null);
        if (!seedsInNames)
            return (text, null);
        if (DashSeedPattern().Match(text) is { Success: true } dashed)
            return (dashed.Groups["name"].Value.Trim(), dashed.Groups["other"].Success ? (int?)null : int.Parse(dashed.Groups["seed"].Value, CultureInfo.InvariantCulture));
        if (BracketSeedPattern().Match(text) is { Success: true } bracketed)
            return (bracketed.Groups["name"].Value.Trim(), int.Parse(bracketed.Groups["seed"].Value, CultureInfo.InvariantCulture));
        return (text, null);
    }

    /// <summary>A seed cell: "S3", "Seed 6", "1st", "4"; null for an ambiguous one ("S1/2") or none.</summary>
    public static int? Seed(string cell)
    {
        var text = cell.Trim();
        if (SeedPattern().Match(text) is { Success: true } seed)
            return int.Parse(seed.Groups[1].Value, CultureInfo.InvariantCulture) is var parsed and >= 1 ? parsed : null;
        return ArchiveCells.Number(text) is decimal number && number >= 1 && number == decimal.Truncate(number) ? (int)number : null;
    }

    /// <summary>Which side a name is: the same letters, or the same but for a note in brackets ("Like Clockwork (Sab)").</summary>
    private static SeasonMatchSide? SideOf(Draft draft, string name)
        => Same(draft.Home, name) ? SeasonMatchSide.Home : Same(draft.Away, name) ? SeasonMatchSide.Away : (SeasonMatchSide?)null;

    private static bool Same(string a, string b)
        => Key(a) == Key(b) || Key(StandingsParser.WithoutNote(a)) == Key(StandingsParser.WithoutNote(b));

    private static string Key(string name) => HistoricalArchiveBuilder.TeamKey(name);

    [GeneratedRegex(@"^(?<first>\d+)\s*-\s*(?<second>\d+)\s*(?<named>.*)$|^vs\.?\s*\(\s*(?<first>\d+)\s*-\s*(?<second>\d+)\s*\)\s*(?<named>)$", RegexOptions.IgnoreCase)]
    private static partial Regex ScorePattern();

    /// <summary>A record with a bracket or more after it: "16-2 (4-0)", "10-8 (1-0*) (0-2)".</summary>
    [GeneratedRegex(@"^\d+\s*-\s*\d+(\s*\([^)]*\))+$")]
    private static partial Regex RecordWithPlayoffsPattern();

    /// <summary>A bracket of a playoff record, its losses second: "(4-2)", not a tie breaker's "(1-0*)".</summary>
    [GeneratedRegex(@"\(\s*\d+\s*-\s*(?<losses>\d+)\s*\)")]
    private static partial Regex PlayoffRecordPattern();

    [GeneratedRegex(@"Round\s*(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex RoundPattern();

    [GeneratedRegex(@"^Match\s*\d+", RegexOptions.IgnoreCase)]
    private static partial Regex MatchLabelPattern();

    [GeneratedRegex(@"^(?<name>.+?)\s+-\s+seed\s*(?<seed>\d+)(?<other>/\d+)?\b.*$", RegexOptions.IgnoreCase)]
    private static partial Regex DashSeedPattern();

    [GeneratedRegex(@"^(?<name>.+?)\s*\((?<seed>\d+)\)$")]
    private static partial Regex BracketSeedPattern();

    [GeneratedRegex(@"^(?:S|Seed\s*)?(\d+)(?:st|nd|rd|th)?$", RegexOptions.IgnoreCase)]
    private static partial Regex SeedPattern();
}
