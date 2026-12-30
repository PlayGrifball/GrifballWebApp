using GrifballWebApp.Application.Database;
using GrifballWebApp.Domain.Archive;
using GrifballWebApp.Domain.Halo;
using GrifballWebApp.Domain.LateLeague;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Polly;
using GrifballWebApp.Application.HaloInfinite;
using GrifballWebApp.Application.Queries;
using GrifballWebApp.Application.Historical;
using Microsoft.Extensions.Logging;

namespace GrifballWebApp.Historical.Import;

public interface IHistoricalImportService
{
    /// <summary>
    /// Imports the historical archive into the app's own tables: its seasons, their teams and rosters, players' season
    /// stats and championships. Idempotent: a season is found again by its HistoricalSourceID
    /// ("{sourceWorkbook}/{sourceSheet}"), a team by its name in the season, a stat row by (SeasonID, UserID, StintIndex,
    /// IsPlayoffs) and a title by (SeasonID, Tier, UserID), so a re-run updates rows in place and adds none.
    /// Each season is one transaction. <paramref name="progress"/> hears what it is doing.
    /// </summary>
    Task<HistoricalImportReport> Import(HistoricalArchiveInput input, Func<HistoricalImportProgress, Task>? progress = null, CancellationToken ct = default);

    /// <summary>
    /// <see cref="Import"/>, as a dry run (each season's transaction rolled back: the report says what it would do), with a
    /// guardrail (a season that would remove too much is rolled back and listed for review instead), or for some seasons
    /// only. Each season's removals are in <see cref="HistoricalImportReport.SeasonRemovals"/>.
    /// </summary>
    Task<HistoricalImportReport> Run(HistoricalArchiveInput input, HistoricalImportRunOptions options, Func<HistoricalImportProgress, Task>? progress = null, CancellationToken ct = default);
}

public class HistoricalImportRunOptions
{
    /// <summary>Roll every season back: nothing changes, the report says what would. The players lists are left out.</summary>
    public bool DryRun { get; init; }
    /// <summary>Stop (roll back) a season that would remove more than this allows; null imports whatever it removes.</summary>
    public HistoricalGuardrailOptions? Guardrail { get; init; }
    /// <summary>Only the seasons with one of these keys (a season's HistoricalSourceID or any of its entries'); null is all.</summary>
    public IReadOnlySet<string>? Seasons { get; init; }
    /// <summary>The job that runs it, kept on the provenance it writes (HistoricalProvenance).</summary>
    public int? JobID { get; init; }
}

/// <summary>When an automatic import stops a season for review (HistoricalImport:Guardrail).</summary>
public class HistoricalGuardrailOptions
{
    /// <summary>More than this share of the season's stat rows, teams or awards removed.</summary>
    public decimal MaxRemovedFraction { get; set; } = 0.2m;
    /// <summary>Any championship (a title or a title's player) removed.</summary>
    public bool StopOnAnyChampionshipRemoved { get; set; } = true;

    public bool Exceeded(HistoricalSeasonRemoval removal)
        => TooMany(removal.StatsRemoved, removal.StatsBefore) || TooMany(removal.TeamsRemoved, removal.TeamsBefore)
           || (StopOnAnyChampionshipRemoved ? removal.TitlesRemoved > 0 : TooMany(removal.TitlesRemoved, removal.TitlesBefore))
           || TooMany(removal.LadderRemoved, removal.LadderBefore)
           || TooMany(removal.AwardsRemoved, removal.AwardsBefore)
           || TooMany(removal.MatchesRemoved, removal.MatchesBefore);

    private bool TooMany(int removed, int before) => removed > 0 && before > 0 && (decimal)removed / before > MaxRemovedFraction;
}

/// <summary>What importing a season removes of what it had: stat rows, teams, titles (championship rows).</summary>
public class HistoricalSeasonRemoval
{
    public required string SeasonKey { get; set; }
    public string? SeasonName { get; set; }
    public int StatsBefore { get; set; }
    public int StatsRemoved { get; set; }
    public int TeamsBefore { get; set; }
    public int TeamsRemoved { get; set; }
    public int TitlesBefore { get; set; }
    public int TitlesRemoved { get; set; }
    /// <summary>A Late League season's ladder rows (MatchmakingLadderRank), measured apart from its stat rows.</summary>
    public int LadderBefore { get; set; }
    public int LadderRemoved { get; set; }
    /// <summary>The season's awards (SeasonAward rows): not kept on a review, which has the other counts.</summary>
    public int AwardsBefore { get; set; }
    public int AwardsRemoved { get; set; }
    /// <summary>The season's scheduled matches (SeasonMatch rows): measured only when a whole season goes, the one removal that takes its schedule.</summary>
    public int MatchesBefore { get; set; }
    public int MatchesRemoved { get; set; }
    /// <summary>Rolled back by the guardrail: left as it was until a sysadmin approves it.</summary>
    public bool Stopped { get; set; }

    public bool RemovesAnything => StatsRemoved > 0 || TeamsRemoved > 0 || TitlesRemoved > 0 || AwardsRemoved > 0 || LadderRemoved > 0 || MatchesRemoved > 0;

    // What it removes of what it had; its awards and ladder rows only when it had any
    public string Summary => $"{StatsRemoved} of {StatsBefore} stat rows, {TeamsRemoved} of {TeamsBefore} teams, {TitlesRemoved} of {TitlesBefore} titles"
        + (AwardsBefore > 0 ? $", {AwardsRemoved} of {AwardsBefore} awards" : "")
        + (LadderBefore > 0 ? $", {LadderRemoved} of {LadderBefore} ladder rows" : "")
        + (MatchesBefore > 0 ? $", {MatchesRemoved} of {MatchesBefore} matches" : "");
}

public record HistoricalImportProgress(string Stage, int SeasonsDone, int SeasonsTotal);

public class HistoricalImportOptions
{
    /// <summary>Attempts at pulling one match (a failed call, after the Halo client's own retries of 429 and 5xx).</summary>
    public int MatchPullAttempts { get; set; } = 3;
    /// <summary>The first wait between attempts, doubled after each.</summary>
    public TimeSpan MatchPullBackoff { get; set; } = TimeSpan.FromSeconds(5);
    /// <summary>A recorded game of the same two teams as a Waypoint game no further from it than this is that game (the
    /// Waypoint one is kept).</summary>
    public TimeSpan RecordedGameWaypointWindow { get; set; } = TimeSpan.FromMinutes(30);
}

public class HistoricalImportReport
{
    public int SeasonsCreated { get; set; }
    public int SeasonsUpdated { get; set; }
    /// <summary>Seasons removed for another: titles-only ones whose titles are another season's now, and ones a merged season of several sheets replaces.</summary>
    public int SeasonsRetired { get; set; }
    /// <summary>Matchmaking seasons (Late League) created and updated.</summary>
    public int MatchmakingSeasonsCreated { get; set; }
    public int MatchmakingSeasonsUpdated { get; set; }
    public int TeamsCreated { get; set; }
    /// <summary>Rows of earlier imports this one didn't bring back, removed: teams (renamed or gone), stored totals, titles.</summary>
    public int TeamsRemoved { get; set; }
    public int StatsRemoved { get; set; }
    public int ChampionshipsRemoved { get; set; }
    public int StatsInserted { get; set; }
    public int StatsUpdated { get; set; }
    /// <summary>Late League ladder rows (a player's place on a matchmaking season's ladder) added, updated and removed (no longer
    /// on the ladder).</summary>
    public int LadderRanksInserted { get; set; }
    public int LadderRanksUpdated { get; set; }
    public int LadderRanksRemoved { get; set; }
    /// <summary>Season matches made from Waypoint games, and the games linked to them.</summary>
    public int SeasonMatchesCreated { get; set; }
    public int GamesLinked { get; set; }
    public int SeasonMatchesRemoved { get; set; }
    /// <summary>Recorded (non-Waypoint) games added or updated; skipped as a Waypoint game's duplicate (by match ID, or the
    /// same two teams within <see cref="HistoricalImportOptions.RecordedGameWaypointWindow"/>, details in the warnings); and
    /// removed (no longer in the archive, or now a duplicate).</summary>
    public int RecordedGamesImported { get; set; }
    public int RecordedGamesSkippedAsWaypoint { get; set; }
    public int RecordedGamesRemoved { get; set; }
    /// <summary>Manual rows not imported, or removed, because the player has Waypoint stats for that phase of the season.</summary>
    public int ManualReplacedByWaypoint { get; set; }
    public int ChampionshipsInserted { get; set; }
    public int ChampionshipsUpdated { get; set; }
    /// <summary>Season awards added, changed and removed (the archive no longer gives them, or their team went).</summary>
    public int AwardsInserted { get; set; }
    public int AwardsUpdated { get; set; }
    public int AwardsRemoved { get; set; }
    public int DummyUsersCreated { get; set; }
    public int WaypointMatchesPulled { get; set; }
    /// <summary>Roster matches suggested for a sysadmin to decide (GamertagClaims).</summary>
    public int SuggestionsCreated { get; set; }
    /// <summary>Players lists: Discord IDs linked to placeholders, placeholders merged into the user with that Discord ID,
    /// Discord matches left for a sysadmin (GamertagClaims), and regions filled in.</summary>
    public int DiscordLinked { get; set; }
    public int DiscordMerged { get; set; }
    public int DiscordClaimsCreated { get; set; }
    public int RegionsSet { get; set; }
    /// <summary>Waypoint matches that are not in the database (could not be pulled, or not found), by season and phase:
    /// that phase kept its Manual stats.</summary>
    public List<string> MissingMatches { get; set; } = [];
    /// <summary>Why something was left out, one line each.</summary>
    public List<string> Skipped { get; set; } = [];
    /// <summary>What was imported but deserves a look, e.g. a sheet row of a Waypoint season no account matched.</summary>
    public List<string> Warnings { get; set; } = [];
    /// <summary>Seasons whose transaction failed and was rolled back.</summary>
    public List<string> Errors { get; set; } = [];
    /// <summary>Seasons this run removes (or would remove, a dry run) rows from, and those the guardrail stopped.</summary>
    public List<HistoricalSeasonRemoval> SeasonRemovals { get; set; } = [];
    /// <summary>A refresh of the sources: those whose content changed, those that failed (and why), how many were unchanged,
    /// and the import it queued.</summary>
    public List<string> SourcesChanged { get; set; } = [];
    public List<string> SourcesFailed { get; set; } = [];
    public int SourcesUnchanged { get; set; }
    public int? ImportJobID { get; set; }
}

/// <inheritdoc/>
public partial class HistoricalImportService : IHistoricalImportService
{
    /// <summary>The league the champions record is of.</summary>
    private const string ChampionsLeagueSlug = "agla";
    /// <summary>A season's year when nothing dates it (its games, its name, its source): the first AGLA season (the Original
    /// 8 tournament) was in 2008.</summary>
    private const int FallbackYear = 2008;
    /// <summary>The champions record's workbook (catalog ID), when the file doesn't name it.</summary>
    private const string DefaultChampionsSourceId = "history-agla-champions";

    private readonly IApplicationDbContext _context;
    private readonly IDataPullService _dataPullService;
    private readonly HistoricalImportOptions _options;
    private readonly ILogger<HistoricalImportService> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly GamertagMatching _matching;
    private readonly GrifballWebApp.Application.Profile.IUserMergeService _merges;
    // #548: every game the import brings in or updates is checked the same way a manual game or a Halo pull is
    private readonly GrifballWebApp.Application.StatFlags.StatFlagService _statFlags;
    /// <summary>The run's provenance: where each row it makes or reads came from. Each <see cref="Run"/> starts its own.</summary>
    private HistoricalProvenanceLog _provenance;
    private DryRunState _rolledBack = new();

    public HistoricalImportService(IApplicationDbContext context, IDataPullService dataPullService, IOptions<HistoricalImportOptions> options, ILogger<HistoricalImportService> logger, GamertagMatching matching, TimeProvider timeProvider,
        GrifballWebApp.Application.Profile.IUserMergeService merges, GrifballWebApp.Application.StatFlags.StatFlagService? statFlags = null)
    {
        _context = context;
        _dataPullService = dataPullService;
        _options = options.Value;
        _logger = logger;
        _matching = matching;
        _timeProvider = timeProvider;
        _merges = merges;
        _statFlags = statFlags ?? new GrifballWebApp.Application.StatFlags.StatFlagService(context, timeProvider);
        _provenance = new HistoricalProvenanceLog(context, timeProvider);
    }

    /// <summary>A season to import: its archive entries (regular season and playoffs), titles and Waypoint matches.</summary>
    private sealed class SeasonGroup
    {
        public string SourceId { get; set; } = "";
        public string? SourceUrl { get; set; }
        /// <summary>The workbook of the entry that keys the season.</summary>
        public string? PrimaryWorkbook { get; set; }
        /// <summary>Every spreadsheet that fed the season (its entries, recorded games, titles), the primary first.</summary>
        public List<SeasonSourceLink> Sources { get; } = [];
        public required string SeasonName { get; init; }
        /// <summary>The season's league; null for Late League, which is matchmaking, not a season (<see cref="IsMatchmaking"/>).</summary>
        public required League? League { get; init; }
        /// <summary>Imported as a matchmaking season (<see cref="MatchmakingSeason"/>): Late League.</summary>
        public bool IsMatchmaking => League is null;
        public GameVersion? GameVersion { get; set; }
        public string? Division { get; set; }
        public List<ArchiveSeason> Entries { get; } = [];
        /// <summary>Each entry's game: a stat row's game is its entry's (the season's is its regular season's).</summary>
        public Dictionary<ArchiveSeason, GameVersion> EntryGames { get; } = new(ReferenceEqualityComparer.Instance);
        public List<ArchiveChampionship> Championships { get; } = [];
        public WaypointSeasonMatches? Waypoint { get; set; }
        /// <summary>The cell each Waypoint match was listed in, by match ID: <see cref="WaypointOrigins"/>, made once.</summary>
        public Dictionary<Guid, ArchiveOrigin>? WaypointCells { get; set; }
        /// <summary>The season's recorded games; null when the archive has none for it (its games are then left as they are).</summary>
        public List<RecordedGameInput>? RecordedGames { get; set; }
        /// <summary>The season's forfeits; null when the archive has none for it (its forfeited matches are then left as they are).</summary>
        public List<ArchiveForfeitInput>? Forfeits { get; set; }
        /// <summary>The season's scheduled matches with no result; null when the archive has none for it (its unplayed matches
        /// are then left as they are).</summary>
        public List<ArchiveScheduledMatchInput>? ScheduledMatches { get; set; }
        public SeasonFormat Format { get; set; } = SeasonFormat.LeagueSeason;
    }

    private sealed record SheetPlayer(int UserId, string Gamertag, string? TeamName, ArchiveOrigin? Origin = null);

    /// <summary>A season's teams (by name, unique in a season) and who played for each, gathered while importing.</summary>
    private sealed class SeasonTeams
    {
        public Dictionary<string, Team> ByName { get; } = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>Each team's players, from the sheets and the titles: its roster.</summary>
        public HashSet<(int TeamID, int UserID)> Players { get; } = [];
        /// <summary>The records that put each player on each team's roster, and how.</summary>
        public Dictionary<(int TeamID, int UserID), List<(ArchiveOrigin Origin, string Why)>> PlayerOrigins { get; } = [];
        /// <summary>The captain (user) of each team a title names one for.</summary>
        public Dictionary<int, int> Captains { get; } = [];
        /// <summary>Each team's captain's place in the draft order, from its draft board.</summary>
        public Dictionary<int, int> CaptainOrders { get; } = [];
        /// <summary>Each team's draft picks by user, from its draft board.</summary>
        public Dictionary<int, Dictionary<int, ArchivedPick>> Picks { get; } = [];

        /// <summary>The team the schedule puts each player on (<see cref="AssignScheduleTeams"/>), by Xbox user, by
        /// account once resolved, and by gamertag: for players whose sheets name no team.</summary>
        public Dictionary<long, string> ScheduleByXbox { get; } = [];
        public Dictionary<int, string> ScheduleByUser { get; } = [];
        public Dictionary<string, string> ScheduleByGamertag { get; } = [];
        /// <summary>The schedule's teams of players the sheets and titles name none for: the teams it adds.</summary>
        public HashSet<string> ScheduleNames { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Team? Find(string? name) => HistoricalKeys.IsExcludedTeamName(name) ? null : ByName.GetValueOrDefault(CleanTeamName(name!));

        /// <summary>The player's team: the sheet's, or the schedule's when the sheet names none (or only a placeholder
        /// such as 'Subs', <see cref="HistoricalKeys.IsExcludedTeamName"/>).</summary>
        public string? TeamOf(string? sheetTeam, long? xuid, int? userId, string gamertag)
        {
            if (!HistoricalKeys.IsExcludedTeamName(sheetTeam))
                return sheetTeam;
            if (xuid is long x && ScheduleByXbox.TryGetValue(x, out var byXbox))
                return byXbox;
            if (userId is int u && ScheduleByUser.TryGetValue(u, out var byUser))
                return byUser;
            return ScheduleByGamertag.GetValueOrDefault(HistoricalKeys.Normalize(gamertag));
        }

        /// <summary>Puts the player on the named team's roster, as <paramref name="origin"/> says (<paramref name="why"/>); returns
        /// the team's ID, null when no team is named.</summary>
        public int? Join(string? teamName, int userId, ArchiveOrigin? origin = null, string? why = null)
        {
            var team = Find(teamName);
            if (team is null)
                return null;
            Players.Add((team.TeamID, userId));
            if (origin is not null)
            {
                if (!PlayerOrigins.TryGetValue((team.TeamID, userId), out var origins))
                    PlayerOrigins[(team.TeamID, userId)] = origins = [];
                origins.Add((origin, why ?? $"On {team.TeamName}"));
            }
            return team.TeamID;
        }
    }

