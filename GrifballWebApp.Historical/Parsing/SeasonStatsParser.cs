using System.Text.RegularExpressions;
using GrifballWebApp.Infrastructure.Excel;
using GrifballWebApp.Application.Historical;
using GrifballWebApp.Historical.Sources;
using GrifballWebApp.Historical.Import;
using GrifballWebApp.Domain.Halo;

namespace GrifballWebApp.Historical.Parsing;

/// <summary>
/// A workbook's season stats tabs as archive entries (what compile-all-seasons.mjs made): each tab's header names its
/// columns (<see cref="Columns"/>), each row below is a player's stint; a gamertag seen again in the tab is a later stint
/// (traded mid-season).
/// </summary>
public static partial class SeasonStatsParser
{
    /// <summary>Header (lower case) to the stat it is.</summary>
    public static readonly IReadOnlyDictionary<string, string> Columns = new Dictionary<string, string>
    {
        ["player"] = "gamertag", ["gamertag"] = "gamertag", ["players"] = "gamertag", ["name"] = "gamertag",
        ["pro players"] = "gamertag", ["team/player"] = "gamertag",
        ["team"] = "teamName", ["team name"] = "teamName",
        ["games"] = "gamesPlayed", ["games played"] = "gamesPlayed", ["gamesplayed"] = "gamesPlayed", ["played"] = "gamesPlayed", ["gp"] = "gamesPlayed", ["total games"] = "gamesPlayed",
        ["wins"] = "wins", ["win"] = "wins", ["games won"] = "wins",
        ["losses"] = "losses", ["loses"] = "losses", ["loss"] = "losses", ["games lost"] = "losses",
        ["winpercent"] = "winPercent", ["win %"] = "winPercent", ["win percent"] = "winPercent", ["win/loss"] = "winPercent", ["win percentage"] = "winPercent",
        ["goals"] = "goals", ["goals for"] = "goals", ["kills"] = "kills", ["assists"] = "assists", ["assist"] = "assists", ["assists (special playoff stat)"] = "assists", ["deaths"] = "deaths",
        ["k/d"] = "kdRatio", ["kd"] = "kdRatio", ["kd ratio"] = "kdRatio", ["k/d ratio"] = "kdRatio", ["kda"] = "kdRatio",
        ["spread"] = "kdSpread", ["k/d spread"] = "kdSpread", ["kd spread"] = "kdSpread", ["k-d"] = "kdSpread",
        ["carrier kills"] = "carrierKills", ["carrier kill"] = "carrierKills", ["carrier killers"] = "carrierKills", ["ball carrier kills"] = "carrierKills", ["stops"] = "carrierKills",
        ["bomb stops"] = "carrierKills", ["bombstops"] = "carrierKills", ["plate stops"] = "carrierKills",
        ["avg life"] = "averageLifeSeconds", ["averagelife"] = "averageLifeSeconds", ["average life"] = "averageLifeSeconds",
        ["avg life duration"] = "averageLifeSeconds", ["average life duration"] = "averageLifeSeconds", ["average life (seconds)"] = "averageLifeSeconds",
        ["avg life (seconds)"] = "averageLifeSeconds",
        ["avg life (s)"] = "averageLifeSeconds", ["average life (s)"] = "averageLifeSeconds",
        ["time"] = "totalSecondsPlayed", ["minutes"] = "totalSecondsPlayed", ["minutes played"] = "totalSecondsPlayed", ["seconds played"] = "totalSecondsPlayed",
        ["time played (seconds)"] = "totalSecondsPlayed", ["time played (minutes)"] = "totalSecondsPlayed", ["time (m)"] = "totalSecondsPlayed", ["game time"] = "totalSecondsPlayed", ["gametime"] = "totalSecondsPlayed", ["timealive"] = "totalSecondsPlayed", ["playingtime"] = "totalSecondsPlayed",
        ["sprees"] = "sprees", ["killing spree"] = "sprees", ["killing sprees"] = "sprees", ["killingsprees"] = "sprees",
        ["multikills"] = "multiKills", ["multikill"] = "multiKills",
        ["exterminations"] = "exterminations", ["extermination"] = "exterminations", ["exterm"] = "exterminations", ["exterms"] = "exterminations",
        ["betrayals"] = "betrayals",
        ["hammer kills"] = "hammerKills", ["hammerkills"] = "hammerKills", ["ham kills"] = "hammerKills", ["sword kills"] = "swordKills", ["swordkills"] = "swordKills",
        ["ball kills"] = "ballKills", ["ballkills"] = "ballKills", ["punches"] = "punches", ["ball punches"] = "punches",
        ["score"] = "score", ["damage done"] = "damageDealt", ["damage taken"] = "damageTaken",
        // A pivot table's averages per game (SL24's): the line keeps the total, the average times the games
        ["avg score"] = "averageScore", ["avg damage dealt"] = "averageDamageDealt", ["avg damage taken"] = "averageDamageTaken",
        // Kept with the line (its extended metrics): rounds are not games (an Infinite game is several rounds)
        ["rounds won"] = "roundsWon", ["rounds lost"] = "roundsLost", ["rounds tied"] = "roundsTied", ["goal assists"] = "goalAssists",
    };

    /// <summary>The stats with no column of their own, kept in the line's extended metrics.</summary>
    private static readonly string[] ExtendedKeys = ["roundsWon", "roundsLost", "roundsTied", "goalAssists"];

    public static List<ArchiveSeason> Parse(string sourceId, HistoricalSourceConfig config, SheetWorkbook workbook, List<string> warnings)
        => Parse(sourceId, config, workbook, warnings, null);

    internal static List<ArchiveSeason> Parse(string sourceId, HistoricalSourceConfig config, SheetWorkbook workbook, List<string> warnings,
        List<(StatsTab Tab, ArchiveSeason Season, Dictionary<int, (string Key, string Header)> Columns)>? pendingGames)
    {
        var seasons = new List<ArchiveSeason>();
        var (rosters, rosterCells) = Rosters(sourceId, config, workbook, warnings);
        foreach (var tab in config.Tabs)
        {
            if (ParseTab(sourceId, config, workbook, tab, rosters, rosterCells, warnings, pendingGames) is { } season)
                seasons.Add(season);
        }
        if (TeamsOnly(sourceId, config, workbook) is { } teamsOnly)
            seasons.Add(teamsOnly);
        return seasons;
    }

    /// <summary>The season of a workbook with no stats tabs or tables (a league that kept no player stats): an entry with
    /// no player lines, keyed by its first standings tab of its own, whose teams the standings give. Null for any other, and
    /// when that tab isn't in the workbook (a season of no teams; the build warns of the tab).</summary>
    private static ArchiveSeason? TeamsOnly(string sourceId, HistoricalSourceConfig config, SheetWorkbook workbook)
    {
        if (config.Season is not { } defaults || config.Tabs.Count > 0 || config.Tables.Count > 0)
            return null;
        if (config.Standings.FirstOrDefault(s => s.Season is null) is not { } standings || workbook.Sheet(standings.Sheet) is null)
            return null;
        return new ArchiveSeason
        {
            SeasonName = defaults.Name,
            GameVersion = defaults.Game ?? "",
            League = defaults.League ?? "AGLA",
            Division = defaults.Division ?? "Open",
            Format = defaults.Format,
            SourceWorkbook = sourceId,
            SourceSheet = standings.Sheet,
            Titles = defaults.Titles,
        };
    }

    /// <summary>The teams' rosters, for players whose row names no team (or only the side of a game), and each player's roster cell.</summary>
    private static (Dictionary<string, string> Teams, Dictionary<string, ArchiveOrigin> Cells) Rosters(string sourceId, HistoricalSourceConfig config, SheetWorkbook workbook, List<string> warnings)
    {
        var rosters = new Dictionary<string, string>(StringComparer.Ordinal);
        var cells = new Dictionary<string, ArchiveOrigin>(StringComparer.Ordinal);
        foreach (var name in config.RosterSheets)
        {
            if (workbook.Sheet(name) is { } rosterSheet)
                foreach (var (player, team) in RosterParser.Parse(rosterSheet, config, null, sourceId, cells))
                    rosters.TryAdd(player, team);
            else
                warnings.Add($"{sourceId}: no sheet '{name}'");
        }
        return (rosters, cells);
    }

    /// <summary>A stats tab's season; null (with a warning) for a tab that isn't there or is empty.</summary>
    private static ArchiveSeason? ParseTab(string sourceId, HistoricalSourceConfig config, SheetWorkbook workbook, StatsTab tab,
        Dictionary<string, string> rosters, Dictionary<string, ArchiveOrigin> rosterCells, List<string> warnings,
        List<(StatsTab Tab, ArchiveSeason Season, Dictionary<int, (string Key, string Header)> Columns)>? pendingGames)
    {
        var sheet = workbook.Sheet(tab.Name);
        if (sheet is null || sheet.Rows.Count <= tab.HeaderRow + 1)
        {
            warnings.Add($"{sourceId}: no sheet '{tab.Name}', or it is empty");
            return null;
        }
        var columns = ColumnsOf(sheet.Rows[tab.HeaderRow]);
        foreach (var ignored in tab.IgnoreColumns ?? [])
            columns.Remove(ignored);
        var dataRows = sheet.Rows.Skip(tab.HeaderRow + 1).ToList();
        // A Team column of only 0s and 1s is the side of the player's last game (the stats tool's sheets), not a team
        var teamColumns = columns.Where(c => c.Value.Key == "teamName").Select(c => c.Key).ToList();
        var sides = teamColumns.Count > 0 && dataRows.Select(r => teamColumns.Select(c => c < r.Length ? r[c].Trim() : "").LastOrDefault(v => v.Length > 0))
            .OfType<string>().Where(v => v.Length > 0).DefaultIfEmpty("x").All(v => v is "0" or "1");
        var played = PlayedDates(sourceId, workbook, tab, sheet, dataRows, warnings);
        var players = TabPlayers(sourceId, sheet, config, tab, columns, sides, rosters, rosterCells);
        var defaults = config.Season;
        var entry = new ArchiveSeason
        {
            SeasonName = tab.CustomSeason ?? defaults?.Name ?? sourceId,
            GameVersion = tab.Game ?? defaults?.Game ?? "",
            League = defaults?.League ?? "AGLA",
            Division = defaults?.Division ?? "Open",
            Format = defaults?.Format,
            SourceWorkbook = sourceId,
            SourceSheet = tab.Name,
            IsPlayoffs = tab.IsPlayoffs,
            IsCombined = tab.IsCombined,
            Origin = ArchiveOrigin.Row(sourceId, sheet, tab.HeaderRow),
            FirstPlayedAt = played.Count > 0 ? played.Min() : null,
            LastPlayedAt = played.Count > 0 ? played.Max() : null,
            SourceYear = tab.Year,
            Titles = tab.CustomSeason is null ? defaults?.Titles : null,
            Players = players,
        };
        if (tab.GamesSheet is { } gamesName)
        {
            if (!gamesName.Contains('/'))
                CountGames(sourceId, workbook, gamesName, columns, players, warnings);
            else
                pendingGames?.Add((tab, entry, columns));
        }
        return entry;
    }