    /// <summary>A team name as the import stores it: whitespace cleaned like a gamertag, cut to the column's length.</summary>
    private static string CleanTeamName(string name)
    {
        var clean = HistoricalKeys.CleanGamertag(name);
        return clean.Length > Team.TeamNameColumnLength ? clean[..Team.TeamNameColumnLength] : clean;
    }

    public Task<HistoricalImportReport> Import(HistoricalArchiveInput input, Func<HistoricalImportProgress, Task>? progress = null, CancellationToken ct = default)
        => Run(input, new HistoricalImportRunOptions(), progress, ct);

    public async Task<HistoricalImportReport> Run(HistoricalArchiveInput input, HistoricalImportRunOptions options, Func<HistoricalImportProgress, Task>? progress = null, CancellationToken ct = default)
    {
        progress ??= _ => Task.CompletedTask;
        var report = new HistoricalImportReport();
        _provenance = new HistoricalProvenanceLog(_context, _timeProvider, options.JobID, input.SnapshotIDs);
        _rolledBack = new DryRunState();
        var leagues = await _context.Leagues.ToListAsync(ct);
        var gameVersions = await _context.GameVersions.ToListAsync(ct);
        var urls = (input.Catalog?.Sources ?? []).Where(s => !string.IsNullOrWhiteSpace(s.Url))
            .GroupBy(s => s.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Url!.Trim(), StringComparer.OrdinalIgnoreCase);

        var groups = GroupEntries(input, leagues, gameVersions, report);
        KeySeasons(groups, urls, report);

        // The champions records' names for seasons they name otherwise, of whichever league the catalog files them under:
        // under the season's own league (a GGL or EUGBL champions table names its own), and under the AGLA record's,
        // whose champions carry no league and name seasons of other leagues too (IGL's Summer League 2025 (Classic Pro))
        var titlesAs = new Dictionary<string, SeasonGroup>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in groups.Values)
        {
            var leagueSlugs = new[] { group.League?.Slug ?? ChampionsLeagueSlug, ChampionsLeagueSlug }.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var titles in group.Entries.Select(e => e.Titles).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
                foreach (var leagueSlug in leagueSlugs)
                    titlesAs.TryAdd(HistoricalKeys.FallbackSeasonSourceId(leagueSlug, titles.Trim()), group);
        }
        await GroupChampionships(input.Championships, groups, titlesAs, leagues, gameVersions, report, ct);
        // Every season the archive has now, before a partial run narrows it: a titles-only season not among them is left over
        var archiveSeasons = groups.Values.Select(g => g.SourceId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var everyKey = groups.Values.SelectMany(AllKeys).ToHashSet(StringComparer.OrdinalIgnoreCase);

        AssignGames(input, groups, report);
        GatherSources(groups, input.Catalog, ChampionsWorkbook(input.Championships));
        // Only the seasons asked for (the ones whose sources changed), with all of their parts
        NarrowTo(options, groups, archiveSeasons);

        // Matches come from the Halo Infinite API before any season's transaction: no network call holds one open.
        await PullWaypointMatches(groups.Values, report, progress, groups.Count, ct);

        var championsPrefixes = ChampionsPrefixes(input.Championships);
        // Before the merged season: it takes the name a leftover has, and a season name is unique in its league
        foreach (var key in await RetireSupersededSeasons(groups, archiveSeasons, report, options, ct))
        {
            Warn(report, $"{groups[key].SeasonName}: not imported this run, a leftover season of one of its sheets stays (see above)");
            groups.Remove(key);
        }
        var done = await ImportSeasons(groups, gameVersions, championsPrefixes, report, options, progress, ct);
        await RetireRenamedSeasons(archiveSeasons, everyKey, report, options, ct);
        if (input.Championships is { Champions.Count: > 0 } champions)
            await RetireLeftoverTitleSeasons(champions, archiveSeasons, leagues, report, options, ct);
        // After the seasons: their placeholders are who the players lists' Discord IDs and regions go to
        if (input.Players is { Count: > 0 } && !options.DryRun)
        {
            await progress(new HistoricalImportProgress("Importing players lists", done, groups.Count));
            await ImportPlayers(input.Players, report, ct);
        }
        await progress(new HistoricalImportProgress("Done", done, groups.Count));

        LogImported(_logger, report.SeasonsCreated, report.SeasonsUpdated, report.StatsInserted, report.StatsUpdated, report.DummyUsersCreated, report.Skipped.Count, report.Errors.Count);
        return report;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Historical import: {SeasonsCreated} seasons created, {SeasonsUpdated} updated, {StatsInserted} stats added, {StatsUpdated} updated, {DummyUsersCreated} placeholder users, {Skipped} skipped, {Errors} failed")]
    private static partial void LogImported(ILogger logger, int seasonsCreated, int seasonsUpdated, int statsInserted, int statsUpdated, int dummyUsersCreated, int skipped, int errors);

    /// <summary>A season's entries (regular season, playoffs) share its league and name: grouped by them.</summary>
    private Dictionary<string, SeasonGroup> GroupEntries(HistoricalArchiveInput input, List<League> leagues, List<GameVersion> gameVersions, HistoricalImportReport report)
    {
        var groups = new Dictionary<string, SeasonGroup>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in input.Seasons.Seasons)
        {
            // Late League is matchmaking: a matchmaking season, in no league
            var lateLeague = HistoricalKeys.IsLateLeague(entry.League, entry.Format, entry.SeasonName);
            var league = lateLeague ? null : FindLeague(leagues, entry.League);
            if (league is null && !lateLeague)
            {
                Skip(report, $"Season {entry.SeasonName}: unknown league '{entry.League}'");
                continue;
            }
            var gameVersion = gameVersions.FirstOrDefault(g => string.Equals(g.Slug, entry.GameVersion, StringComparison.OrdinalIgnoreCase));
            if (gameVersion is null)
            {
                Skip(report, $"Season {entry.SeasonName}: unknown game version '{entry.GameVersion}'");
                continue;
            }
            var nameKey = HistoricalKeys.FallbackSeasonSourceId(league?.Slug ?? HistoricalKeys.LateLeague, entry.SeasonName);
            if (!groups.TryGetValue(nameKey, out var group))
            {
                group = new SeasonGroup { SeasonName = entry.SeasonName.Trim(), League = league, GameVersion = gameVersion, Division = entry.Division };
                groups.Add(nameKey, group);
            }
            group.Entries.Add(entry);
            group.EntryGames[entry] = gameVersion;
        }
        return groups;
    }

    /// <summary>
    /// A season is keyed by the workbook and sheet of its regular season (its first entry otherwise), so a name
    /// corrected in the archive still finds it.
    /// </summary>
    private void KeySeasons(Dictionary<string, SeasonGroup> groups, Dictionary<string, string> urls, HistoricalImportReport report)
    {
        foreach (var (nameKey, group) in groups)
        {
            var primary = group.Entries.FirstOrDefault(e => !e.IsPlayoffs && e.Players.Count > 0)
                ?? group.Entries.FirstOrDefault(e => !e.IsPlayoffs)
                ?? group.Entries[0];
            group.SourceId = EntrySourceId(primary) ?? nameKey;
            if (EntrySourceId(primary) is null)
                Warn(report, $"Season {group.SeasonName}: no source workbook and sheet, keyed {nameKey}");
            group.PrimaryWorkbook = primary.SourceWorkbook;
            if (primary.SourceWorkbook is not null)
                group.SourceUrl = urls.GetValueOrDefault(primary.SourceWorkbook.Trim());
            // The season's game and division are its regular season's; entries that say otherwise are reported
            group.GameVersion = group.EntryGames[primary];
            group.Division = primary.Division;
            group.Format = HistoricalKeys.Format(group.Entries.Select(e => e.Format).FirstOrDefault(f => !string.IsNullOrWhiteSpace(f)), group.League?.Slug ?? HistoricalKeys.LateLeague, primary.SourceWorkbook, group.SeasonName);
            if (group.EntryGames.Values.Select(g => g.GameVesionID).Distinct().Count() > 1)
                Warn(report, $"Season {group.SeasonName}: its entries are of more than one game ({string.Join(", ", group.EntryGames.Values.Select(g => g.Slug).Distinct())}); the season is {group.GameVersion.Slug}, each stat row its entry's");
            if (group.Entries.Select(e => e.Division?.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1)
                Warn(report, $"Season {group.SeasonName}: its entries are of more than one division; the season is {group.Division ?? "undivided"}");
        }
    }

    /// <summary>Each season's source spreadsheets: its primary workbook, then the other workbooks its entries, recorded games
    /// and titles came from, each with the catalog's title.</summary>
    private static void GatherSources(Dictionary<string, SeasonGroup> groups, ArchiveCatalog? catalog, string defaultChampionsWorkbook)
    {
        var byId = (catalog?.Sources ?? []).Where(s => !string.IsNullOrWhiteSpace(s.Url))
            .GroupBy(s => s.Id.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        foreach (var group in groups.Values)
        {
            var workbooks = new[] { group.PrimaryWorkbook }
                .Concat(group.Entries.Select(e => e.SourceWorkbook))
                .Concat(group.Entries.Select(e => e.Bracket?.SourceId))
                .Concat((group.RecordedGames ?? []).Select(g => g.SourceKey.IndexOf('/') is var i and > 0 ? g.SourceKey[..i] : null))
                .Concat(group.Championships.Select(c => ChampionshipWorkbook(c, defaultChampionsWorkbook)));
            foreach (var id in workbooks.Where(w => !string.IsNullOrWhiteSpace(w)).Select(w => w!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase))
                if (byId.TryGetValue(id, out var source))
                    group.Sources.Add(new SeasonSourceLink(source.Url!, string.IsNullOrWhiteSpace(source.Title) ? id : source.Title.Trim()));
        }
    }

    /// <summary>The Waypoint matches and recorded games to their seasons: keyed by any of a season's entries.</summary>
    private void AssignGames(HistoricalArchiveInput input, Dictionary<string, SeasonGroup> groups, HistoricalImportReport report)
    {
        var bySourceId = new Dictionary<string, SeasonGroup>(StringComparer.OrdinalIgnoreCase);
        // A key a season owns is its own before any other season lists it as a sheet it replaced
        foreach (var group in groups.Values)
        {
            foreach (var id in OwnKeys(group))
                bySourceId.TryAdd(id, group);
        }
        foreach (var group in groups.Values)
        {
            foreach (var id in ReplacedSheets(group))
                bySourceId.TryAdd(id, group);
        }
        foreach (var (sourceId, matches) in input.WaypointMatches ?? [])
        {
            if (bySourceId.TryGetValue(sourceId, out var group) && group.IsMatchmaking)
                Skip(report, $"Waypoint matches for {sourceId}: a Late League season's games are its recorded games (the queue's matches come from the bot)");
            else if (group is not null && group.GameVersion?.Slug == "infinite")
                group.Waypoint = matches;
            else
                Skip(report, $"Waypoint matches for {sourceId}: no Halo Infinite season with that key in the archive");
        }
        foreach (var game in input.RecordedGames ?? [])
        {
            if (bySourceId.TryGetValue(game.SeasonSourceId.Trim(), out var group))
                (group.RecordedGames ??= []).Add(game);
            else
                Skip(report, $"Recorded game {game.SourceKey}: no season with the key {game.SeasonSourceId} in the archive");
        }
        AssignForfeits(input, bySourceId, report);
        AssignScheduledMatches(input, bySourceId, report);
    }

    /// <summary>The scheduled matches to their seasons (never a matchmaking one: it has no teams); a season a schedule covers
    /// has none when the archive lists none for it.</summary>
    private void AssignScheduledMatches(HistoricalArchiveInput input, Dictionary<string, SeasonGroup> bySourceId, HistoricalImportReport report)
    {
        foreach (var key in input.ScheduledSeasons ?? [])
            if (bySourceId.TryGetValue(key.Trim(), out var covered) && !covered.IsMatchmaking)
                covered.ScheduledMatches ??= [];
        foreach (var match in input.ScheduledMatches ?? [])
        {
            if (bySourceId.TryGetValue(match.SeasonSourceId.Trim(), out var group) && !group.IsMatchmaking)
                (group.ScheduledMatches ??= []).Add(match);
            else
                Skip(report, $"Scheduled match {match.SourceKey}: no season with the key {match.SeasonSourceId} in the archive");
        }
    }

    /// <summary>The forfeits to their seasons (never a matchmaking one: it has no teams).</summary>
    private void AssignForfeits(HistoricalArchiveInput input, Dictionary<string, SeasonGroup> bySourceId, HistoricalImportReport report)
    {
        foreach (var forfeit in input.Forfeits ?? [])
        {
            if (bySourceId.TryGetValue(forfeit.SeasonSourceId.Trim(), out var group) && !group.IsMatchmaking)
                (group.Forfeits ??= []).Add(forfeit);
            else
                Skip(report, $"Forfeit {forfeit.SourceKey}: no season with the key {forfeit.SeasonSourceId} in the archive");
        }
    }

    /// <summary>A partial run: only the seasons asked for (by any of their entries' keys).</summary>
    private static void NarrowTo(HistoricalImportRunOptions options, Dictionary<string, SeasonGroup> groups, HashSet<string> archiveSeasons)
    {
        if (options.Seasons is not { } only)
            return;
        foreach (var (key, group) in groups.ToList())
        {
            if (!AllKeys(group).Any(id => only.Contains(id) && (string.Equals(id, group.SourceId, StringComparison.OrdinalIgnoreCase) || !archiveSeasons.Contains(id))))
                groups.Remove(key);
        }
    }

    private static League? FindLeague(List<League> leagues, string? league)
        => string.IsNullOrWhiteSpace(league)
            ? null
            : leagues.FirstOrDefault(l => string.Equals(l.LeagueName, league.Trim(), StringComparison.OrdinalIgnoreCase)
                || string.Equals(l.Slug, league.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Each season in its own transaction (a matchmaking one as such).</summary>
    /// <returns>How many were imported.</returns>
    private async Task<int> ImportSeasons(Dictionary<string, SeasonGroup> groups, List<GameVersion> gameVersions, IReadOnlyList<string> championsPrefixes, HistoricalImportReport report, HistoricalImportRunOptions options, Func<HistoricalImportProgress, Task> progress, CancellationToken ct)
    {
        var done = 0;
        foreach (var group in groups.Values)
        {
            ct.ThrowIfCancellationRequested();
            await progress(new HistoricalImportProgress($"Importing {group.SeasonName}", done, groups.Count));
            if (group.IsMatchmaking)
                await ImportMatchmakingSeason(group, gameVersions, report, options, ct);
            else
                await ImportSeason(group, gameVersions, championsPrefixes, report, options, ct);
            done++;
        }
        return done;
    }

    /// <summary>The keys a season owns: its own and its entries'.</summary>
    private static IEnumerable<string> OwnKeys(SeasonGroup group)
        => group.Entries.Select(EntrySourceId).OfType<string>().Prepend(group.SourceId);

    /// <summary>The sheets its entries replace (an archive file may leave the list null).</summary>
    private static IEnumerable<string> ReplacedSheets(SeasonGroup group)
        => group.Entries.SelectMany(e => e.AlsoFromSheets ?? []);

    /// <summary>Every sheet key a season goes by.</summary>
    private static IEnumerable<string> AllKeys(SeasonGroup group)
        => OwnKeys(group).Concat(ReplacedSheets(group));

    /// <summary>"{sourceWorkbook}/{sourceSheet}", or the archive's own key; null when the entry names neither.</summary>
    private static string? EntrySourceId(ArchiveSeason entry)
        => entry.HistoricalSourceId
            ?? (string.IsNullOrWhiteSpace(entry.SourceWorkbook) || string.IsNullOrWhiteSpace(entry.SourceSheet)
                ? null
                : HistoricalKeys.SeasonSourceId(entry.SourceWorkbook, entry.SourceSheet));

    /// <summary>
    /// Each title goes to its season: "{season} ({tier})" or "{season}" among the archive's seasons of its league (or
    /// historical seasons already imported), or the season the catalog says holds it (<see cref="ArchiveSeason.Titles"/>). A
    /// title whose season the archive has no stats for gets a historical season of its own, keyed
    /// "{champions workbook}/{season}" and named as the record names it, so no title is lost.
    /// </summary>
    private async Task GroupChampionships(ChampionsArchive? championships, Dictionary<string, SeasonGroup> groups, Dictionary<string, SeasonGroup> titlesAs, List<League> leagues, List<GameVersion> gameVersions, HistoricalImportReport report, CancellationToken ct)
    {
        if (championships is null || championships.Champions.Count == 0)
            return;
        var defaultLeague = leagues.Single(l => l.Slug == ChampionsLeagueSlug);
        var defaultWorkbook = ChampionsWorkbook(championships);
        var leagueIds = championships.Champions
            .Select(c => (FindLeague(leagues, c.League) ?? defaultLeague).LeagueID)
            .Distinct()
            .ToList();
        var imported = await _context.Seasons.Where(Season.ImportedFromArchive).Where(s => leagueIds.Contains(s.LeagueID))
            .Select(s => new ImportedTitleSeason(s.LeagueID, s.HistoricalSourceID, s.SeasonName)).ToListAsync(ct);

        foreach (var championship in championships.Champions)
        {
            var league = ChampionshipLeague(championship, leagues, defaultLeague, report);
            if (league is null)
                continue;
            var workbook = ChampionshipWorkbook(championship, defaultWorkbook);
            var names = new[] { $"{championship.Season} ({championship.Tier})", championship.Season };
            var nameKeys = names.Select(n => HistoricalKeys.FallbackSeasonSourceId(league.Slug, n)).ToArray();
            var group = GameSeasonKeys(championship, league.Slug).Concat(nameKeys).Select(k => groups.GetValueOrDefault(k) ?? titlesAs.GetValueOrDefault(k)).FirstOrDefault(g => g is not null);
            if (group is null)
            {
                var sourceId = HistoricalKeys.SeasonSourceId(workbook, championship.Season);
                var disambiguatedId = HistoricalKeys.SeasonSourceId(workbook, $"{league.Slug}/{championship.Season}");
                var existing = ExistingTitleSeason(imported, league.LeagueID, sourceId, disambiguatedId, names);
                if (existing is null && !championship.Roster.Any(r => !string.IsNullOrWhiteSpace(r)))
                {
                    Skip(report, $"{championship.Season} {championship.Tier} champions: no roster players and no matching season");
                    continue;
                }
                if (IsTitleSourceIdShared(championships, championship, groups, workbook, defaultWorkbook, sourceId))
                    sourceId = disambiguatedId;
                var slug = HistoricalKeys.GameVersionSlug(championship.Game);
                group = new SeasonGroup
                {
                    SourceId = existing?.HistoricalSourceID ?? sourceId,
                    SourceUrl = championship.SourceUrl ?? championships.SourceUrl,
                    SeasonName = existing?.SeasonName ?? championship.Season.Trim(),
                    League = league,
                    GameVersion = gameVersions.FirstOrDefault(g => g.Slug == slug),
                };
                groups.Add(nameKeys[1], group);
            }
            group.Championships.Add(championship);
        }
    }

    /// <summary>A season played in two games ("Fall League 2015" in Halo 3 and Halo 4) is two seasons named with their game: the keys of those names.</summary>
    private static IEnumerable<string> GameSeasonKeys(ArchiveChampionship championship, string leagueSlug)
    {
        if (string.IsNullOrWhiteSpace(championship.Game))
            return [];
        var game = championship.Game.Trim();
        if (game.StartsWith("MCC ", StringComparison.OrdinalIgnoreCase))
            game = game[4..];
        return new[] { $"{championship.Season} {game} ({championship.Tier})", $"{championship.Season} {game}" }
            .Select(n => HistoricalKeys.FallbackSeasonSourceId(leagueSlug, n));
    }

    /// <summary>A season of the titles' leagues already imported from the archive: its league, key and name.</summary>
    private sealed record ImportedTitleSeason(int LeagueID, string HistoricalSourceID, string SeasonName);

    /// <summary>The title's league (the champions record's when it names none); null, skipped, for Late League or a league not found.</summary>
    private League? ChampionshipLeague(ArchiveChampionship championship, List<League> leagues, League defaultLeague, HistoricalImportReport report)
    {
        // Late League is matchmaking: it never crowns a champion, so a title the record gives it makes no season
        if (HistoricalKeys.IsLateLeague(championship.League, null, championship.Season))
        {
            Skip(report, $"{championship.Season} {championship.Tier} champions: Late League is matchmaking and has no champion");
            return null;
        }
        var league = string.IsNullOrWhiteSpace(championship.League) ? defaultLeague : FindLeague(leagues, championship.League);
        if (league is null)
            Skip(report, $"{championship.Season} {championship.Tier} champions: unknown league '{championship.League}'");
        return league;
    }

    /// <summary>The workbook that supplied the title, else the champions record's.</summary>
    private static string ChampionshipWorkbook(ArchiveChampionship championship, string defaultWorkbook)
        => string.IsNullOrWhiteSpace(championship.SourceId) ? defaultWorkbook : championship.SourceId.Trim();

    /// <summary>The imported season of its league a title-only season would be: by its key (plain or naming the league), else by name.</summary>
    private static ImportedTitleSeason? ExistingTitleSeason(List<ImportedTitleSeason> imported, int leagueId, string sourceId, string disambiguatedId, string[] names)
        => imported.FirstOrDefault(s => s.LeagueID == leagueId
                && (string.Equals(s.HistoricalSourceID, sourceId, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(s.HistoricalSourceID, disambiguatedId, StringComparison.OrdinalIgnoreCase)))
            ?? names.Select(n => imported.FirstOrDefault(s => s.LeagueID == leagueId && string.Equals(s.SeasonName, n.Trim(), StringComparison.OrdinalIgnoreCase))).FirstOrDefault(s => s is not null);

    /// <summary>A title-only season's key is another's too: a season has it already, or another league's title of the same
    /// season from the same workbook would; the key then names the league.</summary>
    private static bool IsTitleSourceIdShared(ChampionsArchive championships, ArchiveChampionship championship, Dictionary<string, SeasonGroup> groups, string workbook, string defaultWorkbook, string sourceId)
        => groups.Values.Any(g => string.Equals(g.SourceId, sourceId, StringComparison.OrdinalIgnoreCase))
            || championships.Champions.Any(other => !ReferenceEquals(other, championship)
                && string.Equals(ChampionshipWorkbook(other, defaultWorkbook), workbook, StringComparison.OrdinalIgnoreCase)
                && string.Equals(other.Season.Trim(), championship.Season.Trim(), StringComparison.OrdinalIgnoreCase)
                && !string.Equals(other.League?.Trim(), championship.League?.Trim(), StringComparison.OrdinalIgnoreCase));

    private static string ChampionsWorkbook(ChampionsArchive? championships)
        => string.IsNullOrWhiteSpace(championships?.SourceId) ? DefaultChampionsSourceId : championships.SourceId.Trim();

    private static List<string> ChampionsPrefixes(ChampionsArchive? championships)
        => (championships?.Champions ?? [])
            .Select(c => c.SourceId?.Trim())
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id!)
            .Append(ChampionsWorkbook(championships))
            .Append(DefaultChampionsSourceId)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(w => w + "/")
            .ToList();

    /// <summary>
    /// A titles-only season the champions record made ("{champions workbook}/{season}") that no archive season is now:
    /// its titles went to a season with stats (a tiered one, or one a later source brought). It goes with its teams,
    /// rosters and titles, under the guardrail like any season's removals, unless anything else points at it (stats,
    /// season matches, signups, VODs, recorded games, claims): then it stays and the report says why. A partial run only
    /// retires the seasons it was asked for, since the rest of the archive isn't in front of it.
    /// </summary>
    private async Task RetireLeftoverTitleSeasons(ChampionsArchive championships, HashSet<string> archiveSeasons, List<League> leagues, HistoricalImportReport report, HistoricalImportRunOptions options, CancellationToken ct)
    {
        var defaultLeague = leagues.Single(l => l.Slug == ChampionsLeagueSlug);
        var leagueIds = championships.Champions
            .Select(c => (FindLeague(leagues, c.League) ?? defaultLeague).LeagueID)
            .Append(defaultLeague.LeagueID)
            .Distinct()
            .ToList();
        var prefixes = ChampionsPrefixes(championships);
        var leftover = (await _context.Seasons.AsNoTracking()
                .Where(Season.ImportedFromArchive).Where(s => leagueIds.Contains(s.LeagueID))
                .Select(s => new { s.SeasonID, s.HistoricalSourceID, s.SeasonName })
                .ToListAsync(ct))
            .Where(s => prefixes.Any(p => s.HistoricalSourceID.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
            .Where(s => !archiveSeasons.Contains(s.HistoricalSourceID))
            .Where(s => options.Seasons is not { } only || only.Contains(s.HistoricalSourceID))
            // A dry run's rolled back: a placeholder its season adopted, or one retired already
            .Where(s => !_rolledBack.Took(s.SeasonID))
            .ToList();

        foreach (var season in leftover)
            await RetireSeason(new SeasonRetirement(season.SeasonID, season.HistoricalSourceID, season.SeasonName, "its titles are another season's now", []), async removal =>
            {
                await RemoveTitlesOnlySeason(season.SeasonID, removal, ct);
                return new HistoricalImportReport { TeamsRemoved = removal.TeamsRemoved };
            }, report, options, ct);
    }

    /// <summary>What else points at a season: anything keeps a titles-only season from being retired.</summary>
    private async Task<List<string>> UsesOf(int seasonID, CancellationToken ct)
    {
        (string What, Func<Task<bool>> Any)[] uses =
        [
            ("stats", () => _context.PlayerSeasonStats.AnyAsync(x => x.SeasonID == seasonID, ct)),
            ("season matches", () => _context.SeasonMatches.AnyAsync(x => x.SeasonID == seasonID, ct)),
            ("signups", () => _context.SeasonSignups.AnyAsync(x => x.SeasonID == seasonID, ct)),
            ("availability", () => _context.Seasons.Timeslots().AnyAsync(x => x.SeasonID == seasonID, ct)),
            ("VODs", () => _context.Vods.AnyAsync(x => x.SeasonID == seasonID, ct)),
            ("recorded games", () => _context.RecordedGames.AnyAsync(x => x.SeasonID == seasonID, ct)),
            ("claims", () => _context.GamertagClaims.AnyAsync(x => x.SeasonID == seasonID, ct)),
            // What staff gave by hand is never the import's to remove
            ("awards given by staff", () => _context.Seasons.Awards().AnyAsync(x => x.SeasonID == seasonID && x.GivenByStaff, ct)),
            ("rules", () => _context.SeasonRules.AnyAsync(x => x.SeasonID == seasonID, ct)),
        ];
        var used = new List<string>();
        foreach (var (what, any) in uses)
        {
            if (await any())
                used.Add(what);
        }
        return used;
    }

    /// <summary>A leftover titles-only season's teams (their captains first), its titles and itself, saved.</summary>
    private async Task RemoveTitlesOnlySeason(int seasonID, HistoricalSeasonRemoval removal, CancellationToken ct)
    {
        var teams = await _context.Teams.WithRoster().Where(t => t.SeasonID == seasonID).ToListAsync(ct);
        // Its titles go with it (loaded, so they are deleted before the teams they name)
        var retired = await _context.Seasons.WithChampionships().SingleAsync(s => s.SeasonID == seasonID, ct);
        var titles = retired.PlayerChampionships.Count;
        (removal.TeamsBefore, removal.TeamsRemoved) = (teams.Count, teams.Count);
        (removal.TitlesBefore, removal.TitlesRemoved) = (titles, titles);
        // A team's captain is one of its players: cleared before the rosters go (with their teams)
        foreach (var team in teams)
            team.ClearCaptain();
        await _context.SaveChangesAsync(ct);
        retired.RemoveArchivedTitlesOf(teams.Select(t => t.TeamID).ToList());
        // Each team gone says so: its players' profiles hear of it
        foreach (var team in teams)
            team.Disband();
        _context.Teams.RemoveRange(teams);
        _context.Seasons.Remove(retired);
        await _context.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Pulls the Waypoint matches not in the database yet through the data pull service. The Halo client retries 429s
    /// and 5xx itself (its Polly policy, honoring Retry-After); a call that still fails is tried again here with
    /// exponential backoff. A match the API doesn't return is missing, which its season's import reports.
    /// </summary>
    private async Task PullWaypointMatches(IEnumerable<SeasonGroup> groups, HistoricalImportReport report, Func<HistoricalImportProgress, Task> progress, int seasons, CancellationToken ct)
    {
        var ids = groups.Where(g => g.Waypoint is not null)
            .SelectMany(g => WaypointIds(g, report).Keys)
            .Distinct()
            .ToList();
        if (ids.Count == 0)
            return;
        var have = await _context.Matches.Where(m => ids.Contains(m.MatchID)).Select(m => m.MatchID).ToListAsync(ct);
        var toPull = ids.Except(have).ToList();
        var retry = Policy.Handle<Exception>(ex => ex is not OperationCanceledException)
            .WaitAndRetryAsync(Math.Max(_options.MatchPullAttempts - 1, 0),
                attempt => TimeSpan.FromTicks(_options.MatchPullBackoff.Ticks * (1L << (attempt - 1))),
                async (ex, delay, attempt, _) =>
                {
                    _logger.LogWarning(ex, "Pulling a Waypoint match failed (attempt {Attempt}); trying again in {Delay}", attempt, delay);
                    // A heartbeat before each wait too, so a slow pull doesn't look like a stopped job
                    await progress(new HistoricalImportProgress($"Pulling Waypoint matches: retrying in {delay}", 0, seasons));
                });
        var pulled = 0;
        foreach (var id in toPull)
        {
            ct.ThrowIfCancellationRequested();
            // Each pull reports (the job's heartbeat): the longest gap is one call with the Halo client's retries
            await progress(new HistoricalImportProgress($"Pulling Waypoint matches {pulled}/{toPull.Count}", 0, seasons));
            pulled++;
            try
            {
                await retry.ExecuteAsync(_ => _dataPullService.GetAndSaveMatch(id), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Could not pull Waypoint match {MatchID}", id);
                Skip(report, $"Waypoint match {id}: could not be pulled ({ex.Message})");
                _context.ChangeTracker.Clear();
                continue;
            }
            // GetAndSaveMatch saves nothing for a match the API doesn't return
            if (await _context.Matches.AnyAsync(m => m.MatchID == id, ct))
                report.WaypointMatchesPulled++;
            else
                Skip(report, $"Waypoint match {id}: not found");
        }
    }

    /// <summary>The season's Waypoint match IDs, each with whether it is a playoff match.</summary>
    private Dictionary<Guid, bool> WaypointIds(SeasonGroup group, HistoricalImportReport? report)
    {
        var ids = new Dictionary<Guid, bool>();
        foreach (var (values, playoffs) in new[] { (group.Waypoint!.Regular, false), (group.Waypoint.Playoffs, true) })
        {
            foreach (var value in values)
            {
                var id = HistoricalKeys.MatchId(value);
                if (id is null)
                {
                    if (report is not null)
                        Skip(report, $"{group.SourceId}: '{value}' is not a match ID or Waypoint match URL");
                    continue;
                }
                ids[id.Value] = playoffs;
            }
        }
        return ids;
    }

    private async Task ImportSeason(SeasonGroup group, List<GameVersion> gameVersions, IReadOnlyList<string> championsPrefixes, HistoricalImportReport report, HistoricalImportRunOptions options, CancellationToken ct)
    {
        var counts = new HistoricalImportReport();
        var removal = await SeasonBefore(group, ct);
        // #548, third review: every stat-flag check this run needs, gathered as the season is built but never run
        // until after the commit below - run inside the transaction, a failing check (a Postgres 25P02, a SQL Server
        // deadlock victim) aborts the whole transaction outright, not only itself, taking the season down with it.
        var recordedGamesToCheck = new List<RecordedGame>();
        var seasonMatchIDsToCheck = new HashSet<int>();
        var committed = false;
        await using var transaction = await _context.Database.BeginTransactionAsync(ct);
        try
        {
            await TakeAwayRolledBackLeftovers(ct);
            var season = await UpsertSeason(group, championsPrefixes, counts, ct);
            if (season is null)
            {
                await transaction.RollbackAsync(ct);
                _provenance.Discard();
                report.Skipped.AddRange(counts.Skipped);
                return;
            }

            var resolver = new PlayerResolver(_context, season.SeasonID, season.SeasonStart, provenance: _provenance);
            // The season is reconciled with the archive: what this run doesn't bring back (a team renamed, a player taken
            // off the sheet or under a corrected gamertag, a tier's title gone, Waypoint games no longer listed) goes
            var teams = await UpsertTeams(group, season, counts, ct);
            await RemoveTeamsNoLongerThere(season, teams, counts, ct);
            // Before the games are gathered: a bracket drawn again lets go of its games, to be linked to the new one
            var bracket = await ImportBracket(group, season, teams, counts, ct);
            if (group.Waypoint is not null)
                await RemoveSeriesNoLongerListed(group, season, counts, ct);
            var waypoint = await ImportWaypointPlayers(group, season, resolver, teams, counts, ct);
            var kept = new HashSet<PlayerSeasonStat>(ReferenceEqualityComparer.Instance);
            var sheetPlayers = await ImportManualStats(group, season, waypoint.Users, resolver, teams, kept, counts, ct);
            await RemoveRowsNoLongerThere(season, kept, counts, ct);
            await ImportTeamRosters(group, resolver, teams, ct);
            var games = new List<ImportedGame>();
            if (group.Waypoint is not null)
            {
                await SuggestRosterMatches(group, season, teams, waypoint.Users, sheetPlayers, counts, ct);
                games.AddRange(await WaypointGames(group, teams, waypoint, counts, ct));
            }
            if (group.RecordedGames is not null)
                games.AddRange(await ImportRecordedGames(group, season, gameVersions, resolver, teams, games, counts, recordedGamesToCheck, seasonMatchIDsToCheck, ct));
            await LinkSeries(group, season, games, bracket, counts, seasonMatchIDsToCheck, ct);
            await ImportGamelessMatches(group, season, teams, counts, ct);
            var tiers = await ImportChampionships(group, season, gameVersions, resolver, teams, counts, ct);
            await RemoveTitlesNoLongerThere(season, tiers, counts, ct);
            await ImportAwards(group, season, resolver, teams, counts, ct);
            await SyncRosters(teams, ct);
            foreach (var gamertag in resolver.Ambiguous.Distinct(StringComparer.OrdinalIgnoreCase))
                Warn(counts, $"{group.SourceId}: {gamertag} is in more than one Xbox account's gamertag history for the season; left to its placeholder");

            await _context.SaveChangesAsync(ct);
            // Where each row came from, in the season's transaction: rolled back with it
            await _provenance.FlushAsync(ct);
            await NoteForDryRun(season, group.SourceId, options, ct);
            counts.DummyUsersCreated = resolver.DummiesCreated;
            (removal.StatsRemoved, removal.TeamsRemoved, removal.TitlesRemoved) = (counts.StatsRemoved, counts.TeamsRemoved, counts.ChampionshipsRemoved);
            removal.AwardsRemoved = counts.AwardsRemoved;
            removal.Stopped = !options.DryRun && options.Guardrail?.Exceeded(removal) == true;
            if (options.DryRun || removal.Stopped)
            {
                // Rolled back: nothing of it stays, and the tracked rows are ones that no longer exist
                await transaction.RollbackAsync(ct);
                _context.ChangeTracker.Clear();
                report.SeasonRemovals.Add(removal);
                if (removal.Stopped)
                {
                    Warn(report, $"{group.SourceId}: stopped for review, it would remove {removal.Summary}");
                    return;
                }
                Add(report, counts);
                return;
            }
            await transaction.CommitAsync(ct);
            committed = true;
            // The season is saved: nothing of it is needed again, so nothing of it stays tracked. Otherwise every season's rows
            // pile up for the rest of the run: an import of every archive season grew past 512Mi (OOM-killed), and each
            // SaveChanges scanned all of them, slower season after season
            _context.ChangeTracker.Clear();
            if (removal.RemovesAnything)
                report.SeasonRemovals.Add(removal);
            Add(report, counts);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            _provenance.Discard();
            _context.ChangeTracker.Clear();
            _logger.LogError(ex, "Historical import of {Season} failed and was rolled back", group.SourceId);
            report.Errors.Add($"{group.SourceId}: {ex.GetBaseException().Message}");
        }

        if (!committed)
            return; // nothing saved: nothing to check

        // #548, third review: every stat-flag check for this season, only now - the season already committed, so a
        // failure here (caught the same way StatFlagService's own SafelyAsync would, belt and suspenders: this call
        // is also made by the matchmaking import, HistoricalImportService.Matchmaking.cs, of its own StatFlagService
        // calls) never costs it.
        try
        {
            await _statFlags.CheckRecordedGamesAsync(recordedGamesToCheck, ct);
            await _statFlags.CheckSeriesGamesAsync(seasonMatchIDsToCheck, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Historical import of {Season}'s stat flag checks failed; its data is already committed", group.SourceId);
        }
    }

    /// <summary>What the season has before this run: what its removals are measured against.</summary>
    private async Task<HistoricalSeasonRemoval> SeasonBefore(SeasonGroup group, CancellationToken ct)
    {
        var removal = new HistoricalSeasonRemoval { SeasonKey = group.SourceId, SeasonName = group.SeasonName };
        var seasonId = await _context.Seasons.Where(s => s.HistoricalSourceID == group.SourceId).Select(s => (int?)s.SeasonID).FirstOrDefaultAsync(ct);
        if (seasonId is null)
            return removal;
        removal.StatsBefore = await _context.PlayerSeasonStats.CountAsync(s => s.SeasonID == seasonId, ct);
        removal.TeamsBefore = await _context.Teams.CountAsync(t => t.SeasonID == seasonId, ct);
        removal.TitlesBefore = await _context.Seasons.Championships().CountAsync(c => c.SeasonID == seasonId, ct);
        removal.AwardsBefore = await _context.Seasons.Awards().CountAsync(a => a.SeasonID == seasonId && !a.GivenByStaff, ct);
        return removal;
    }


    /// <summary>
    /// A season's start and end (UTC): the first and last day its games were played, from its recorded games, its Waypoint
    /// matches already pulled and its entries' sheet timestamps; without any, the whole year of its name, else of its
    /// source (the catalog's), else <see cref="FallbackYear"/>. Dates more than a year from the year its name gives are
    /// left out.
    /// </summary>
    private async Task<(DateTime Start, DateTime End, bool Dated)> SeasonDates(SeasonGroup group, CancellationToken ct)
    {
        var named = HistoricalKeys.Year(group.SeasonName);
        var dates = new List<DateTime>();
        dates.AddRange(group.Entries.SelectMany(e => new[] { e.FirstPlayedAt, e.LastPlayedAt }).OfType<DateTime>());
        dates.AddRange((group.RecordedGames ?? []).Select(g => g.PlayedAt).OfType<DateTime>());
        var matchIds = (group.Waypoint?.Regular ?? []).Concat(group.Waypoint?.Playoffs ?? [])
            .Select(HistoricalKeys.MatchId).OfType<Guid>().Distinct().ToList();
        if (matchIds.Count > 0)
            dates.AddRange((await _context.Matches.AsNoTracking().Where(m => matchIds.Contains(m.MatchID) && m.StartTime != null)
                .Select(m => m.StartTime).ToListAsync(ct)).OfType<DateTime>());
        if (named is int name)
            dates = dates.Where(d => Math.Abs(d.Year - name) <= 1).ToList();
        if (dates.Count > 0)
            return (DateTime.SpecifyKind(dates.Min().Date, DateTimeKind.Utc), DateTime.SpecifyKind(dates.Max().Date.AddDays(1).AddSeconds(-1), DateTimeKind.Utc), true);
        var year = named ?? group.Entries.Select(e => e.SourceYear).FirstOrDefault(y => y is not null) ?? FallbackYear;
        var start = new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        return (start, start.AddYears(1).AddSeconds(-1), false);
    }

    private async Task<Season?> UpsertSeason(SeasonGroup group, IReadOnlyList<string> championsPrefixes, HistoricalImportReport counts, CancellationToken ct)
    {
        // Only a season of a league comes here: Late League is a matchmaking season (ImportMatchmakingSeason)
        var league = group.League!;
        // With its titles and awards: the import records and removes them through the season
        var season = await _context.Seasons.WithChampionships().WithAwards().FirstOrDefaultAsync(s => s.HistoricalSourceID == group.SourceId, ct);
        if (season is null)
        {
            // A season of the same name the import made before is adopted: a title-only placeholder from the champions record,
            // or one from another tab of the same workbook (its config now reads a different tab)
            var workbook = group.SourceId[..(group.SourceId.IndexOf('/') + 1)];
            var candidates = await _context.Seasons.WithChampionships().WithAwards().Where(Season.ImportedFromArchive)
                .Where(s => s.LeagueID == league.LeagueID && s.SeasonName == group.SeasonName)
                .ToListAsync(ct);
            var existingPlaceholder = candidates.FirstOrDefault(s =>
                championsPrefixes.Any(p => s.HistoricalSourceID.StartsWith(p, StringComparison.OrdinalIgnoreCase))
                || (workbook.Length > 0 && s.HistoricalSourceID.StartsWith(workbook, StringComparison.OrdinalIgnoreCase)));

            if (existingPlaceholder is not null)
            {
                season = existingPlaceholder;
                season.AdoptArchiveSource(group.SourceId);
                counts.SeasonsUpdated++;
            }
            else
            {
                // A season of the app's own (or one imported under another key) with that name in the league
                var taken = await _context.Seasons.AnyAsync(s => s.LeagueID == league.LeagueID && s.SeasonName == group.SeasonName, ct);
                if (taken)
                {
                    Skip(counts, $"Season {group.SeasonName} ({league.LeagueName}): the league already has a season with that name that is not {group.SourceId}");
                    return null;
                }
                season = Season.Imported(group.SourceId, group.SeasonName, league.LeagueID, group.GameVersion?.GameVesionID, group.Division, group.SourceUrl, group.Format);
                _context.Seasons.Add(season);
                counts.SeasonsCreated++;
            }
        }
        else
        {
            counts.SeasonsUpdated++;
        }

        // The season's dates: when its games were played, as far as anything says (its recorded games, its Waypoint
        // matches, its sheets' TimeStamp columns); otherwise the year its name gives, or its source is filed under, spanned
        // whole. Dates far from the year its name gives are a sheet's mistake, not the season's. It ends by now at the
        // latest, so that this year's seasons are past ones too (the app tells current seasons by their dates).
        // Undated, a re-run keeps the end an earlier one gave, and it began and ended by now (Season.ScheduleArchived);
        // public since it began: it is a past season everyone can see
        var (start, end, dated) = await SeasonDates(group, ct);
        season.ScheduleArchived(start, end, dated, _timeProvider.GetUtcNow().UtcDateTime);
        season.UpdateArchived(group.SeasonName, league.LeagueID, group.GameVersion?.GameVesionID, group.Division, group.SourceUrl, group.Format);
        season.SetArchiveSources(group.Sources);
        NoteSeason(season, group);
        await _context.SaveChangesAsync(ct);
        return season;
    }

    /// <summary>
    /// The season's teams this run doesn't name (renamed or gone from the archive) go, with their rosters, titles and
    /// season matches; the stat rows and claims that pointed at them are left without a team until this run links them.
    /// </summary>
    private async Task RemoveTeamsNoLongerThere(Season season, SeasonTeams teams, HistoricalImportReport counts, CancellationToken ct)
    {
        var keep = teams.ByName.Values.Select(t => t.TeamID).ToList();
        var stale = await _context.Teams.WithRoster().Where(t => t.SeasonID == season.SeasonID && !keep.Contains(t.TeamID)).ToListAsync(ct);
        if (stale.Count == 0)
            return;
        var ids = stale.Select(t => t.TeamID).ToList();
        foreach (var row in await _context.PlayerSeasonStats.Where(s => s.TeamID != null && ids.Contains(s.TeamID.Value)).ToListAsync(ct))
            row.RemoveTeam();
        foreach (var claim in await _context.GamertagClaims.Where(c => c.TeamID != null && ids.Contains(c.TeamID.Value)).ToListAsync(ct))
            claim.RemoveTeam();
        foreach (var game in await _context.RecordedGames.Where(g => g.Teams.Any(t => t.TeamID != null && ids.Contains(t.TeamID.Value))).Include(g => g.Teams).ToListAsync(ct))
            game.UnlinkTeams(ids);
        season.RemoveArchivedTitlesOf(ids);
        counts.AwardsRemoved += season.RemoveArchivedAwardsOf(ids);
        var matchesGone = await _context.SeasonMatches
            .Where(m => (m.HomeTeamID != null && ids.Contains(m.HomeTeamID.Value)) || (m.AwayTeamID != null && ids.Contains(m.AwayTeamID.Value)))
            .Include(m => m.SeriesGames).Include(m => m.BracketMatch).ToListAsync(ct);
        var redrawn = await BracketSlotsFedBy(season.SeasonID, matchesGone, ct);
        // Each match and team gone says so: its page, and its players' profiles, hear of it; a slot only drawn again (its teams are
        // still there) is no match canceled
        foreach (var match in matchesGone)
            match.Cancel();
        _context.SeasonMatches.RemoveRange(matchesGone);
        _context.SeasonMatches.RemoveRange(redrawn);
        counts.SeasonMatchesRemoved += matchesGone.Count + redrawn.Count;
        // A team's captain is one of its players: cleared before the rosters go (with their teams)
        foreach (var team in stale)
            team.ClearCaptain();
        await _context.SaveChangesAsync(ct);
        foreach (var team in stale)
            team.Disband();
        _context.Teams.RemoveRange(stale);
        await _context.SaveChangesAsync(ct);
        counts.TeamsRemoved += stale.Count;
    }

    /// <summary>The bracket slots fed by a removed one (a side is the winner or loser of that slot) and the slots they feed in turn:
    /// the slots point at each other, so they go too, and the bracket is drawn again right after.</summary>
    private async Task<List<SeasonMatch>> BracketSlotsFedBy(int seasonID, List<SeasonMatch> matchesGone, CancellationToken ct)
    {
        var slots = await _context.SeasonMatches.Where(m => m.SeasonID == seasonID && m.BracketMatch != null)
            .Include(m => m.SeriesGames).Include(m => m.BracketMatch).ToListAsync(ct);
        var removed = matchesGone.Select(m => m.SeasonMatchID).ToHashSet();
        var gone = slots.Where(s => removed.Contains(s.SeasonMatchID)).Select(s => s.BracketMatch!.MatchBracketInfoID).ToHashSet();
        var fed = slots.Where(s => !removed.Contains(s.SeasonMatchID)).ToList();
        int before;
        List<SeasonMatch> redrawn = [];
        do
        {
            before = gone.Count;
            foreach (var slot in fed.Where(s => IsFedBy(s.BracketMatch!, gone)).ToList())
            {
                gone.Add(slot.BracketMatch!.MatchBracketInfoID);
                redrawn.Add(slot);
                fed.Remove(slot);
            }
        } while (gone.Count > before);
        return redrawn;
    }

    private static bool IsFedBy(MatchBracketInfo info, HashSet<int> gone)
        => new[] { info.HomeTeamPreviousMatchBracketInfoID, info.AwayTeamPreviousMatchBracketInfoID }.OfType<int>().Any(gone.Contains);

    /// <summary>The season's stored totals this run didn't write (a player taken off the sheet, a gamertag corrected to
    /// another player, a player whose games are the stats now) go.</summary>
    private async Task RemoveRowsNoLongerThere(Season season, HashSet<PlayerSeasonStat> kept, HistoricalImportReport counts, CancellationToken ct)
    {
        var stale = await _context.PlayerSeasonStats.Where(s => s.SeasonID == season.SeasonID).ToListAsync(ct);
        stale.RemoveAll(kept.Contains);
        _context.PlayerSeasonStats.RemoveRange(stale);
        await _context.SaveChangesAsync(ct);
        counts.StatsRemoved += stale.Count;
    }

    /// <summary>The titles of tiers the champions record no longer gives this season go (each tier's own roster is
    /// reconciled by Season.RecordArchivedChampions).</summary>
    private async Task RemoveTitlesNoLongerThere(Season season, HashSet<string> tiers, HistoricalImportReport counts, CancellationToken ct)
    {
        var removed = season.RemoveArchivedTitlesExcept(tiers);
        await _context.SaveChangesAsync(ct);
        counts.ChampionshipsRemoved += removed;
    }

    /// <summary>
    /// The season's teams: every team its sheets or titles name, and its schedule's for players they name none for
    /// (<see cref="AssignScheduleTeams"/>), found again by name. A team's record is the sheet's
    /// (its matches are not in the app): the regular-season record of its player who played the most games, the one with
    /// the most wins among those; a team only a title or the schedule names has none (its record is then its series').
    /// </summary>
    private async Task<SeasonTeams> UpsertTeams(SeasonGroup group, Season season, HistoricalImportReport counts, CancellationToken ct)
    {
        var teams = new SeasonTeams();
        await AssignScheduleTeams(group, teams, ct);
        var names = group.Entries.SelectMany(e => e.Players).Select(p => p.TeamName)
            .Concat(group.Entries.SelectMany(e => e.Teams).Select(t => (string?)t.TeamName))
            .Concat(group.Championships.Select(c => (string?)c.Team))
            .Concat(teams.ScheduleNames)
            .Where(n => !HistoricalKeys.IsExcludedTeamName(n))
            .Select(n => CleanTeamName(n!))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var existing = await _context.Teams.Where(t => t.SeasonID == season.SeasonID).ToListAsync(ct);
        var teamOrigins = TeamOrigins(group);
        foreach (var name in names)
        {
            var team = existing.FirstOrDefault(t => string.Equals(t.TeamName, name, StringComparison.OrdinalIgnoreCase));
            if (team is null)
            {
                team = Team.Imported(season.SeasonID, name);
                _context.Teams.Add(team);
                counts.TeamsCreated++;
            }
            // As the archive spells it now (CleanTeamName keeps it a name its column takes)
            team.Rename(name);
            if (ArchivedRecord(group, name) is var (wins, losses))
                team.RecordArchive(wins, losses);
            else
                team.ClearArchivedRecord();
            var (rank, finish) = ArchivedPlacing(group, name);
            team.RecordArchivedPlacing(rank, finish);
            teams.ByName[name] = team;
            foreach (var (origin, why) in teamOrigins[name])
                _provenance.Read(team, origin, why);
        }
        await _context.SaveChangesAsync(ct);
        return teams;
    }

    /// <summary>The team's rank and final place from the season's standings (any sheet of it that gives them); null each
    /// the standings don't give.</summary>
    private static (int? Rank, int? Finish) ArchivedPlacing(SeasonGroup group, string name)
    {
        var teams = group.Entries.SelectMany(e => e.Teams)
            .Where(t => string.Equals(CleanTeamName(t.TeamName), name, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var rank = teams.Select(t => t.Rank).FirstOrDefault(r => r >= 1);
        var finish = teams.Select(t => t.Finish).FirstOrDefault(f => f >= 1);
        return (rank, finish);
    }

    private static (int Wins, int Losses)? ArchivedRecord(SeasonGroup group, string name)
    {
        // The standings', of any entry but the playoffs' (a combined tab's too: its standings are the regular season's, where
        // its players' lines are not)
        var standing = group.Entries.Where(e => !e.IsPlayoffs)
            .SelectMany(e => e.Teams)
            .Where(t => (t.Wins is not null || t.Losses is not null) && string.Equals(CleanTeamName(t.TeamName), name, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(t => (t.Wins ?? 0) + (t.Losses ?? 0))
            .ThenByDescending(t => t.Wins ?? 0)
            .FirstOrDefault();
        if (standing is not null)
            return (standing.Wins ?? 0, standing.Losses ?? 0);

        var longest = group.Entries.Where(e => !e.IsPlayoffs && !e.IsCombined)
            .SelectMany(e => e.Players)
            .Where(p => p.TeamName is not null && string.Equals(CleanTeamName(p.TeamName), name, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(p => Int(p.Wins) + Int(p.Losses))
            .ThenByDescending(p => Int(p.Wins))
            .FirstOrDefault();
        return longest is null ? null : (Int(longest.Wins), Int(longest.Losses));
    }

    /// <summary>
    /// Each team's roster and captain from the archive's team standings and draft boards (<see cref="ArchiveSeason.Teams"/>):
    /// puts the captain, roster players and draft picks on the team, and sets the team's captain when no championship title
    /// names one. A team's draft (its captain's order, each pick's round) is the first tab's that gives it.
    /// </summary>
    private static async Task ImportTeamRosters(SeasonGroup group, PlayerResolver resolver, SeasonTeams teams, CancellationToken ct)
    {
        foreach (var archiveTeam in group.Entries.SelectMany(e => e.Teams))
        {
            var team = teams.Find(archiveTeam.TeamName);
            if (team is null)
                continue;
            if (!string.IsNullOrWhiteSpace(archiveTeam.Captain) && !Parsing.SeasonStatsParser.IsTotalsLabel(archiveTeam.Captain))
            {
                var captainId = (await resolver.Resolve(archiveTeam.Captain, null, ct, archiveTeam.Origin)).UserId;
                teams.Join(team.TeamName, captainId, archiveTeam.Origin, $"Captain of {team.TeamName} as {archiveTeam.Captain}");
                teams.Captains.TryAdd(team.TeamID, captainId);
            }
            foreach (var gamertag in archiveTeam.Roster.Where(r => Parsing.SeasonStatsParser.IsPlayerTag(r)))
            {
                var userId = (await resolver.Resolve(gamertag, null, ct, archiveTeam.Origin)).UserId;
                teams.Join(team.TeamName, userId, archiveTeam.Origin, $"On {team.TeamName}'s roster as {gamertag}");
            }
            if (archiveTeam.DraftOrder is int order && order >= 1)
                teams.CaptainOrders.TryAdd(team.TeamID, order);
            await ImportPicks(archiveTeam, team, resolver, teams, ct);
        }
    }

    /// <summary>A draft board's picks of the team: each player on its roster (a pick traded away played for both), with
    /// the round; a team's picks come from the first board that gives any.</summary>
    private static async Task ImportPicks(ArchiveTeam archiveTeam, Team team, PlayerResolver resolver, SeasonTeams teams, CancellationToken ct)
    {
        var picks = archiveTeam.Picks.Where(p => p.Round >= 1 && Parsing.SeasonStatsParser.IsPlayerTag(p.Gamertag)).ToList();
        if (picks.Count == 0 || teams.Picks.ContainsKey(team.TeamID))
            return;
        var byUser = new Dictionary<int, ArchivedPick>();
        foreach (var pick in picks)
        {
            var origin = pick.Origin ?? archiveTeam.Origin;
            var userId = (await resolver.Resolve(pick.Gamertag, null, ct, origin)).UserId;
            teams.Join(team.TeamName, userId, origin, $"Drafted by {team.TeamName} in round {pick.Round} as {pick.Gamertag}");
            byUser.TryAdd(userId, new ArchivedPick(pick.Round, pick.Pick is >= 1 ? pick.Pick : null));
        }
        teams.Picks[team.TeamID] = byUser;
    }

    /// <summary>
    /// The teams of a season's schedule (its Home and Away names of each Waypoint game, #216), for players whose sheets
    /// name no team. Opponents change from game to game, so a player's team is the name in more than half of their games
    /// and in more of them than any other name: a team's players have its name in all of their games, and a majority
    /// rather than all keeps a player who once subbed for another team on their own. A player that leaves undecided (one
    /// game, or the same two teams every time) takes their side's name in their games: a side's name is the one most of its
    /// decided players have, or the other name of the game when the opposing side has that one. A name whose players
    /// mostly have a team on the sheets or a title, or that is a title's captain (the schedule names captains or teams), is
    /// that team: it doesn't make a second, empty one. A schedule name no player is decided for makes no team.
    /// </summary>
    private async Task AssignScheduleTeams(SeasonGroup group, SeasonTeams teams, CancellationToken ct)
    {
        var schedule = ScheduleOf(group);
        if (schedule.Count == 0)
            return;
        var ids = schedule.Keys.ToList();
        var participants = await _context.HaloMatchParticipants
            .Where(p => ids.Contains(p.MatchID))
            .Select(p => new ScheduleParticipant(p.MatchID, p.TeamID, p.XboxUserID, p.XboxUser.Gamertag))
            .ToListAsync(ct);

        var decided = DecidedByTheirGames(participants, schedule);
        // Each game's sides by their decided players, for the players left
        DecideBySides(participants, decided, SideNames(participants, schedule, decided));

        // A schedule name is the sheet or title team most of its players are on (a captain's name for their team)
        var known = KnownTeams(group);
        var gamertags = participants.GroupBy(p => p.XboxUserID).ToDictionary(g => g.Key, g => HistoricalKeys.Normalize(g.First().Gamertag));
        var teamOfName = TeamOfName(group, decided, known, gamertags);

        foreach (var (xuid, name) in decided)
        {
            teams.ScheduleByXbox[xuid] = teamOfName[name];
            teams.ScheduleByGamertag.TryAdd(gamertags[xuid], teamOfName[name]);
            if (!known.ContainsKey(gamertags[xuid]))
                teams.ScheduleNames.Add(teamOfName[name]);
        }
    }

    /// <summary>A player in a scheduled Waypoint game: <see cref="AssignScheduleTeams"/> reads the games' players.</summary>
    private sealed record ScheduleParticipant(Guid MatchID, int TeamID, long XboxUserID, string Gamertag);

    /// <summary>The schedule's Home and Away names of each Waypoint game it names both of.</summary>
    private static Dictionary<Guid, (string Home, string Away)> ScheduleOf(SeasonGroup group)
    {
        var schedule = new Dictionary<Guid, (string Home, string Away)>();
        foreach (var game in group.Waypoint?.Schedule ?? [])
        {
            if (HistoricalKeys.MatchId(game.MatchId) is Guid id && !string.IsNullOrWhiteSpace(game.Home) && !string.IsNullOrWhiteSpace(game.Away))
                schedule.TryAdd(id, (CleanTeamName(game.Home), CleanTeamName(game.Away)));
        }
        return schedule;
    }

    /// <summary>Each player's team by the majority of their games' names, where there is one.</summary>
    private static Dictionary<long, string> DecidedByTheirGames(List<ScheduleParticipant> participants, Dictionary<Guid, (string Home, string Away)> schedule)
    {
        var gamesOf = participants.GroupBy(p => p.XboxUserID).ToDictionary(g => g.Key, g => g.Select(p => p.MatchID).Distinct().ToList());
        var decided = new Dictionary<long, string>();
        foreach (var (xuid, games) in gamesOf)
        {
            if (Majority(games.SelectMany(m => new[] { schedule[m].Home, schedule[m].Away }), games.Count) is { } name)
                decided[xuid] = name;
        }
        return decided;
    }

    /// <summary>Each game's sides named by their decided players: a side the other side's name is known for is the game's other name.</summary>
    private static Dictionary<(Guid MatchID, int Side), string> SideNames(List<ScheduleParticipant> participants, Dictionary<Guid, (string Home, string Away)> schedule, Dictionary<long, string> decided)
    {
        var sideNames = new Dictionary<(Guid MatchID, int Side), string>();
        foreach (var match in participants.GroupBy(p => p.MatchID))
        {
            var (home, away) = schedule[match.Key];
            var sides = match.GroupBy(p => p.TeamID).OrderBy(s => s.Key).ToList();
            if (sides.Count != 2)
                continue;
            var labels = sides.Select(s => SideLabel(s, decided, home, away)).ToList();
            labels[0] ??= OtherName(labels[1], home, away);
            labels[1] ??= OtherName(labels[0], home, away);
            if (labels[0] is null || labels[1] is null || SameName(labels[0], labels[1]))
                continue;
            sideNames[(match.Key, sides[0].Key)] = labels[0]!;
            sideNames[(match.Key, sides[1].Key)] = labels[1]!;
        }
        return sideNames;
    }

    /// <summary>The name of the game most of a side's decided players have.</summary>
    private static string? SideLabel(IEnumerable<ScheduleParticipant> side, Dictionary<long, string> decided, string home, string away)
    {
        var names = side.Select(p => decided.GetValueOrDefault(p.XboxUserID))
            .Where(n => SameName(n, home) || SameName(n, away)).OfType<string>().ToList();
        return Majority(names, names.Count);
    }

    /// <summary>The game's name the other side doesn't have; null when the other side's is unknown.</summary>
    private static string? OtherName(string? otherSide, string home, string away)
        => otherSide is null ? null : SameName(otherSide, home) ? away : home;

    /// <summary>The players left undecided take their sides' names in their games, by majority.</summary>
    private static void DecideBySides(List<ScheduleParticipant> participants, Dictionary<long, string> decided, Dictionary<(Guid MatchID, int Side), string> sideNames)
    {
        foreach (var player in participants.Where(p => !decided.ContainsKey(p.XboxUserID)).GroupBy(p => p.XboxUserID).ToList())
        {
            var names = player.Select(p => sideNames.GetValueOrDefault((p.MatchID, p.TeamID))).OfType<string>().ToList();
            if (Majority(names, names.Count) is { } name)
                decided[player.Key] = name;
        }
    }

    /// <summary>The sheets' and the titles' teams of the players they name, by normalized gamertag.</summary>
    private static Dictionary<string, string> KnownTeams(SeasonGroup group)
    {
        var known = new Dictionary<string, string>();
        foreach (var player in group.Entries.SelectMany(e => e.Players).Where(p => !HistoricalKeys.IsExcludedTeamName(p.TeamName) && Parsing.SeasonStatsParser.IsPlayerTag(p.Gamertag)))
            known.TryAdd(HistoricalKeys.Normalize(player.Gamertag), CleanTeamName(player.TeamName!));
        foreach (var title in group.Championships.Where(c => !HistoricalKeys.IsExcludedTeamName(c.Team)))
        {
            foreach (var gamertag in title.Roster.Where(Parsing.SeasonStatsParser.IsPlayerTag))
                known.TryAdd(HistoricalKeys.Normalize(gamertag), CleanTeamName(title.Team));
        }
        return known;
    }

    /// <summary>Each schedule name's team: the team of the title whose captain it names, else the known team most of its players are on, else itself.</summary>
    private static Dictionary<string, string> TeamOfName(SeasonGroup group, Dictionary<long, string> decided, Dictionary<string, string> known, Dictionary<long, string> gamertags)
    {
        var teamOfName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in decided.Values.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var captainOf = group.Championships.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c.Team) && c.Captain is not null && HistoricalKeys.Normalize(c.Captain) == HistoricalKeys.Normalize(name));
            var theirs = decided.Where(d => SameName(d.Value, name)).Select(d => known.GetValueOrDefault(gamertags[d.Key])).OfType<string>().ToList();
            teamOfName[name] = captainOf is not null ? CleanTeamName(captainOf.Team) : Majority(theirs, theirs.Count) ?? name;
        }
        return teamOfName;
    }

    private static bool SameName(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>The name in more than half of <paramref name="of"/> and more often than any other; null for none.</summary>
    private static string? Majority(IEnumerable<string> names, int of)
    {
        var counts = names.GroupBy(n => n, StringComparer.OrdinalIgnoreCase).Select(g => (Name: g.Key, Count: g.Count()))
            .OrderByDescending(g => g.Count).Take(2).ToList();
        return counts.Count > 0 && counts[0].Count * 2 > of && (counts.Count == 1 || counts[0].Count > counts[1].Count) ? counts[0].Name : null;
    }

    /// <summary>Each team's roster becomes its players on the sheets and titles (rows added, and removed for players no
    /// longer there), the captain its title names is the team's captain, and its draft is its board's.</summary>
    private async Task SyncRosters(SeasonTeams teams, CancellationToken ct)
    {
        var teamIds = teams.ByName.Values.Select(t => t.TeamID).ToList();
        // The teams are tracked already: this loads their rosters into them
        await _context.Teams.WithRoster().Where(t => teamIds.Contains(t.TeamID)).LoadAsync(ct);
        var byId = teams.ByName.Values.ToDictionary(t => t.TeamID);
        foreach (var (teamId, userId) in teams.Players)
        {
            byId[teamId].AddPlayer(userId);
            // Noted before the save: a row new to the roster is made from these
            if (teams.PlayerOrigins.TryGetValue((teamId, userId), out var origins) && byId[teamId].TeamPlayers.FirstOrDefault(r => r.UserID == userId) is { } row)
                foreach (var (origin, why) in origins)
                    _provenance.Read(row, origin, why);
        }
        await _context.SaveChangesAsync(ct);

        foreach (var team in teams.ByName.Values)
        {
            // The title's captain is on the roster (its players include the title's roster); no captain otherwise
            if (!teams.Captains.TryGetValue(team.TeamID, out var userId) || team.SetCaptain(userId) is not TeamCaptainResult.Appointed)
                team.ClearCaptain();
            foreach (var row in team.TeamPlayers.Where(r => !teams.Players.Contains((team.TeamID, r.UserID))).ToList())
                team.RemovePlayer(row.UserID);
            // The draft board's, or none: an earlier import's draft doesn't stay
            team.RecordArchivedDraft(teams.CaptainOrders.TryGetValue(team.TeamID, out var order) ? order : null,
                teams.Picks.GetValueOrDefault(team.TeamID) ?? new Dictionary<int, ArchivedPick>());
        }
        await _context.SaveChangesAsync(ct);
    }

    /// <summary>The players of a season's Waypoint matches: by phase, the accounts with games (their stats for the
    /// phase come from the games, so their sheet rows are not kept), the phases whose games are all in, and each Xbox
    /// user's account.</summary>
    private sealed record WaypointPlayers(Dictionary<bool, HashSet<int>> Users, HashSet<bool> CompletePhases, Dictionary<long, int> Accounts);

    /// <summary>A game between two of the season's teams, to be put in a series: a Waypoint match or a recorded game.</summary>
    private sealed record ImportedGame(Guid? MatchID, RecordedGame? Recorded, DateTime? Start, bool Playoffs, int? TeamA, Outcomes OutcomeA, int? TeamB, Outcomes OutcomeB)
    {
        /// <summary>The series its source puts it in (<see cref="RecordedGameInput.Series"/>); null: by its teams and time.</summary>
        public string? Series { get; init; }
        /// <summary>Forfeited, not played (<see cref="RecordedGameInput.IsForfeit"/>).</summary>
        public bool IsForfeit { get; init; }
        /// <summary>Where the game was read: its Waypoint link's cell, its recorded game's rows.</summary>
        public ArchiveOrigin? Origin { get; init; }
    }

    private static int? Min(int? a, int? b) => a is null || b is null ? a ?? b : Math.Min(a.Value, b.Value);
    private static int? Max(int? a, int? b) => a is null || b is null ? null : Math.Max(a.Value, b.Value);

    /// <summary>Games of the same two teams no further apart than this are one series (a season match).</summary>
    private static readonly TimeSpan SeriesGap = TimeSpan.FromHours(3);

    /// <summary>
    /// The players of the season's Waypoint matches (pulled into Matches / MatchParticipants), for each phase (regular
    /// season, playoffs) whose listed matches are all in the database: each is resolved to their Xbox user's account (a
    /// placeholder linked to it when it has none) and put on their sheet team (the schedule's when it names none). Their
    /// stats for the phase then come from
    /// the games, once <see cref="LinkSeries"/> links them to the season (SeasonStatsService reads them), so
    /// their stored totals for it go. A phase with a match missing keeps the sheet's totals, and the missing matches are
    /// reported.
    /// </summary>
    private async Task<WaypointPlayers> ImportWaypointPlayers(SeasonGroup group, Season season, PlayerResolver resolver, SeasonTeams teams, HistoricalImportReport counts, CancellationToken ct)
    {
        var players = new WaypointPlayers(new() { [false] = [], [true] = [] }, [], []);
        // Games linked to the season already (an earlier import's) are their players' stats too
        var linkedPlayers = await _context.HaloMatchParticipants
            .Where(p => p.MatchTeam.Match.SeriesGame!.SeasonMatch.SeasonID == season.SeasonID && p.XboxUser.User != null)
            .Select(p => new { UserID = p.XboxUser.User!.Id, Playoffs = p.MatchTeam.Match.SeriesGame!.SeasonMatch.BracketMatch != null })
            .Distinct()
            .ToListAsync(ct);
        foreach (var linked in linkedPlayers)
            players.Users[linked.Playoffs].Add(linked.UserID);
        var matchPhases = group.Waypoint is null ? new Dictionary<Guid, bool>() : WaypointIds(group, null);
        var ids = matchPhases.Keys.ToList();
        var present = (await _context.Matches.Where(m => ids.Contains(m.MatchID)).Select(m => m.MatchID).ToListAsync(ct)).ToHashSet();
        NoteListedMatches(group, present, matchPhases);
        foreach (var phase in new[] { false, true })
        {
            var listed = matchPhases.Where(m => m.Value == phase).Select(m => m.Key).ToList();
            if (listed.Count == 0)
                continue;
            var missing = listed.Where(id => !present.Contains(id)).ToList();
            if (missing.Count == 0)
                players.CompletePhases.Add(phase);
            else
                counts.MissingMatches.Add($"{group.SourceId} {Phase(phase)}: {missing.Count} of {listed.Count} matches missing ({string.Join(", ", missing)}); kept the sheet's totals");
        }

        var completeIds = matchPhases.Where(m => players.CompletePhases.Contains(m.Value)).Select(m => m.Key).ToList();
        var participants = await _context.HaloMatchParticipants
            .Where(p => completeIds.Contains(p.MatchID))
            .Select(p => new { p.MatchID, p.XboxUserID, p.XboxUser.Gamertag })
            .ToListAsync(ct);
        var listedIn = WaypointOrigins(group);
        foreach (var player in participants.GroupBy(p => (p.XboxUserID, Playoffs: matchPhases[p.MatchID])))
        {
            var gamertag = player.First().Gamertag;
            // A placeholder made for the account is made from the cell of the first of its matches the sheet lists
            var listed = player.Select(p => listedIn.GetValueOrDefault(p.MatchID)).FirstOrDefault(o => o is not null);
            var userId = (await resolver.Resolve(gamertag, player.Key.XboxUserID, ct, listed)).UserId;
            players.Accounts[player.Key.XboxUserID] = userId;
            var sheetRow = group.Entries.Where(e => e.IsPlayoffs == player.Key.Playoffs)
                .SelectMany(e => e.Players)
                .FirstOrDefault(p => HistoricalKeys.Normalize(p.Gamertag) == HistoricalKeys.Normalize(gamertag));
            var teamName = teams.TeamOf(sheetRow?.TeamName, player.Key.XboxUserID, null, gamertag);
            if (teams.Join(teamName, userId, TeamCells(sheetRow) ?? listed, WaypointJoinWhy(sheetRow, teamName)) is not null
                && HistoricalKeys.IsExcludedTeamName(sheetRow?.TeamName))
                teams.ScheduleByUser.TryAdd(userId, teamName!);
            players.Users[player.Key.Playoffs].Add(userId);
        }

        // The games replace the sheet's totals for the phase: a player's phase of a season is never both
        foreach (var phase in new[] { false, true })
        {
            var phaseUsers = players.Users[phase];
            // Counted in ImportManualStats, once per sheet row (which it then skips)
            _context.PlayerSeasonStats.RemoveRange(await _context.PlayerSeasonStats
                .Where(s => s.SeasonID == season.SeasonID && s.IsPlayoffs == phase && phaseUsers.Contains(s.UserID))
                .ToListAsync(ct));
        }
        await _context.SaveChangesAsync(ct);
        return players;
    }

    /// <summary>The season's series with a game its Waypoint list no longer has go: their games stop being its stats. A slot of
    /// the bracket sheet stays (the sheet draws it), only the games go.</summary>
    private async Task RemoveSeriesNoLongerListed(SeasonGroup group, Season season, HistoricalImportReport counts, CancellationToken ct)
    {
        var listed = WaypointIds(group, null).Keys.ToList();
        var gone = await _context.SeasonMatches
            .Where(m => m.SeasonID == season.SeasonID && m.SeriesGames.Any(l => l.MatchID != null && !listed.Contains(l.MatchID.Value)))
            .Include(m => m.SeriesGames).Include(m => m.BracketMatch)
            .ToListAsync(ct);
        foreach (var slot in gone.Where(m => _sheetSlots.Contains(m.SeasonMatchID)))
            foreach (var game in slot.SeriesGames.Where(l => l.MatchID != null && !listed.Contains(l.MatchID.Value)).ToList())
                DetachSheetGame(slot, game);
        gone.RemoveAll(m => _sheetSlots.Contains(m.SeasonMatchID));
        var fed = await BracketSlotsFedBy(season.SeasonID, gone, ct);
        foreach (var match in gone)
            match.Cancel();
        _context.SeasonMatches.RemoveRange(gone);
        _context.SeasonMatches.RemoveRange(fed);
        await _context.SaveChangesAsync(ct);
        counts.SeasonMatchesRemoved += gone.Count + fed.Count;
    }

    /// <summary>
    /// The season's Waypoint games (of its complete phases) not in a series yet, for <see cref="LinkSeries"/>: each game's
    /// sides are the season's teams most of their players are on (from the sheets, or the schedule for players they name
    /// no team for). A side that is none of the season's teams (or the same team as the other) is left without one and
    /// reported once for the season: its game still counts in its players' stats.
    /// </summary>
    private async Task<List<ImportedGame>> WaypointGames(SeasonGroup group, SeasonTeams teams, WaypointPlayers players, HistoricalImportReport counts, CancellationToken ct)
    {
        if (players.CompletePhases.Count == 0)
            return [];
        var matchPhases = WaypointIds(group, null);
        var ids = matchPhases.Where(m => players.CompletePhases.Contains(m.Value)).Select(m => m.Key).ToList();
        var linked = (await _context.SeasonSeriesGames.Where(l => l.MatchID != null && ids.Contains(l.MatchID.Value)).Select(l => l.MatchID!.Value).ToListAsync(ct)).ToHashSet();
        var sides = await _context.HaloMatchTeams
            .Where(t => ids.Contains(t.MatchID))
            .Select(t => new { t.MatchID, t.Match.StartTime, t.TeamID, t.Outcome, Players = t.MatchParticipants.Select(p => p.XboxUserID).ToList() })
            .ToListAsync(ct);
        int? TeamOf(IEnumerable<long> xuids) => MajorityTeam(xuids.Where(players.Accounts.ContainsKey).Select(x => players.Accounts[x]), teams);

        var games = new List<ImportedGame>();
        var withoutTeam = new List<Guid>();
        var listedIn = WaypointOrigins(group);
        foreach (var match in sides.Where(s => !linked.Contains(s.MatchID)).GroupBy(s => s.MatchID))
        {
            var both = match.OrderBy(s => s.TeamID).ToList();
            if (both.Count > 2)
            {
                Warn(counts, $"{group.SourceId}: Waypoint match {match.Key} has more than two teams; not linked to the season");
                continue;
            }
            var (a, b) = Distinct(TeamOf(both[0].Players), both.Count == 2 ? TeamOf(both[1].Players) : null);
            if (a is null || b is null)
                withoutTeam.Add(match.Key);
            games.Add(new ImportedGame(match.Key, null, both[0].StartTime, matchPhases[match.Key], a, both[0].Outcome, b, both.Count == 2 ? both[1].Outcome : Outcomes.DidNotFinish)
            {
                Origin = listedIn.GetValueOrDefault(match.Key),
            });
        }
        // Once for the season, not once a game
        if (withoutTeam.Count > 0 && teams.ByName.Count > 0)
            Warn(counts, $"{group.SourceId}: {withoutTeam.Count} Waypoint match(es) with a side that is none of the season's teams (by its players' sheet or schedule teams), linked without it: {string.Join(", ", withoutTeam)}");
        return games;
    }

    /// <summary>A game's two sides' teams; neither when both are the same team.</summary>
    private static (int? A, int? B) Distinct(int? a, int? b) => a == b ? (null, null) : (a, b);

    /// <summary>The season's team most of these players are on (its roster from the sheets and titles); null for none.</summary>
    private static int? MajorityTeam(IEnumerable<int> userIds, SeasonTeams teams)
    {
        var teamsOfUser = teams.Players.GroupBy(p => p.UserID).ToDictionary(g => g.Key, g => g.Select(p => p.TeamID).ToList());
        return userIds
            .SelectMany(u => teamsOfUser.GetValueOrDefault(u) ?? [])
            .GroupBy(t => t)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key)
            .Select(g => (int?)g.Key)
            .FirstOrDefault();
    }

    /// <summary>
    /// The season's games not in a series yet (Waypoint and recorded alike) become its season matches, as reported games
    /// are in the app: the games of the same two teams within <see cref="SeriesGap"/> of each other are one series, its
    /// score their wins. A playoff series of a season with a bracket sheet goes in the sheet's slot of its teams
    /// (<see cref="InSheetSlots"/>), whose result is the sheet's; otherwise (no bracket sheet, or none of its slots is
    /// theirs) playoff series are bracket matches in rounds by the order the teams played them. Every series newly
    /// linked here is added to <paramref name="seasonMatchIDsToCheck"/>, for the stat-flag check
    /// <see cref="ImportSeason"/> runs once for the whole season, after its transaction commits (third review: this
    /// used to run the check itself, mid-transaction).
    /// </summary>
    private async Task LinkSeries(SeasonGroup group, Season season, List<ImportedGame> games, List<SeasonMatch>? sheetBracket, HistoricalImportReport counts,
        HashSet<int> seasonMatchIDsToCheck, CancellationToken ct)
    {
        if (games.Count == 0)
            return;
        var series = SeriesOf(games);

        // Each slot is the team's previous series, or a seed for its first (the bracket's rule: one or the other)
        var bracket = new PlayoffBracket(await _context.SeasonMatches.CountAsync(m => m.SeasonID == season.SeasonID && m.BracketMatch != null, ct));
        var linked = new List<SeasonMatch>();
        // In the order they were played; a series its source gives no date (a result list's, a forfeit) after the dated ones,
        // in its list's order
        foreach (var played in series.OrderBy(s => s[0].Start is null).ThenBy(s => s[0].Start))
        {
            var first = played[0];
            var (home, away) = (first.TeamA, first.TeamB);
            if (first.Playoffs && InSheetSlots(sheetBracket, played, home, away))
            {
                counts.GamesLinked += played.Count;
                continue;
            }
            if (first.Playoffs && sheetBracket is not null)
                Warn(counts, $"{group.SourceId}: a playoff series ({played.Count} game(s) from {first.Start:yyyy-MM-dd}) is in no slot of the bracket sheet; added to the bracket as played");
            var (homeWins, awayWins) = Wins(played, home, away);
            var info = first.Playoffs ? bracket.Next(home, away) : null;
            var bestOf = SeasonMatch.ImportedBestOf(played.Count, homeWins, awayWins);
            // More wins win; an even count is a draw, undecided. A series of forfeits is the forfeit's
            var match = ForfeitedBy(played, home, away) is { } forfeiter
                ? SeasonMatch.ImportedForfeit(season.SeasonID, home, away, homeWins, awayWins, bestOf, first.Start, info, forfeiter)
                : SeasonMatch.Imported(season.SeasonID, home, away, homeWins, awayWins, bestOf: bestOf, scheduledTime: first.Start, bracketMatch: info);
            AddSeriesGames(match, played);
            _context.SeasonMatches.Add(match);
            linked.Add(match);
            counts.SeasonMatchesCreated++;
            counts.GamesLinked += played.Count;
        }
        await _context.SaveChangesAsync(ct);
        // #548: whether each new series' games add up to its result (its SeasonMatchID is real now) - checked once
        // for the whole season, after the commit
        foreach (var match in linked)
            seasonMatchIDsToCheck.Add(match.SeasonMatchID);
    }

    /// <summary>Series: the games its source puts in one (<see cref="ImportedGame.Series"/>), and the same two teams' other games,
    /// a phase at a time, no more than <see cref="SeriesGap"/> apart.</summary>
    private static List<List<ImportedGame>> SeriesOf(List<ImportedGame> games)
    {
        var series = games.Where(g => g.Series is not null).GroupBy(g => g.Series, StringComparer.OrdinalIgnoreCase).Select(g => g.ToList()).ToList();
        foreach (var pair in games.Where(g => g.Series is null).GroupBy(g => (g.Playoffs, Low: Min(g.TeamA, g.TeamB), High: Max(g.TeamA, g.TeamB))))
        {
            List<ImportedGame>? current = null;
            foreach (var game in pair.OrderBy(g => g.Start))
            {
                if (current is null || game.Start is null || current[^1].Start is null || game.Start - current[^1].Start > SeriesGap)
                    series.Add(current = []);
                current.Add(game);
            }
        }
        return series;
    }

    /// <summary>Who forfeited a series all of whose games are forfeits: the side that won none of them, or both when neither won
    /// one; null for a series with a game played.</summary>
    private static Forfeiter? ForfeitedBy(List<ImportedGame> played, int? home, int? away)
    {
        if (!played.TrueForAll(g => g.IsForfeit))
            return null;
        var (homeWins, awayWins) = Wins(played, home, away);
        return homeWins > awayWins ? Forfeiter.Away : awayWins > homeWins ? Forfeiter.Home : Forfeiter.Both;
    }

    /// <summary>Each side's wins in a series, its sides in the series' order (its first game's): a game's the other way round when the teams swapped sides.</summary>
    private static (int Home, int Away) Wins(List<ImportedGame> played, int? home, int? away)
    {
        bool Swapped(ImportedGame g) => (g.TeamA, g.TeamB) != (home, away) && (g.TeamB, g.TeamA) == (home, away);
        var homeWins = played.Count(g => (Swapped(g) ? g.OutcomeB : g.OutcomeA) == Outcomes.Won);
        var awayWins = played.Count(g => (Swapped(g) ? g.OutcomeA : g.OutcomeB) == Outcomes.Won);
        return (homeWins, awayWins);
    }

    /// <summary>
    /// The imported playoffs as a winner bracket: a series' round is one past its teams' last, numbered on from the
    /// season's bracket matches; each slot is the team's previous series, or a seed for its first.
    /// </summary>
    private sealed class PlayoffBracket(int bracketNumber)
    {
        private readonly Dictionary<int, int> _roundOf = [];
        private readonly Dictionary<int, MatchBracketInfo> _lastSeries = [];
        private int _seed;
        private int _bracketNumber = bracketNumber;

        public MatchBracketInfo Next(int? home, int? away)
        {
            var round = Math.Max(home is int h ? _roundOf.GetValueOrDefault(h) : 0, away is int w ? _roundOf.GetValueOrDefault(w) : 0) + 1;
            if (home is int homeTeam)
                _roundOf[homeTeam] = round;
            if (away is int awayTeam)
                _roundOf[awayTeam] = round;
            var matchNumber = ++_bracketNumber;
            var homePrevious = home is int h1 ? _lastSeries.GetValueOrDefault(h1) : null;
            int? homeSeed = homePrevious is null ? ++_seed : null;
            var awayPrevious = away is int a1 ? _lastSeries.GetValueOrDefault(a1) : null;
            int? awaySeed = awayPrevious is null ? ++_seed : null;
            var info = MatchBracketInfo.From(Bracket.Winner, round, matchNumber, homeSeed, homePrevious, awaySeed, awayPrevious);
            if (home is int h2)
                _lastSeries[h2] = info;
            if (away is int a2)
                _lastSeries[a2] = info;
            return info;
        }
    }

    /// <summary>
    /// The season's recorded games (MCC carnage reports and the like), upserted by their SourceKey: each player resolved
    /// as the sheets' are (<see cref="PlayerResolver"/>, a placeholder when nobody matches), each side mapped to the season
    /// team most of its players are on (its recorded name otherwise). A game that is a Waypoint game's duplicate (the same
    /// match ID, or the same two teams within <see cref="HistoricalImportOptions.RecordedGameWaypointWindow"/> of one) is
    /// skipped, and removed if an earlier import added it: the Waypoint game wins. The season's recorded games the archive
    /// no longer lists go. Returns the games for <see cref="LinkSeries"/>: those not in a series yet, scrims aside (a scrim
    /// is in none, and leaves one an earlier import put it in; it counts for the season through its SeasonID).
    /// </summary>
    private async Task<List<ImportedGame>> ImportRecordedGames(SeasonGroup group, Season season, List<GameVersion> gameVersions, PlayerResolver resolver, SeasonTeams teams, List<ImportedGame> waypointGames, HistoricalImportReport counts,
        List<RecordedGame> recordedGamesToCheck, HashSet<int> seasonMatchIDsToCheck, CancellationToken ct)
    {
        var inputs = group.RecordedGames!;
        var keys = inputs.Select(i => i.SourceKey.Trim()).ToList();
        var existing = await _context.RecordedGames
            // Never a game entered by hand: not the archive's, whatever its key
            .Where(RecordedGame.Imported)
            .Where(g => keys.Contains(g.SourceKey) || g.SeasonID == season.SeasonID)
            .Include(g => g.Teams).Include(g => g.Participants).Include(g => g.SeriesGame)
            .Include(g => g.MatchedMatch!).ThenInclude(m => m.HomeTeam).ThenInclude(t => t.Players)
            .Include(g => g.MatchedMatch!).ThenInclude(m => m.AwayTeam).ThenInclude(t => t.Players)
            // A query per collection: one join of them all multiplies the rows
            .AsSplitQuery()
            .ToListAsync(ct);

        // The Waypoint games to compare against: the season's in series already and the ones about to be
        var waypoint = await _context.SeasonSeriesGames
            .Where(l => l.MatchID != null && l.SeasonMatch.SeasonID == season.SeasonID)
            .Select(l => new { l.Match!.StartTime, l.SeasonMatch.HomeTeamID, l.SeasonMatch.AwayTeamID })
            .ToListAsync(ct);
        var matchIds = inputs.Select(i => i.WaypointMatchId is null ? null : HistoricalKeys.MatchId(i.WaypointMatchId)).OfType<Guid>().ToList();
        var run = new RecordedGamesRun(season, gameVersions, resolver, teams, counts)
        {
            BySourceKey = existing.ToDictionary(g => g.SourceKey, StringComparer.OrdinalIgnoreCase),
            WaypointPairs = waypoint.Select(w => (Start: w.StartTime, Low: Min(w.HomeTeamID, w.AwayTeamID), High: Max(w.HomeTeamID, w.AwayTeamID)))
                .Concat(waypointGames.Where(g => g.MatchID is not null).Select(g => (g.Start, Low: Min(g.TeamA, g.TeamB), High: Max(g.TeamA, g.TeamB))))
                .ToList(),
            Pulled = (await _context.Matches.Where(m => matchIds.Contains(m.MatchID)).Select(m => m.MatchID).ToListAsync(ct)).ToHashSet(),
        };
        foreach (var input in inputs)
            await ImportRecordedGame(input, run, ct);

        // Games of earlier imports this one doesn't bring back (gone from the archive, or a Waypoint game's duplicate now) go
        foreach (var stale in existing.Where(g => !run.Kept.Contains(g)).ToList())
        {
            if (stale.MatchedMatch is { } matched)
                _context.RemoveArchivedMatch(matched);
            if (stale.SeriesGame is not null)
                await UnlinkTracking(stale, run, ct);
            _context.RemoveRecordedGame(stale);
            counts.RecordedGamesRemoved++;
        }
        await _context.SaveChangesAsync(ct);
        // Once for the season, not once a game
        if (run.WithoutTeam.Count > 0 && teams.ByName.Count > 0)
            Warn(counts, $"{group.SourceId}: {run.WithoutTeam.Count} recorded game(s) with a side that is none of the season's teams (by its players' teams or its name): {string.Join(", ", run.WithoutTeam)}");
        // #548, third review: gathered for ImportSeason to check once for the whole season, after its transaction
        // commits - never here, mid-transaction. Every game kept this run (new or re-imported) has its RecordedGameID
        // now; never one entered by hand, so only the "any game" rules apply. A series still standing after one of
        // its games was unlinked (a stale or scrim game, Unlink) - whose own series flag is the series' now,
        // StatFlag.SeasonMatchID, so nothing of the game itself needs clearing any more - or whose games changed
        // sides or outcome on a re-import, is re-checked too (not only one newly linked, LinkSeries).
        recordedGamesToCheck.AddRange(run.Kept);
        seasonMatchIDsToCheck.UnionWith(run.SeasonMatchIDsToRecheck);
        return run.ToLink;
    }

    /// <summary>What <see cref="ImportRecordedGames"/> works from and gathers, game by game.</summary>
    private sealed class RecordedGamesRun(Season season, List<GameVersion> gameVersions, PlayerResolver resolver, SeasonTeams teams, HistoricalImportReport counts)
    {
        public Season Season { get; } = season;
        public List<GameVersion> GameVersions { get; } = gameVersions;
        public PlayerResolver Resolver { get; } = resolver;
        public SeasonTeams Teams { get; } = teams;
        public HistoricalImportReport Counts { get; } = counts;
        public required Dictionary<string, RecordedGame> BySourceKey { get; init; }
        public required List<(DateTime? Start, int? Low, int? High)> WaypointPairs { get; init; }
        /// <summary>The Waypoint matches in the database already, of those the games name.</summary>
        public required HashSet<Guid> Pulled { get; init; }
        public HashSet<RecordedGame> Kept { get; } = new(ReferenceEqualityComparer.Instance);
        public HashSet<string> Seen { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<ImportedGame> ToLink { get; } = [];
        public List<string> WithoutTeam { get; } = [];
        /// <summary>#548: every season match whose series this run may have changed - a game unlinked from it, or
        /// re-imported still in it (its sides or outcome may have changed) - for ImportSeason's
        /// StatFlagService.CheckSeriesGamesAsync call once the whole season is saved. Never a bracket-sheet slot
        /// (_sheetSlots): LinkSeries never checks one in the first place (the sheet's result is authoritative, not
        /// its games'), so a re-import mustn't start checking it either (third review).</summary>
        public HashSet<int> SeasonMatchIDsToRecheck { get; } = [];
    }

    /// <summary>One recorded game of <see cref="ImportRecordedGames"/>.</summary>
    private async Task ImportRecordedGame(RecordedGameInput input, RecordedGamesRun run, CancellationToken ct)
    {
        var key = input.SourceKey.Trim();
        var gameVersion = run.GameVersions.FirstOrDefault(g => string.Equals(g.Slug, input.GameVersion, StringComparison.OrdinalIgnoreCase));
        if (Refused(input, key, gameVersion, run))
            return;

        // Players and sides: each side is the season team most of its players are on
        var players = await RecordedPlayers(input, key, run.Resolver, run.Counts, ct);
        var sides = RecordedSides(input);
        var (sideTeams, a, b) = SideTeams(key, players, sides, run);

        // The Waypoint game of the same two teams around the same time is this game
        if (IsWaypointGame(a, b, input.PlayedAt, run))
        {
            SkipAsWaypoint(run.Counts, key, $"the same two teams played a Waypoint game within {_options.RecordedGameWaypointWindow} of it");
            return;
        }

        var game = await UpsertRecordedGame(input, key, gameVersion!, run, ct);
        ApplyRecordedGame(game, sides, sideTeams, players);
        NoteRecordedGame(game, input, players);
        run.Counts.RecordedGamesImported++;

        if (!input.IsScrim && game.SeriesGame is null)
            run.ToLink.Add(new ImportedGame(null, game, input.PlayedAt, game.IsPlayoffs, a,
                sides.Count > 0 ? sides[0].Outcome : Outcomes.DidNotFinish, b, sides.Count > 1 ? sides[1].Outcome : Outcomes.DidNotFinish)
            {
                Series = input.Series,
                IsForfeit = input.IsForfeit,
                Origin = input.Origin,
            });
    }

    /// <summary>A game of an unknown game version, listed twice, or a Waypoint match the database has: skipped (true).</summary>
    private bool Refused(RecordedGameInput input, string key, GameVersion? gameVersion, RecordedGamesRun run)
    {
        if (gameVersion is null)
        {
            Skip(run.Counts, $"Recorded game {key}: unknown game version '{input.GameVersion}'");
            return true;
        }
        if (!run.Seen.Add(key))
        {
            Skip(run.Counts, $"Recorded game {key}: listed twice");
            return true;
        }
        if (input.WaypointMatchId is not null && HistoricalKeys.MatchId(input.WaypointMatchId) is Guid matchId && run.Pulled.Contains(matchId))
        {
            SkipAsWaypoint(run.Counts, key, $"it is Waypoint match {matchId}");
            return true;
        }
        return false;
    }

    private void SkipAsWaypoint(HistoricalImportReport counts, string key, string why)
    {
        counts.RecordedGamesSkippedAsWaypoint++;
        Warn(counts, $"Recorded game {key}: skipped, {why}");
    }

    /// <summary>Each side's team: the team its name is, when it names its team (<see cref="RecordedTeamInput.NamesItsTeam"/>), else the season team most of its players are on (by its name otherwise); neither when both are the same team.</summary>
    private (Dictionary<int, int?> SideTeams, int? A, int? B) SideTeams(string key, List<(RecordedPlayerInput Input, int UserId)> players, List<RecordedTeamInput> sides, RecordedGamesRun run)
    {
        var teams = run.Teams;
        var sideTeams = sides.ToDictionary(t => t.Side, t => t.NamesItsTeam
            ? teams.Find(t.Name)?.TeamID
            : MajorityTeam(players.Where(p => p.Input.Side == t.Side).Select(p => p.UserId), teams) ?? teams.Find(t.Name)?.TeamID);
        var (a, b) = (sides.Count > 0 ? sideTeams[sides[0].Side] : null, sides.Count > 1 ? sideTeams[sides[1].Side] : null);
        if (a is not null && a == b)
        {
            Warn(run.Counts, $"Recorded game {key}: both sides are {teams.ByName.Values.First(t => t.TeamID == a).TeamName}; linked without teams");
            (a, b) = (null, null);
            foreach (var side in sides)
                sideTeams[side.Side] = null;
        }
        else if (a is null || b is null)
            run.WithoutTeam.Add(key);
        return (sideTeams, a, b);
    }

    /// <summary>Whether a Waypoint game of the same two teams was played around the same time: the recorded game is that game.</summary>
    private bool IsWaypointGame(int? a, int? b, DateTime? playedAt, RecordedGamesRun run)
        => a is not null && b is not null && playedAt is DateTime played
            && run.WaypointPairs.Any(w => w.Low == Min(a, b) && w.High == Max(a, b) && w.Start is DateTime start && (start - played).Duration() <= _options.RecordedGameWaypointWindow);

    /// <summary>The game found again by its key (an earlier import's), or new, with its facts and season.</summary>
    private async Task<RecordedGame> UpsertRecordedGame(RecordedGameInput input, string key, GameVersion gameVersion, RecordedGamesRun run, CancellationToken ct)
    {
        var facts = RecordedFacts(input, gameVersion);
        if (!run.BySourceKey.TryGetValue(key, out var game))
            _context.RecordedGames.Add(game = RecordedGame.Import(key, facts, run.Season.SeasonID));
        run.Kept.Add(game);
        // A Late League game an earlier import made (its archive moved it to a season): a season's game now, not matchmaking
        if (game.MatchedMatch is { } matched)
            _context.RemoveArchivedMatch(matched);
        // A scrim is in no series: out of one an earlier import put it in (by the sides that series counted). Nor is a game
        // whose day changed (a schedule dates it now, #603) still in the series it was linked to undated: it is linked again,
        // its series worked out from the days
        if (game.SeriesGame is { } old && (input.IsScrim || (game.PlayedAt != facts.PlayedAt && !_sheetSlots.Contains(old.SeasonMatchID))))
            await UnlinkTracking(game, run, ct);
        // #548: still in a series (the common case, re-imported): its sides or outcome may have changed, so the
        // series is re-checked once the whole season is saved (ImportSeason's StatFlagService.CheckSeriesGamesAsync
        // call) - not only a series newly linked this run (LinkSeries). Never a bracket-sheet slot (see
        // RecordedGamesRun.SeasonMatchIDsToRecheck).
        if (game.SeriesGame is { } linked && !_sheetSlots.Contains(linked.SeasonMatchID))
            run.SeasonMatchIDsToRecheck.Add(linked.SeasonMatchID);
        game.Reimport(facts, run.Season.SeasonID);
        return game;
    }

    /// <summary>Unlink (below), tracked onto <paramref name="run"/> for ImportSeason's stat-flag check once the whole
    /// season is saved.</summary>
    private async Task UnlinkTracking(RecordedGame game, RecordedGamesRun run, CancellationToken ct)
    {
        if (await Unlink(game, ct) is int seasonMatchID && !_sheetSlots.Contains(seasonMatchID))
            run.SeasonMatchIDsToRecheck.Add(seasonMatchID);
    }

    /// <summary>
    /// Takes a recorded game out of its series, through the series (<see cref="SeasonMatch.RemoveImportedGame"/>): its win
    /// comes off the score and the series is worked out again from the games left, as the import first worked it out. A
    /// series left with no games goes. Called before the game's sides are updated: they are the sides its win was counted
    /// by. The game's own series flag, if it kept one, is of the series itself (StatFlag.SeasonMatchID, third review),
    /// not this particular game, so nothing further is needed to reach it once it's out - only the series itself
    /// (when it survives, with games left) needs a re-check, returned here to re-check once the whole season is saved.
    /// </summary>
    private async Task<int?> Unlink(RecordedGame game, CancellationToken ct)
    {
        var seriesGame = game.SeriesGame!;
        var match = await _context.SeasonMatches.Include(m => m.SeriesGames).Include(m => m.BracketMatch)
            .FirstAsync(m => m.SeasonMatchID == seriesGame.SeasonMatchID, ct);
        if (_sheetSlots.Contains(match.SeasonMatchID))
        {
            DetachSheetGame(match, seriesGame);
            await _context.SaveChangesAsync(ct);
            return match.SeasonMatchID;
        }
        var (homeWon, awayWon) = WinsIn(game, match);
        var stillHasGames = _context.RemoveImportedSeriesGame(match, seriesGame, homeWon, awayWon);
        if (!stillHasGames)
        {
            // Slots fed by this one point at it: they go with it, their games linked again as the bracket is drawn again
            _context.SeasonMatches.RemoveRange(await BracketSlotsFedBy(match.SeasonID, [match], ct));
            _context.SeasonMatches.Remove(match);
        }
        await _context.SaveChangesAsync(ct);
        return stillHasGames ? match.SeasonMatchID : null;
    }

    /// <summary>
    /// Which of a series' sides a recorded game of it was a win for, as <see cref="LinkSeries"/> counted it: its sides in
    /// order are the series' home and away, the other way round when its teams are the series' swapped.
    /// </summary>
    private static (bool HomeWon, bool AwayWon) WinsIn(RecordedGame game, SeasonMatch match)
    {
        var sides = game.Teams.OrderBy(t => t.Side).ToList();
        var (a, b) = (sides.ElementAtOrDefault(0), sides.ElementAtOrDefault(1));
        var swapped = (a?.TeamID, b?.TeamID) != (match.HomeTeamID, match.AwayTeamID) && (b?.TeamID, a?.TeamID) == (match.HomeTeamID, match.AwayTeamID);
        var (home, away) = swapped ? (b, a) : (a, b);
        return (home?.Outcome == Outcomes.Won, away?.Outcome == Outcomes.Won);
    }

    private static string? Truncate(string? value, int length) => value is null ? null : value.Trim().Length > length ? value.Trim()[..length] : value.Trim();

    /// <summary>The sheet's rows. Returns, by phase, each row's player (for roster suggestions).</summary>
    private async Task<Dictionary<bool, List<SheetPlayer>>> ImportManualStats(SeasonGroup group, Season season, Dictionary<bool, HashSet<int>> waypointUsers, PlayerResolver resolver, SeasonTeams teams, HashSet<PlayerSeasonStat> kept, HistoricalImportReport counts, CancellationToken ct)
    {
        var sheetPlayers = new Dictionary<bool, List<SheetPlayer>> { [false] = [], [true] = [] };
        var seen = new HashSet<(int UserID, int StintIndex, bool IsPlayoffs)>();
        // The season's rows, by key, loaded once: each sheet row updates its own or is added, and the rows of this run are
        // kept; the rest (a player taken off the sheet, a gamertag corrected) go when the season is reconciled
        var existing = await _context.PlayerSeasonStats.Where(s => s.SeasonID == season.SeasonID)
            .ToDictionaryAsync(s => (s.UserID, s.StintIndex, s.IsPlayoffs), ct);
        foreach (var entry in group.Entries)
        {
            foreach (var player in entry.Players.Where(p => Parsing.SeasonStatsParser.IsPlayerTag(p.Gamertag)))
            {
                // Renamed players are found through their gamertag history, so their Waypoint row isn't joined by a
                // second, Manual one under the old gamertag
                var userId = (await resolver.Resolve(player.Gamertag, null, ct, player.Origin)).UserId;
                sheetPlayers[entry.IsPlayoffs].Add(new SheetPlayer(userId, HistoricalKeys.CleanGamertag(player.Gamertag), player.TeamName, player.Origin));
                // On the team's roster even when the player's Waypoint stats replace the row
                var teamName = teams.TeamOf(player.TeamName, null, userId, player.Gamertag);
                var teamId = teams.Join(teamName, userId, TeamCells(player), StatRowWhy(player, teamName));
                if (waypointUsers[entry.IsPlayoffs].Contains(userId))
                {
                    counts.ManualReplacedByWaypoint++;
                    continue;
                }
                var stint = Math.Max(player.StintIndex, 1);
                if (!seen.Add((userId, stint, entry.IsPlayoffs)))
                {
                    Skip(counts, $"{group.SourceId}: {player.Gamertag} is a second row for the same player, stint {stint}{(entry.IsPlayoffs ? " (playoffs)" : "")}");
                    continue;
                }
                var row = PlayerSeasonStat.FromSheet(season.SeasonID, userId, group.EntryGames[entry].GameVesionID, Totals(player), teamId,
                    stint, entry.IsPlayoffs, entry.IsCombined, player.TradeNote, player.RoleNote);
                _provenance.Read(StoreRow(row, existing, kept, counts), player.Origin, $"{player.Gamertag}'s {Phase(entry.IsPlayoffs)} stat row, stint {stint}");
            }
        }
        await _context.SaveChangesAsync(ct);
        return sheetPlayers;
    }

    /// <summary>
    /// A sheet row restates the season's row of its key (only the values that changed are written, and get a history
    /// row: a re-run of the same archive changes nothing), or is added; either is kept, and returned.
    /// </summary>
    private PlayerSeasonStat StoreRow(PlayerSeasonStat row, Dictionary<(int UserID, int StintIndex, bool IsPlayoffs), PlayerSeasonStat> existing, HashSet<PlayerSeasonStat> kept, HistoricalImportReport counts)
    {
        if (existing.TryGetValue((row.UserID, row.StintIndex, row.IsPlayoffs), out var stored))
        {
            stored.Restate(row);
            kept.Add(stored);
            counts.StatsUpdated++;
            return stored;
        }
        _context.PlayerSeasonStats.Add(row);
        kept.Add(row);
        counts.StatsInserted++;
        return row;
    }

    /// <summary>
    /// For each phase with Waypoint stats: sheet rows no Xbox account matched (their user has no Waypoint row) and Xbox
    /// accounts no sheet row matched are probably the same players under old gamertags. Pairs on the same team (an
    /// account's team is its teammates' sheet team, by majority) become suggestions for a sysadmin (GamertagClaims,
    /// RosterMatch); nothing is merged automatically. The unmatched rows are warned about.
    /// </summary>
    private async Task SuggestRosterMatches(SeasonGroup group, Season season, SeasonTeams teams, Dictionary<bool, HashSet<int>> waypointUsers, Dictionary<bool, List<SheetPlayer>> sheetPlayers, HistoricalImportReport counts, CancellationToken ct)
    {
        var matchPhases = WaypointIds(group, null);
        var rowUsers = sheetPlayers.Values.SelectMany(p => p).Select(p => p.UserId).Distinct().ToList();
        var placeholders = (await _context.Users.Where(u => rowUsers.Contains(u.Id) && u.IsDummyUser).Select(u => u.Id).ToListAsync(ct)).ToHashSet();
        foreach (var phase in new[] { false, true })
        {
            var phaseWaypointUsers = waypointUsers[phase];
            if (phaseWaypointUsers.Count == 0)
                continue;
            var sheet = sheetPlayers[phase];
            var unmatchedRows = sheet.Where(s => !phaseWaypointUsers.Contains(s.UserId)).ToList();
            foreach (var row in unmatchedRows)
                Warn(counts, $"{group.SourceId} {Phase(phase)}: {row.Gamertag} matches no Xbox account of the season's matches");
            if (unmatchedRows.Count == 0)
                continue;
            await SuggestForPhase(phase, matchPhases, sheet, unmatchedRows, placeholders, season, teams, counts, ct);
        }
    }

    /// <summary>The phase's Xbox accounts no sheet row matched, as the unmatched placeholder rows of their teams.</summary>
    private async Task SuggestForPhase(bool phase, Dictionary<Guid, bool> matchPhases, List<SheetPlayer> sheet, List<SheetPlayer> unmatchedRows, HashSet<int> placeholders, Season season, SeasonTeams teams, HistoricalImportReport counts, CancellationToken ct)
    {
        var sheetUserIds = sheet.Select(s => s.UserId).ToHashSet();
        var teamOfUser = sheet.Where(s => !string.IsNullOrWhiteSpace(s.TeamName))
            .GroupBy(s => s.UserId).ToDictionary(g => g.Key, g => g.First().TeamName!);
        var phaseIds = matchPhases.Where(m => m.Value == phase).Select(m => m.Key).ToList();
        var players = await _context.HaloMatchParticipants.Where(p => phaseIds.Contains(p.MatchID))
            .Select(p => new PhasePlayer(p.MatchID, p.TeamID, p.XboxUserID, p.XboxUser.User != null ? (int?)p.XboxUser.User.Id : null))
            .ToListAsync(ct);
        var unmatchedAccounts = players.Where(p => p.UserId is null || !sheetUserIds.Contains(p.UserId.Value))
            .Select(p => p.XboxUserID).Distinct().ToList();
        foreach (var xuid in unmatchedAccounts)
        {
            if (TeamOfAccount(xuid, players, teamOfUser) is { } team)
                await SuggestFor(xuid, unmatchedRows.Where(r => string.Equals(r.TeamName, team, StringComparison.OrdinalIgnoreCase)), placeholders, season, teams, counts, ct);
        }
        await _context.SaveChangesAsync(ct);
    }

    /// <summary>A player of a phase's Waypoint matches, with the user of their Xbox account, if any.</summary>
    private sealed record PhasePlayer(Guid MatchID, int TeamID, long XboxUserID, int? UserId);

    /// <summary>An Xbox account's team: the sheet team most of its teammates in the phase's matches are on; null for none.</summary>
    private static string? TeamOfAccount(long xuid, List<PhasePlayer> players, Dictionary<int, string> teamOfUser)
        => players.Where(p => p.XboxUserID == xuid)
            .SelectMany(p => players.Where(o => o.MatchID == p.MatchID && o.TeamID == p.TeamID && o.XboxUserID != xuid))
            .Where(o => o.UserId is not null && teamOfUser.ContainsKey(o.UserId.Value))
            .Select(o => teamOfUser[o.UserId!.Value])
            .GroupBy(t => t, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .FirstOrDefault()?.Key;

    /// <summary>The account as each unmatched placeholder row of its team, suggested for a sysadmin (RosterMatch).</summary>
    private async Task SuggestFor(long xuid, IEnumerable<SheetPlayer> rows, HashSet<int> placeholders, Season season, SeasonTeams teams, HistoricalImportReport counts, CancellationToken ct)
    {
        foreach (var row in rows)
        {
            if (!placeholders.Contains(row.UserId))
                continue;
            if (await _matching.ClaimAsync(GamertagClaimKind.RosterMatch, xuid, row.Gamertag, row.UserId, season.SeasonID, teams.Find(row.TeamName)?.TeamID, evenIfRejected: false, ct) is { } claim)
            {
                counts.SuggestionsCreated++;
                _provenance.Created(claim, row.Origin, $"{row.Gamertag}'s stat row and Xbox account {xuid}'s Waypoint games put them on the same team");
            }
        }
    }

    /// <summary>
    /// Each tier's title goes to its team (one the season's teams, made by <see cref="UpsertTeams"/>) through the season
    /// (<see cref="Season.RecordArchivedChampions"/>), as a title won in the app does: a row per player on the record's roster, its
    /// captain flagged. The roster's players are on the team, and the captain is its captain.
    /// </summary>
    private async Task<HashSet<string>> ImportChampionships(SeasonGroup group, Season season, List<GameVersion> gameVersions, PlayerResolver resolver, SeasonTeams teams, HistoricalImportReport counts, CancellationToken ct)
    {
        var tiers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tier in group.Championships.GroupBy(c => c.Tier.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            tiers.Add(tier.Key);
            var championship = tier.First();
            foreach (var other in tier.Skip(1))
                Skip(counts, $"{group.SourceId} {tier.Key} champions: a second title for the tier ({other.Team})");
            var team = teams.Find(championship.Team);
            if (team is null)
            {
                Skip(counts, $"{group.SourceId} {tier.Key} champions: no team named");
                continue;
            }
            var (roster, captain) = ChampionRoster(group, championship, team);
            var members = new List<ChampionMember>();
            foreach (var gamertag in roster)
            {
                var userId = (await resolver.Resolve(gamertag, null, ct, championship.Origin)).UserId;
                if (members.Any(m => m.UserID == userId))
                {
                    Skip(counts, $"{group.SourceId} {tier.Key} champions: {gamertag} is listed twice for one player");
                    continue;
                }
                var isCaptain = captain is not null && HistoricalKeys.Normalize(captain) == HistoricalKeys.Normalize(gamertag);
                members.Add(new ChampionMember(userId, HistoricalKeys.CleanGamertag(gamertag), isCaptain));
                teams.Join(team.TeamName, userId, championship.Origin, $"On {team.TeamName}'s {tier.Key} title as {gamertag}");
                if (isCaptain)
                    teams.Captains[team.TeamID] = userId;
            }
            var slug = HistoricalKeys.GameVersionSlug(championship.Game);
            var gameVersionId = gameVersions.FirstOrDefault(g => g.Slug == slug)?.GameVesionID;
            var changes = season.RecordArchivedChampions(tier.Key, team, members, gameVersionId);
            NoteTitles(season, tier.Key, team, championship.Origin);
            await _context.SaveChangesAsync(ct);
            counts.ChampionshipsInserted += changes.Inserted;
            counts.ChampionshipsUpdated += changes.Updated;
            counts.ChampionshipsRemoved += changes.Removed;
        }
        return tiers;
    }

    /// <summary>The title's roster and captain: the record's, or, when it lists no one, those the season's sheets give the team.</summary>
    private static (List<string> Roster, string? Captain) ChampionRoster(SeasonGroup group, ArchiveChampionship championship, Team team)
    {
        var roster = championship.Roster.Where(Parsing.SeasonStatsParser.IsPlayerTag).ToList();
        var captain = Parsing.SeasonStatsParser.IsPlayerTag(championship.Captain) ? championship.Captain : null;
        if (roster.Count != 0)
            return (roster, captain);
        var matchingTeams = group.Entries.SelectMany(e => e.Teams)
            .Where(t => string.Equals(CleanTeamName(t.TeamName), team.TeamName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(t.TeamName.Trim(), championship.Team.Trim(), StringComparison.OrdinalIgnoreCase))
            .ToList();
        captain ??= matchingTeams.Select(t => t.Captain).FirstOrDefault(Parsing.SeasonStatsParser.IsPlayerTag);
        if (captain is not null)
            roster.Add(captain);
        roster.AddRange(matchingTeams.SelectMany(t => t.Roster).Where(Parsing.SeasonStatsParser.IsPlayerTag));
        return (roster, captain);
    }

    /// <summary>
    /// The season's awards (<see cref="Season.RecordArchivedAwards"/>), in its sheets' order: a player's goes to the player
    /// (and the team the sheet names, one of the season's), a team's to the team. A team's award whose team the season
    /// doesn't have is left out. A season the archive gives no awards keeps none.
    /// </summary>
    private async Task ImportAwards(SeasonGroup group, Season season, PlayerResolver resolver, SeasonTeams teams, HistoricalImportReport counts, CancellationToken ct)
    {
        var winners = new List<(SeasonAwardWinner Winner, ArchiveOrigin? Origin)>();
        foreach (var award in group.Entries.SelectMany(e => e.Awards))
        {
            if (award.IsTeam)
            {
                if (teams.Find(award.Winner) is { } team)
                    winners.Add((new SeasonAwardWinner(award.Name, team.TeamName, null, team, award.Value), award.Origin));
                else
                    Skip(counts, $"{group.SourceId} award {award.Name}: no team {award.Winner} in the season");
                continue;
            }
            if (!Parsing.SeasonStatsParser.IsPlayerTag(award.Winner))
                continue;
            var userId = (await resolver.Resolve(award.Winner, null, ct, award.Origin)).UserId;
            winners.Add((new SeasonAwardWinner(award.Name, HistoricalKeys.CleanGamertag(award.Winner), userId, teams.Find(award.Team), award.Value), award.Origin));
        }
        // Saved with the season's rosters next
        var changes = season.RecordArchivedAwards([.. winners.Select(w => w.Winner)]);
        foreach (var (winner, origin) in winners)
            if (season.Awards.FirstOrDefault(a => a.IsFor(winner.Name, winner.WinnerName)) is { } given)
                _provenance.Read(given, origin, $"{winner.Name}: {winner.WinnerName}");
        counts.AwardsInserted += changes.Inserted;
        counts.AwardsUpdated += changes.Updated;
        counts.AwardsRemoved += changes.Removed;
    }

    private static string Phase(bool playoffs) => playoffs ? "playoffs" : "regular season";
    private static int Int(decimal? value) => value is null ? 0 : (int)Math.Round(value.Value);
    private static int? IntOrNull(decimal? value) => value is null ? null : (int)Math.Round(value.Value);
    private static decimal? Dec(decimal? value, int places) => value is null ? null : Math.Round(value.Value, places);

    private void Warn(HistoricalImportReport report, string warning)
    {
        _logger.LogWarning("Historical import: {Warning}", warning);
        report.Warnings.Add(warning);
    }

    private void Skip(HistoricalImportReport report, string reason)
    {
        LogSkipped(_logger, reason);
        report.Skipped.Add(reason);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Historical import skipped: {Reason}")]
    private static partial void LogSkipped(ILogger logger, string reason);

    private static void Add(HistoricalImportReport report, HistoricalImportReport season)
    {
        report.SeasonsCreated += season.SeasonsCreated;
        report.SeasonsUpdated += season.SeasonsUpdated;
        report.MatchmakingSeasonsCreated += season.MatchmakingSeasonsCreated;
        report.MatchmakingSeasonsUpdated += season.MatchmakingSeasonsUpdated;
        report.TeamsCreated += season.TeamsCreated;
        report.TeamsRemoved += season.TeamsRemoved;
        report.StatsRemoved += season.StatsRemoved;
        report.ChampionshipsRemoved += season.ChampionshipsRemoved;
        report.StatsInserted += season.StatsInserted;
        report.StatsUpdated += season.StatsUpdated;
        report.LadderRanksInserted += season.LadderRanksInserted;
        report.LadderRanksUpdated += season.LadderRanksUpdated;
        report.LadderRanksRemoved += season.LadderRanksRemoved;
        report.SeasonMatchesCreated += season.SeasonMatchesCreated;
        report.GamesLinked += season.GamesLinked;
        report.SeasonMatchesRemoved += season.SeasonMatchesRemoved;
        report.RecordedGamesImported += season.RecordedGamesImported;
        report.RecordedGamesSkippedAsWaypoint += season.RecordedGamesSkippedAsWaypoint;
        report.RecordedGamesRemoved += season.RecordedGamesRemoved;
        report.ManualReplacedByWaypoint += season.ManualReplacedByWaypoint;
        report.ChampionshipsInserted += season.ChampionshipsInserted;
        report.ChampionshipsUpdated += season.ChampionshipsUpdated;
        report.AwardsInserted += season.AwardsInserted;
        report.AwardsUpdated += season.AwardsUpdated;
        report.AwardsRemoved += season.AwardsRemoved;
        report.DummyUsersCreated += season.DummyUsersCreated;
        report.SuggestionsCreated += season.SuggestionsCreated;
        report.MissingMatches.AddRange(season.MissingMatches);
        report.Skipped.AddRange(season.Skipped);
        report.Warnings.AddRange(season.Warnings);
    }
}