    /// <summary>When the tab's games were played: the stats tool's TimeStamp column (each player's last game), or another
    /// tab's (a match history headed Timestamp), for a stats tab without one.</summary>
    private static List<DateTime> PlayedDates(string sourceId, SheetWorkbook workbook, StatsTab tab, SheetTable sheet, List<string[]> dataRows, List<string> warnings)
    {
        var stampColumn = StampColumn(sheet.Rows[tab.HeaderRow]);
        var played = stampColumn < 0 ? [] : Stamps(dataRows, stampColumn);
        if (tab.DatesSheet is { } datesName)
        {
            if (workbook.Sheet(datesName) is { Rows.Count: > 0 } dates)
            {
                var column = StampColumn(dates.Rows[0]);
                if (column >= 0)
                    played.AddRange(Stamps(dates.Rows.Skip(1), column));
            }
            else
                warnings.Add($"{sourceId}: no sheet '{datesName}'");
        }
        return played;
    }

    internal sealed record GameRecordsResult(Dictionary<string, (int Games, int Wins, int Losses)> Counts, DateTime? FirstPlayedAt, DateTime? LastPlayedAt);

    /// <summary>Fills the games played, wins and losses the tab has no column for from its games tab
    /// (<see cref="StatsTab.GamesSheet"/>): a player's rows there, and of them the won and the lost (a tie or a game left
    /// unfinished is neither). A player with no games there, or with more than one line (stints the games can't be split
    /// between), keeps 0, with a warning.</summary>
    private static void CountGames(string sourceId, SheetWorkbook workbook, string gamesName, Dictionary<int, (string Key, string Header)> columns,
        List<ArchivePlayer> players, List<string> warnings)
    {
        if (GameRecords(sourceId, workbook, gamesName, warnings) is { } records)
            ApplyGameRecords(sourceId, gamesName, records, columns, players, warnings);
    }

    internal static void ApplyGameRecords(string sourceId, string gamesName, GameRecordsResult records, Dictionary<int, (string Key, string Header)> columns,
        List<ArchivePlayer> players, List<string> warnings)
    {
        var has = columns.Values.Select(c => c.Key).ToHashSet();
        foreach (var lines in players.GroupBy(p => HistoricalKeys.Normalize(p.Gamertag)))
        {
            var player = lines.First();
            if (!records.Counts.TryGetValue(lines.Key, out var record))
            {
                warnings.Add($"{sourceId}: no games of '{player.Gamertag}' in '{gamesName}'");
                continue;
            }
            if (lines.Count() > 1)
            {
                warnings.Add($"{sourceId}: '{player.Gamertag}' has {lines.Count()} lines: their games in '{gamesName}' can't be split");
                continue;
            }
            if (!has.Contains("gamesPlayed"))
                player.GamesPlayed = record.Games;
            if (!has.Contains("wins"))
                player.Wins = record.Wins;
            if (!has.Contains("losses"))
                player.Losses = record.Losses;
        }
    }

    /// <summary>Each player's games, wins and losses in a games tab: a Waypoint match export's PlayerId and Outcome (2 a win,
    /// 3 a loss), or a tab headed as a stats tab (its gamertag, Wins and Losses columns). Null, with a warning, for a tab
    /// that isn't there or has neither.</summary>
    internal static GameRecordsResult? GameRecords(string sourceId, SheetWorkbook workbook, string name, List<string> warnings)
    {
        if (workbook.Sheet(name) is not { Rows.Count: > 0 } sheet)
        {
            warnings.Add($"{sourceId}: no sheet '{name}'");
            return null;
        }
        if (GameColumnsOf(sheet.Rows[0]) is not { } columns)
        {
            warnings.Add($"{sourceId}: '{name}' has no player and result columns");
            return null;
        }
        var records = new Dictionary<string, (int Games, int Wins, int Losses)>(StringComparer.Ordinal);
        for (var r = 1; r < sheet.Rows.Count; r++)
        {
            var gamertag = sheet.Cell(r, columns.PlayerColumn).Trim();
            if (gamertag.Length == 0 || IsTotalsLabel(gamertag))
                continue;
            var (won, lost) = columns.Result(sheet, r);
            var key = HistoricalKeys.Normalize(gamertag);
            var (games, wins, losses) = records.GetValueOrDefault(key);
            records[key] = (games + 1, wins + (won ? 1 : 0), losses + (lost ? 1 : 0));
        }
        var stamp = StampColumn(sheet.Rows[0]);
        var played = stamp < 0 ? [] : Stamps(sheet.Rows.Skip(1), stamp);
        return new GameRecordsResult(records, played.Count > 0 ? played.Min() : null, played.Count > 0 ? played.Max() : null);
    }

    /// <summary>A games tab's columns: the player's, and the game's result (a Waypoint Outcome, or Wins and Losses).</summary>
    private sealed record GameColumns(int PlayerColumn, int OutcomeColumn, int WinsColumn, int LossesColumn)
    {
        private static decimal? Number(SheetTable sheet, int r, int column) => column >= 0 ? ArchiveCells.Number(sheet.Cell(r, column)) : null;

        public (bool Won, bool Lost) Result(SheetTable sheet, int r)
        {
            var outcome = Number(sheet, r, OutcomeColumn);
            return (outcome == (int)Outcomes.Won || Number(sheet, r, WinsColumn) > 0, outcome == (int)Outcomes.Lost || Number(sheet, r, LossesColumn) > 0);
        }
    }

    /// <summary>A games tab's columns by its header; null without a player column, or without a result column.</summary>
    private static GameColumns? GameColumnsOf(string[] header)
    {
        var columns = ColumnsOf(header);
        int Named(string text) => Array.FindIndex(header, h => h.Trim().Equals(text, StringComparison.OrdinalIgnoreCase));
        int Of(string key) => columns.Where(p => p.Value.Key == key).Select(p => p.Key).DefaultIfEmpty(-1).First();
        var player = Named("PlayerId") is var id and >= 0 ? id : Of("gamertag");
        var result = new GameColumns(player, Named("Outcome"), Of("wins"), Of("losses"));
        return player < 0 || (result.OutcomeColumn < 0 && result.WinsColumn < 0) ? null : result;
    }

    private static int StampColumn(string[] header) => Array.FindIndex(header, h => h.Trim().ToLowerInvariant() is "timestamp" or "time stamp" or "firstjoinedtime");

    private static List<DateTime> Stamps(IEnumerable<string[]> rows, int column)
        => rows.Select(r => PlayedAt(column < r.Length ? r[column] : null)).OfType<DateTime>().ToList();

    /// <summary>The tab's player lines: a row with a gamertag (not a totals row, or the header again), a player's second
    /// row their second stint, the team their row's (unless it is a side) or else their roster's.</summary>
    private static List<ArchivePlayer> TabPlayers(string sourceId, SheetTable sheet, HistoricalSourceConfig config, StatsTab tab, Dictionary<int, (string Key, string Header)> columns, bool sides,
        Dictionary<string, string> rosters, Dictionary<string, ArchiveOrigin> rosterCells)
    {
        var players = new List<ArchivePlayer>();
        var stints = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        string? currentTeam = null;
        var sideBySideStart = -1;
        for (var r = tab.HeaderRow + 1; r < sheet.Rows.Count; r++)
        {
            var row = sheet.Rows[r];
            var firstCell = row.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c))?.Trim();
            // The side-by-side games start where the main table ends
            if (tab.SideBySideGamesStart is { } sbs && firstCell?.StartsWith(sbs, StringComparison.OrdinalIgnoreCase) == true)
            {
                sideBySideStart = r;
                break;
            }
            if (tab.StopAt is { } stopAt && firstCell?.StartsWith(stopAt, StringComparison.OrdinalIgnoreCase) == true)
                break;

            if (TryParseTabRow(sheet, r, config, tab, columns, sides, rosters, stints, ref currentTeam) is { } player)
            {
                player.Origin = ArchiveOrigin.Row(sourceId, sheet, r);
                player.TeamOrigin = RosterTeamCell(player, sheet, r, tab, columns, rosters, rosterCells, currentTeam);
                players.Add(player);
            }
        }

        if (tab.PerGame && sideBySideStart >= 0)
        {
            // A finals player keeps the team the tab or a roster has them on; the other side's header names a team by
            // whatever short name it was written with
            var teams = new Dictionary<string, string>(rosters, StringComparer.OrdinalIgnoreCase);
            foreach (var p in players.Where(p => p.TeamName is not null))
                teams[HistoricalKeys.Normalize(p.Gamertag)] = p.TeamName!;
            players.AddRange(SideBySideGamePlayers(sourceId, sheet, sideBySideStart, teams));
        }

        return tab.PerGame ? AggregatePerGame(players) : players;
    }

    private static ArchivePlayer? TryParseTabRow(SheetTable sheet, int r, HistoricalSourceConfig config, StatsTab tab, Dictionary<int, (string Key, string Header)> columns,
        bool sides, Dictionary<string, string> rosters, Dictionary<string, int> stints, ref string? currentTeam)
    {
        var row = sheet.Rows[r];
        if (row.All(string.IsNullOrWhiteSpace))
        {
            currentTeam = null;
            return null;
        }
        var (rawGamertag, teamName) = NameCells(sheet, r, tab, columns);
        // In a tab whose Team column names teams, a row that played no game and whose Team cell is a number is outside the
        // table: a game side of a host (FL21's) or a bracket's seed beside a team under the stats (SML20's)
        if (string.IsNullOrWhiteSpace(rawGamertag) || IsTotalsLabel(rawGamertag) || IsRepeatingHeader(rawGamertag, teamName)
            || (!sides && ArchiveCells.Number(teamName) is not null && !PlayedAGame(row, columns)))
        {
            currentTeam = null;
            return null;
        }
        if (tab.TeamSectionRows && FindKnownTeam(config, rosters.Values, rawGamertag) is { } sectionTeam)
        {
            currentTeam = tab.CarryTeam ? sectionTeam : null;
            return null;
        }
        var (gamertag, tradeNote, roleNote) = ArchiveCells.Gamertag(rawGamertag);
        if (gamertag.Length == 0)
        {
            currentTeam = null;
            return null;
        }
        if (tab.PerGame && !HasAnyGameStat(row, columns))
        {
            // A row that didn't play still names the team of the rows below it
            ResolveRowTeam(config, teamName, sides, tab.CarryTeam, gamertag, rosters, ref currentTeam);
            return null;
        }

        var team = ResolveRowTeam(config, teamName, sides, tab.CarryTeam, gamertag, rosters, ref currentTeam);
        var stint = stints.GetValueOrDefault(gamertag) + 1;
        stints[gamertag] = stint;
        return Player(row, columns, gamertag, team, tradeNote, roleNote, stint, lossesAreGamesNotWon: tab.LossesAreGamesNotWon);
    }

    private static string? FindKnownTeam(HistoricalSourceConfig config, IEnumerable<string> knownTeams, string raw)
    {
        var candidate = config.TeamName(raw.Trim()).Trim();
        if (candidate.Length == 0 || HistoricalKeys.IsExcludedTeamName(candidate))
            return null;
        return knownTeams.FirstOrDefault(t => string.Equals(t.Trim(), candidate, StringComparison.OrdinalIgnoreCase));
    }

    private static string? ResolveRowTeam(HistoricalSourceConfig config, string? teamName, bool sides, bool carryTeam, string gamertag,
        Dictionary<string, string> rosters, ref string? currentTeam)
    {
        var mapped = string.IsNullOrWhiteSpace(teamName) ? null : config.TeamName(teamName.Trim());
        var explicitTeam = sides || HistoricalKeys.IsExcludedTeamName(mapped) ? null : mapped?.Trim();
        if (carryTeam)
        {
            // A block's Team column occasionally holds a W-L record note beside one player ("8-2"): keep the carried team.
            if (!string.IsNullOrWhiteSpace(teamName) && HistoricalKeys.IsExcludedTeamName(mapped))
                currentTeam = null;
            else if (explicitTeam is not null && RecordCell().IsMatch(explicitTeam))
                explicitTeam = null;
            else if (!string.IsNullOrWhiteSpace(explicitTeam))
                currentTeam = explicitTeam;
            explicitTeam ??= currentTeam;
        }
        return explicitTeam ?? rosters.GetValueOrDefault(HistoricalKeys.Normalize(gamertag));
    }

    /// <summary>A row's games played are more than none.</summary>
    private static bool PlayedAGame(string[] row, Dictionary<int, (string Key, string Header)> columns)
        => columns.Any(c => c.Value.Key == "gamesPlayed" && ArchiveCells.Number(row.ElementAtOrDefault(c.Key)) > 0);

    private static bool HasAnyGameStat(string[] row, Dictionary<int, (string Key, string Header)> columns)
    {
        foreach (var (c, column) in columns)
        {
            if (c < row.Length && column.Key is not ("gamertag" or "teamName" or "gamesPlayed") && ArchiveCells.Number(row[c]) is not null)
                return true;
        }
        return false;
    }

    private sealed record SideBySideBlock(int NameCol, bool Won, string Opponent, Dictionary<int, (string Key, string Header)> Cols);

    private static List<ArchivePlayer> SideBySideGamePlayers(string sourceId, SheetTable sheet, int startRow, Dictionary<string, string> teams)
    {
        var r = startRow + 1;
        while (r < sheet.Rows.Count && ParseSideBySideHeader(sheet.Rows[r]).Count == 0)
            r++;

        var teamSections = ReadSideBySideSections(sheet, ref r);
        var originOf = ArchiveOrigin.RowOf(sourceId, sheet);
        var result = new List<ArchivePlayer>();
        for (var s = 0; s < teamSections.Count; s++)
        {
            var inferredTeam = InferOpposingTeamName(teamSections, s);
            var (headers, rows) = teamSections[s];
            foreach (var hdr in headers)
                AddSideBySideBlockPlayers(hdr, rows, inferredTeam, teams, result, originOf);
        }
        return result;
    }

    private static List<(List<SideBySideBlock> Headers, List<string[]> Rows)> ReadSideBySideSections(SheetTable sheet, ref int r)
    {
        var sections = new List<(List<SideBySideBlock> Headers, List<string[]> Rows)>();
        while (r < sheet.Rows.Count)
        {
            var hdrs = ParseSideBySideHeader(sheet.Rows[r]);
            if (hdrs.Count == 0)
                break;
            r++;
            sections.Add((hdrs, ReadSideBySideSectionRows(sheet, hdrs, ref r)));
        }
        return sections;
    }

    private static List<string[]> ReadSideBySideSectionRows(SheetTable sheet, List<SideBySideBlock> hdrs, ref int r)
    {
        var rows = new List<string[]>();
        while (r < sheet.Rows.Count)
        {
            var row = sheet.Rows[r];
            if (ParseSideBySideHeader(row).Count > 0)
                break;
            if (row.All(string.IsNullOrWhiteSpace))
            {
                r++;
                continue;
            }
            if (hdrs.All(h => h.NameCol >= row.Length || string.IsNullOrWhiteSpace(row[h.NameCol])))
                break;
            rows.Add(row);
            r++;
        }
        return rows;
    }

    private static string? InferOpposingTeamName(List<(List<SideBySideBlock> Headers, List<string[]> Rows)> sections, int index)
    {
        if (sections.Count != 2)
            return null;
        return sections[1 - index].Headers
            .Select(h => h.Opponent)
            .Where(o => !string.IsNullOrWhiteSpace(o))
            .OrderByDescending(o => o.Length)
            .FirstOrDefault();
    }

    private static void AddSideBySideBlockPlayers(SideBySideBlock hdr, List<string[]> rows, string? inferredTeam,
        Dictionary<string, string> teams, List<ArchivePlayer> result, Func<string[], ArchiveOrigin> originOf)
    {
        foreach (var row in rows)
        {
            if (hdr.NameCol >= row.Length || string.IsNullOrWhiteSpace(row[hdr.NameCol]) || !HasAnyGameStat(row, hdr.Cols))
                continue;
            var rawName = row[hdr.NameCol];
            if (IsTotalsLabel(rawName) || IsRepeatingHeader(rawName, null))
                continue;
            var (gamertag, tradeNote, roleNote) = ArchiveCells.Gamertag(rawName);
            if (gamertag.Length == 0)
                continue;
            var team = teams.GetValueOrDefault(HistoricalKeys.Normalize(gamertag)) ?? inferredTeam;
            var player = Player(row, hdr.Cols, gamertag, team, tradeNote, roleNote, 1);
            var line = WithGameOutcome(player, hdr.Won);
            line.Origin = originOf(row);
            result.Add(line);
        }
    }

    private static ArchivePlayer WithGameOutcome(ArchivePlayer player, bool won) => new()
    {
        Gamertag = player.Gamertag,
        TeamName = player.TeamName,
        TradeNote = player.TradeNote,
        RoleNote = player.RoleNote,
        StintIndex = 1,
        GamesPlayed = 1,
        Wins = won ? 1 : 0,
        Losses = won ? 0 : 1,
        Goals = player.Goals,
        Kills = player.Kills,
        Deaths = player.Deaths,
        Assists = player.Assists,
        CarrierKills = player.CarrierKills,
        AverageLifeSeconds = player.AverageLifeSeconds,
        TotalSecondsPlayed = player.TotalSecondsPlayed,
        Sprees = player.Sprees,
        MultiKills = player.MultiKills,
        Exterminations = player.Exterminations,
        Betrayals = player.Betrayals,
        HammerKills = player.HammerKills,
        SwordKills = player.SwordKills,
        BallKills = player.BallKills,
        Punches = player.Punches,
        Score = player.Score,
        DamageDealt = player.DamageDealt,
        DamageTaken = player.DamageTaken,
    };

    private static List<SideBySideBlock> ParseSideBySideHeader(string[] row)
    {
        var starts = new List<(int Col, bool Won, string Opponent)>();
        for (var c = 0; c < row.Length; c++)
        {
            var match = SideBySideTeamHeader().Match(row[c].Trim());
            if (match.Success)
                starts.Add((c, match.Groups[1].Value.Equals("W", StringComparison.OrdinalIgnoreCase), match.Groups[2].Value.Trim()));
        }
        if (starts.Count == 0)
            return [];

        var result = new List<SideBySideBlock>();
        for (var i = 0; i < starts.Count; i++)
        {
            var end = i + 1 < starts.Count ? starts[i + 1].Col : row.Length;
            var cols = ColumnsOfRange(row, starts[i].Col + 1, end);
            if (cols.Count > 0)
                result.Add(new SideBySideBlock(starts[i].Col, starts[i].Won, starts[i].Opponent, cols));
        }
        return result;
    }

    /// <summary>The stats the columns from <paramref name="startCol"/> up to <paramref name="endCol"/> of a header hold, by
    /// column index.</summary>
    private static Dictionary<int, (string Key, string Header)> ColumnsOfRange(IReadOnlyList<string> row, int startCol, int endCol)
    {
        var cols = new Dictionary<int, (string Key, string Header)>();
        for (var c = startCol; c < endCol; c++)
        {
            var text = row[c].Trim();
            // A pivot table's column is its stat's ("SUM of Games Played"), and a database's header has underscores
            var lower = Whitespace().Replace(text.ToLowerInvariant().Replace('_', ' '), " ");
            if (Columns.TryGetValue(lower.StartsWith("sum of ") ? lower[7..].Trim() : lower, out var key))
                cols[c] = (key, text);
        }
        return cols;
    }

    private static List<ArchivePlayer> AggregatePerGame(List<ArchivePlayer> gameRows)
    {
        static decimal? SumOpt(IEnumerable<decimal?> values)
        {
            var list = values.OfType<decimal>().ToList();
            return list.Count == 0 ? null : list.Sum();
        }

        var stints = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var aggregated = new List<ArchivePlayer>();
        foreach (var group in gameRows.GroupBy(p => (Key: HistoricalKeys.Normalize(p.Gamertag), Team: (p.TeamName ?? "").ToLowerInvariant())))
        {
            var first = group.First();
            var stint = stints.GetValueOrDefault(group.Key.Key) + 1;
            stints[group.Key.Key] = stint;
            var games = group.Count();
            var wins = group.Sum(p => p.Wins ?? 0);
            var losses = group.Sum(p => p.Losses ?? 0);
            var kills = group.Sum(p => p.Kills ?? 0);
            var deaths = group.Sum(p => p.Deaths ?? 0);
            var kdRatio = deaths > 0 ? Math.Round(kills / deaths, 3, MidpointRounding.AwayFromZero) : (decimal?)null;
            aggregated.Add(new ArchivePlayer
            {
                Gamertag = first.Gamertag,
                TeamName = first.TeamName,
                TradeNote = first.TradeNote,
                RoleNote = first.RoleNote,
                StintIndex = stint,
                // Its first game's row, with every game's text
                Origin = ArchiveOrigin.Of(group.Select(p => p.Origin)),
                TeamOrigin = first.TeamOrigin,
                GamesPlayed = games,
                Wins = wins,
                Losses = losses,
                WinPercent = Math.Round(wins * 100m / games, 2, MidpointRounding.AwayFromZero),
                Goals = group.Sum(p => p.Goals ?? 0),
                Kills = kills,
                Deaths = deaths,
                Assists = group.Sum(p => p.Assists ?? 0),
                KdRatio = kdRatio,
                KdSpread = kills - deaths,
                CarrierKills = group.Sum(p => p.CarrierKills ?? 0),
                TotalSecondsPlayed = SumOpt(group.Select(p => p.TotalSecondsPlayed)),
                Sprees = group.Sum(p => p.Sprees ?? 0),
                MultiKills = group.Sum(p => p.MultiKills ?? 0),
                Exterminations = group.Sum(p => p.Exterminations ?? 0),
                Betrayals = group.Sum(p => p.Betrayals ?? 0),
                HammerKills = SumOpt(group.Select(p => p.HammerKills)),
                SwordKills = SumOpt(group.Select(p => p.SwordKills)),
                BallKills = SumOpt(group.Select(p => p.BallKills)),
                Punches = SumOpt(group.Select(p => p.Punches)),
                Score = SumOpt(group.Select(p => p.Score)),
                DamageDealt = SumOpt(group.Select(p => p.DamageDealt)),
                DamageTaken = SumOpt(group.Select(p => p.DamageTaken)),
            });
        }
        return aggregated;
    }

    [GeneratedRegex(@"^(W|L)\s+vs\s+(.+?)\s*\(", RegexOptions.IgnoreCase)]
    private static partial Regex SideBySideTeamHeader();

    /// <summary>The roster cell a row's team came from: when its own team cell names none (blank, a side, a label), the tab didn't
    /// carry it down from a row above (<paramref name="carried"/>, a CarryTeam tab), and the roster's team is the one it took.</summary>
    private static ArchiveOrigin? RosterTeamCell(ArchivePlayer player, SheetTable sheet, int r, StatsTab tab, Dictionary<int, (string Key, string Header)> columns,
        Dictionary<string, string> rosters, Dictionary<string, ArchiveOrigin> rosterCells, string? carried)
    {
        var key = HistoricalKeys.Normalize(player.Gamertag);
        if (player.TeamName is null || (tab.CarryTeam && player.TeamName == carried) || !rosterCells.TryGetValue(key, out var cell) || rosters.GetValueOrDefault(key) != player.TeamName)
            return null;
        var (_, rowTeam) = NameCells(sheet, r, tab, columns);
        return string.IsNullOrWhiteSpace(rowTeam) || HistoricalKeys.IsExcludedTeamName(rowTeam) || ArchiveCells.Number(rowTeam) is not null ? cell : null;
    }

    /// <summary>A row's gamertag and team cells: the headed columns', else where the config says (a column without a header,
    /// its first cell blank).</summary>
    private static (string? Gamertag, string? TeamName) NameCells(SheetTable sheet, int r, StatsTab tab, Dictionary<int, (string Key, string Header)> columns)
    {
        var row = sheet.Rows[r];
        string? rawGamertag = null, teamName = null;
        foreach (var (c, column) in columns)
        {
            if (c >= row.Length)
                continue;
            if (column.Key == "gamertag")
                rawGamertag = row[c];
            else if (column.Key == "teamName")
                teamName = row[c];
        }
        if (string.IsNullOrEmpty(rawGamertag) && tab.PlayerColumn is int playerColumn)
            rawGamertag = sheet.Cell(r, playerColumn);
        if (string.IsNullOrWhiteSpace(teamName) && tab.TeamColumn is int teamColumn)
            teamName = sheet.Cell(r, teamColumn);
        return (rawGamertag, teamName);
    }

    /// <summary>The stats a header's columns hold, by column index (a later column of the same stat wins, as the archive's
    /// compiler read them).</summary>
    internal static Dictionary<int, (string Key, string Header)> ColumnsOf(IReadOnlyList<string> header) => ColumnsOfRange(header, 0, header.Count);

    /// <summary>A player's line from a row of the stat columns.</summary>
    internal static ArchivePlayer Player(string[] row, Dictionary<int, (string Key, string Header)> columns, string gamertag, string? teamName, string? tradeNote, string? roleNote, int stint, System.Text.Json.JsonElement? extendedMetrics = null, bool lossesAreGamesNotWon = false)
    {
        var values = new Dictionary<string, decimal?>();
        foreach (var (c, column) in columns)
        {
            if (c >= row.Length || row[c].Length == 0 || column.Key is "gamertag" or "teamName")
                continue;
            if (column.Key == "averageLifeSeconds")
                values[column.Key] = ArchiveCells.AverageLifeSeconds(row[c]);
            else if (column.Key == "totalSecondsPlayed")
                values[column.Key] = ArchiveCells.DurationSeconds(row[c], column.Header);
            else if (ArchiveCells.Number(row[c]) is decimal number)
                values[column.Key] = number;
        }
        // Counts default to 0, the rest to unknown, as the archive's compiler wrote them
        decimal? Count(string key) => values.GetValueOrDefault(key) ?? 0;
        decimal? Value(string key) => values.GetValueOrDefault(key);
        var kills = Count("kills");
        var deaths = Count("deaths");
        var kdRatio = Value("kdRatio") ?? (deaths > 0 ? Math.Round(kills!.Value / deaths!.Value, 3, MidpointRounding.AwayFromZero) : (decimal?)null);
        var games = Count("gamesPlayed");
        // A total, or the average per game times the games
        decimal? Total(string key, string average)
            => Value(key) ?? (Value(average) is decimal perGame && games > 0 ? Math.Round(perGame * games.Value, MidpointRounding.AwayFromZero) : null);
        // A tab that says a game not won is lost (DJBluePDX's: games and wins, no losses column): otherwise games not won may be ties
        var losses = !lossesAreGamesNotWon || Value("gamesPlayed") is not { } played || Value("wins") is not { } wins
            ? Count("losses")
            : Math.Max(played - wins, 0);
        return new ArchivePlayer
        {
            Gamertag = gamertag,
            TeamName = teamName,
            TradeNote = tradeNote,
            RoleNote = roleNote,
            StintIndex = stint,
            GamesPlayed = games,
            Wins = Count("wins"),
            Losses = losses,
            WinPercent = Value("winPercent"),
            Goals = Count("goals"),
            Kills = kills,
            Deaths = deaths,
            Assists = Count("assists"),
            KdRatio = kdRatio,
            KdSpread = Value("kdSpread") ?? kills - deaths,
            CarrierKills = Count("carrierKills"),
            AverageLifeSeconds = Value("averageLifeSeconds"),
            TotalSecondsPlayed = Value("totalSecondsPlayed"),
            Sprees = Count("sprees"),
            MultiKills = Count("multiKills"),
            Exterminations = Count("exterminations"),
            Betrayals = Count("betrayals"),
            HammerKills = Value("hammerKills"),
            SwordKills = Value("swordKills"),
            BallKills = Value("ballKills"),
            Punches = Value("punches"),
            Score = Total("score", "averageScore"),
            DamageDealt = Total("damageDealt", "averageDamageDealt"),
            DamageTaken = Total("damageTaken", "averageDamageTaken"),
            ExtendedMetrics = WithExtendedStats(extendedMetrics, values),
        };
    }

    /// <summary>The line's extended metrics: a table's (<see cref="StatsTable.Extended"/>) and the stats with no column of
    /// their own (<see cref="ExtendedKeys"/>).</summary>
    private static System.Text.Json.JsonElement? WithExtendedStats(System.Text.Json.JsonElement? extendedMetrics, Dictionary<string, decimal?> values)
    {
        var metrics = ExtendedKeys.Where(k => values.GetValueOrDefault(k) is not null).ToDictionary(k => k, k => (object)values[k]!.Value);
        if (metrics.Count == 0)
            return extendedMetrics;
        if (extendedMetrics is { ValueKind: System.Text.Json.JsonValueKind.Object } table)
            foreach (var metric in table.EnumerateObject())
                metrics.TryAdd(metric.Name, metric.Value);
        return System.Text.Json.JsonSerializer.SerializeToElement(metrics);
    }

    /// <summary>A TimeStamp cell: the stats tool's "Tue Oct 18 08:01:46 2022" (UTC), or a date the sheet shows; null for
    /// anything else or a year no Grifball season was played in.</summary>
    public static DateTime? PlayedAt(string? cell)
    {
        var text = string.Join(' ', (cell ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (text.Length == 0)
            return null;
        var styles = System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal;
        DateTime at;
        if (!DateTime.TryParseExact(text, "ddd MMM d HH:mm:ss yyyy", System.Globalization.CultureInfo.InvariantCulture, styles, out at)
            && !DateTime.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, styles, out at))
            return null;
        return at.Year is >= 2007 and <= 2100 ? DateTime.SpecifyKind(at, DateTimeKind.Utc) : null;
    }

    /// <summary>Whether a cell is a summary label ("Total", "Totals:", "Team Total", "Grand Total", "League Totals", "League Totals per minute", "League Average:", "Average", "Subtotal", "Team Stats", "Total Kills", or a "Total Stats ..." banner) rather than a player whose gamertag merely contains one of those words.</summary>
    public static bool IsTotalsLabel(string? value)
        => !string.IsNullOrWhiteSpace(value)
        && (SummaryKey().IsMatch(ArchiveCells.HeaderKey(value).TrimEnd(':')) || TotalStatsBanner().IsMatch(value));

    /// <summary>Whether a cell names a player: not blank and not a summary label.</summary>
    public static bool IsPlayerTag(string? value) => !string.IsNullOrWhiteSpace(value) && !IsTotalsLabel(value);

    [GeneratedRegex(@"^(?:(?:grand|sub|team|league)?(?:total|average)s?(?:kills|deaths|games|stats|perminute|pergame)?|teamstats)(?:\([^)]*\))?$")]
    private static partial Regex SummaryKey();

    [GeneratedRegex(@"^\s*total\s+stats\b", RegexOptions.IgnoreCase)]
    private static partial Regex TotalStatsBanner();

    [GeneratedRegex(@"^\d+\s*-\s*\d+$")]
    private static partial Regex RecordCell();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    internal static bool IsRepeatingHeader(string rawGamertag, string? teamName)
    {
        var cleanTag = rawGamertag.Trim();
        var isTagHeader = cleanTag.Equals("Player", StringComparison.OrdinalIgnoreCase)
            || cleanTag.Equals("Gamertag", StringComparison.OrdinalIgnoreCase)
            || cleanTag.Equals("Players", StringComparison.OrdinalIgnoreCase)
            || cleanTag.Equals("Pro Players", StringComparison.OrdinalIgnoreCase)
            || cleanTag.Equals("Team/Player", StringComparison.OrdinalIgnoreCase)
            || cleanTag.Equals("Name", StringComparison.OrdinalIgnoreCase)
            || cleanTag.Equals("Player Name", StringComparison.OrdinalIgnoreCase);
        return isTagHeader && (string.IsNullOrWhiteSpace(teamName) || HistoricalKeys.IsExcludedTeamName(teamName));
    }
}
