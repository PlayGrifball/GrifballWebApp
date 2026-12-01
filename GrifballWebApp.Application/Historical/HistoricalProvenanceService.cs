using System.Globalization;
using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Domain.Archive;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.Historical;

/// <summary>A row of where the historical import got something from (<see cref="HistoricalProvenance"/>), with its source's
/// title and links: the workbook, and the cells themselves when the source is one Google Sheets tab.</summary>
public sealed record HistoricalProvenanceDto
{
    public required long HistoricalProvenanceID { get; init; }
    public required string Entity { get; init; }
    public required string EntityKey { get; init; }
    public required HistoricalProvenanceKind Kind { get; init; }
    public required DateTime RecordedAt { get; init; }
    public int? HistoricalImportJobID { get; init; }
    public int? HistoricalSourceSnapshotID { get; init; }
    public required string SourceID { get; init; }
    public string? SourceTitle { get; init; }
    /// <summary>The link people open (the workbook, the page).</summary>
    public string? SourceUrl { get; init; }
    public string? Sheet { get; init; }
    public string? Cells { get; init; }
    /// <summary>The cells in Google Sheets, when the source is one tab of it (its gid known) and the row names them.</summary>
    public string? CellsUrl { get; init; }
    public string? Value { get; init; }
    public string? Detail { get; init; }
}

/// <summary>The pages that say where what they show came from.</summary>
public enum SourcePage
{
    Season,
    MatchmakingSeason,
    Team,
    SeasonMatch,
    Match,
    User,
}

/// <summary>A cell (or row of cells) of the archive behind something a page shows: <see cref="HistoricalProvenanceDto"/> as
/// everyone may read it.</summary>
public sealed record PageSourceDto
{
    public required long HistoricalProvenanceID { get; init; }
    public required string Entity { get; init; }
    public required string EntityKey { get; init; }
    public required HistoricalProvenanceKind Kind { get; init; }
    public required string SourceID { get; init; }
    public string? SourceTitle { get; init; }
    public string? SourceUrl { get; init; }
    public string? Sheet { get; init; }
    public string? Cells { get; init; }
    public string? CellsUrl { get; init; }
    public string? Value { get; init; }
    /// <summary>Why the import did what it did. Never given for a change: a merge's names the accounts' login names.</summary>
    public string? Detail { get; init; }
}

/// <summary>A page's sources, a page of them at a time.</summary>
public sealed record PageSourcesDto
{
    /// <summary>How many rows the page has in all.</summary>
    public required int Total { get; init; }
    public required List<PageSourceDto> Rows { get; init; }
}

/// <summary>
/// Reads where the historical import got its rows from (<see cref="HistoricalProvenance"/>): for the site's pages, what each
/// shows (<see cref="ForPage"/>, everyone's); for sysadmins tracking bad data back to its sheet, an entity's rows (a user's
/// with those of the placeholders merged into them) and what one source or tab made.
/// </summary>
public class HistoricalProvenanceService(IApplicationDbContext context, SeasonVisibility visibility)
{
    /// <summary>The most rows one lookup returns.</summary>
    public const int MaxRows = 500;
    /// <summary>The longest merge chain followed back from a user (a placeholder merged into one merged into another).</summary>
    private const int MaxMergeDepth = 10;
    /// <summary>The most entity keys one statement asks for.</summary>
    private const int KeyBatch = 500;

    /// <summary>The entities of one type that a page shows.</summary>
    private sealed record Scope(string Entity, List<string> Keys);

    /// <summary>
    /// Where what a page shows came from: the rows of its own entity first, then of what it lists (a season's teams and
    /// matches, a team's roster, a player's stats), a page at a time. Only of seasons <paramref name="viewer"/> may see; null
    /// when there is no such page for them (a player or Halo match nothing is recorded for just has no rows). A <paramref name="take"/> of 0 only counts.
    /// </summary>
    public async Task<PageSourcesDto?> ForPage(SourcePage page, string key, SeasonViewer viewer, int skip, int take, CancellationToken ct)
    {
        if (await Scopes(page, key.Trim(), viewer, ct) is not { } scopes)
            return null;
        skip = Math.Max(0, skip);
        take = Math.Clamp(take, 0, MaxRows);
        var total = 0;
        var rows = new List<HistoricalProvenance>();
        foreach (var scope in scopes)
        {
            foreach (var batch in scope.Keys.Chunk(KeyBatch))
            {
                var query = context.HistoricalProvenance.AsNoTracking().Where(p => p.Entity == scope.Entity && batch.Contains(p.EntityKey));
                var count = await query.CountAsync(ct);
                total += count;
                if (rows.Count < take && skip < count)
                    rows.AddRange(await query
                        .OrderBy(p => p.EntityKey).ThenBy(p => p.Kind).ThenBy(p => p.SourceID).ThenBy(p => p.Sheet).ThenBy(p => p.Cells)
                        .ThenBy(p => p.HistoricalProvenanceID)
                        .Skip(skip).Take(take - rows.Count)
                        .ToListAsync(ct));
                skip = Math.Max(0, skip - count);
            }
        }
        var found = await Dtos(rows, ct);
        return new PageSourcesDto
        {
            Total = total,
            Rows = [.. found.Select(d => new PageSourceDto
            {
                HistoricalProvenanceID = d.HistoricalProvenanceID,
                Entity = d.Entity,
                EntityKey = d.EntityKey,
                Kind = d.Kind,
                SourceID = d.SourceID,
                SourceTitle = d.SourceTitle,
                SourceUrl = d.SourceUrl,
                Sheet = d.Sheet,
                Cells = d.Cells,
                CellsUrl = d.CellsUrl,
                Value = d.Value,
                Detail = d.Kind == HistoricalProvenanceKind.Changed ? null : d.Detail,
            })],
        };
    }

    /// <summary>What a page shows, its own entity first; null when there is no such page for the viewer.</summary>
    private async Task<List<Scope>?> Scopes(SourcePage page, string key, SeasonViewer viewer, CancellationToken ct)
    {
        if (page == SourcePage.Match)
            return Guid.TryParse(key, out var matchID) ? await MatchScopes(matchID, viewer, ct) : null;
        if (!int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
            return null;
        return page switch
        {
            SourcePage.Season => await SeasonScopes(id, viewer, ct),
            SourcePage.MatchmakingSeason => await MatchmakingSeasonScopes(id, ct),
            SourcePage.Team => await TeamScopes(id, viewer, ct),
            SourcePage.SeasonMatch => await SeasonMatchScopes(id, viewer, ct),
            SourcePage.User => await UserScopes(id, viewer, ct),
            _ => null,
        };
    }

    private async Task<List<Scope>?> SeasonScopes(int seasonID, SeasonViewer viewer, CancellationToken ct)
    {
        if (!await visibility.CanSeeSeason(seasonID, viewer, ct))
            return null;
        var season = context.Seasons.Where(s => s.SeasonID == seasonID);
        return
        [
            new(nameof(Domain.League.Season), [Key(seasonID)]),
            new(nameof(Domain.League.SeasonAward), await KeysOf(season.SelectMany(s => s.Awards).Select(a => a.SeasonAwardID), ct)),
            new(nameof(Domain.League.PlayerChampionship), await KeysOf(season.SelectMany(s => s.PlayerChampionships).Select(c => c.PlayerChampionshipID), ct)),
            new(nameof(Domain.League.Team), await KeysOf(context.Teams.Where(t => t.SeasonID == seasonID).Select(t => t.TeamID), ct)),
            new(nameof(Domain.League.TeamPlayer), await KeysOf(context.Teams.Where(t => t.SeasonID == seasonID).SelectMany(t => t.TeamPlayers).Select(p => p.TeamPlayerID), ct)),
            new(nameof(Domain.League.SeasonMatch), await KeysOf(context.SeasonMatches.Where(m => m.SeasonID == seasonID).Select(m => m.SeasonMatchID), ct)),
            new(nameof(Domain.League.PlayerSeasonStat), await KeysOf(context.PlayerSeasonStats.Where(p => p.SeasonID == seasonID).Select(p => p.PlayerSeasonStatID), ct)),
            new(nameof(RecordedGame), await KeysOf(context.RecordedGames.Where(g => g.SeasonID == seasonID).Select(g => g.RecordedGameID), ct)),
        ];
    }

    private async Task<List<Scope>?> MatchmakingSeasonScopes(int id, CancellationToken ct)
    {
        if (!await context.MatchmakingSeasons.AnyAsync(s => s.MatchmakingSeasonID == id, ct))
            return null;
        return
        [
            new(nameof(Domain.LateLeague.MatchmakingSeason), [Key(id)]),
            new(nameof(Domain.LateLeague.MatchmakingLadderRank), await KeysOf(context.MatchmakingLadderRanks.Where(r => r.MatchmakingSeasonID == id).Select(r => r.MatchmakingLadderRankID), ct)),
            new(nameof(Domain.LateLeague.MatchmakingPlayerStat), await KeysOf(context.MatchmakingPlayerStats.Where(p => p.MatchmakingSeasonID == id).Select(p => p.MatchmakingPlayerStatID), ct)),
            new(nameof(Domain.LateLeague.MatchedMatch), await KeysOf(context.MatchedMatches.Where(m => m.MatchmakingSeasonID == id).Select(m => m.Id), ct)),
        ];
    }

    private async Task<List<Scope>?> TeamScopes(int teamID, SeasonViewer viewer, CancellationToken ct)
    {
        if (!await visibility.CanSeeTeam(teamID, viewer, ct))
            return null;
        var team = context.Teams.Where(t => t.TeamID == teamID);
        var seasonID = await team.Select(t => t.SeasonID).FirstAsync(ct);
        var season = context.Seasons.Where(s => s.SeasonID == seasonID);
        return
        [
            new(nameof(Domain.League.Team), [Key(teamID)]),
            new(nameof(Domain.League.TeamPlayer), await KeysOf(team.SelectMany(t => t.TeamPlayers).Select(p => p.TeamPlayerID), ct)),
            new(nameof(Domain.League.SeasonMatch), await KeysOf(context.SeasonMatches.Where(m => m.HomeTeamID == teamID || m.AwayTeamID == teamID).Select(m => m.SeasonMatchID), ct)),
            new(nameof(Domain.League.PlayerSeasonStat), await KeysOf(context.PlayerSeasonStats.Where(p => p.TeamID == teamID).Select(p => p.PlayerSeasonStatID), ct)),
            new(nameof(Domain.League.PlayerChampionship), await KeysOf(season.SelectMany(s => s.PlayerChampionships).Where(c => c.TeamID == teamID).Select(c => c.PlayerChampionshipID), ct)),
            new(nameof(Domain.League.SeasonAward), await KeysOf(season.SelectMany(s => s.Awards).Where(a => a.TeamID == teamID).Select(a => a.SeasonAwardID), ct)),
        ];
    }

    private async Task<List<Scope>?> SeasonMatchScopes(int seasonMatchID, SeasonViewer viewer, CancellationToken ct)
    {
        if (!await visibility.CanSeeSeasonMatch(seasonMatchID, viewer, ct))
            return null;
        var series = await context.SeasonSeriesGames.Where(g => g.SeasonMatchID == seasonMatchID)
            .Select(g => new { g.MatchID, g.RecordedGameID }).ToListAsync(ct);
        var recorded = series.Where(g => g.RecordedGameID != null).Select(g => g.RecordedGameID!.Value).Distinct().Order().ToList();
        var games = context.RecordedGames.Where(g => recorded.Contains(g.RecordedGameID));
        return
        [
            new(nameof(Domain.League.SeasonMatch), [Key(seasonMatchID)]),
            new(nameof(RecordedGame), [.. recorded.Select(Key)]),
            new(nameof(RecordedGameTeam), await KeysOf(games.SelectMany(g => g.Teams).Select(t => t.RecordedGameTeamID), ct)),
            new(nameof(RecordedGameParticipant), await KeysOf(context.RecordedGameLines.Where(l => recorded.Contains(l.RecordedGameID)).Select(l => l.RecordedGameParticipantID), ct)),
            new(nameof(Domain.Halo.Match), [.. series.Where(g => g.MatchID != null).Select(g => g.MatchID!.Value.ToString()).Distinct()]),
        ];
    }

    /// <summary>A Halo match's: none of one a season the viewer may not see plays.</summary>
    private async Task<List<Scope>?> MatchScopes(Guid matchID, SeasonViewer viewer, CancellationToken ct)
    {
        var seasonMatches = await context.SeasonSeriesGames.Where(g => g.MatchID == matchID).Select(g => g.SeasonMatchID).ToListAsync(ct);
        foreach (var seasonMatchID in seasonMatches)
        {
            if (!await visibility.CanSeeSeasonMatch(seasonMatchID, viewer, ct))
                return null;
        }
        return [new(nameof(Domain.Halo.Match), [matchID.ToString()])];
    }

    private async Task<List<Scope>> UserScopes(int userID, SeasonViewer viewer, CancellationToken ct)
    {
        var seasons = visibility.Visible(viewer);
        var visible = context.Seasons.Where(s => seasons.Any(v => v.SeasonID == s.SeasonID));
        List<string> users = [Key(userID), .. (await MergedInto(userID, ct)).Order().Select(Key)];
        return
        [
            new(nameof(Domain.Players.User), users),
            new(nameof(Domain.League.PlayerChampionship), await KeysOf(visible.SelectMany(s => s.PlayerChampionships).Where(c => c.UserID == userID).Select(c => c.PlayerChampionshipID), ct)),
            new(nameof(Domain.League.SeasonAward), await KeysOf(visible.SelectMany(s => s.Awards).Where(a => a.UserID == userID).Select(a => a.SeasonAwardID), ct)),
            new(nameof(Domain.League.TeamPlayer), await KeysOf(context.Teams.Where(t => seasons.Any(s => s.SeasonID == t.SeasonID))
                .SelectMany(t => t.TeamPlayers).Where(p => p.UserID == userID).Select(p => p.TeamPlayerID), ct)),
            new(nameof(Domain.League.PlayerSeasonStat), await KeysOf(context.PlayerSeasonStats
                .Where(p => p.UserID == userID && seasons.Any(s => s.SeasonID == p.SeasonID)).Select(p => p.PlayerSeasonStatID), ct)),
            new(nameof(Domain.LateLeague.MatchmakingLadderRank), await KeysOf(context.MatchmakingLadderRanks.Where(r => r.UserID == userID).Select(r => r.MatchmakingLadderRankID), ct)),
            new(nameof(Domain.LateLeague.MatchmakingPlayerStat), await KeysOf(context.MatchmakingPlayerStats.Where(p => p.UserID == userID).Select(p => p.MatchmakingPlayerStatID), ct)),
            new(nameof(RecordedGameParticipant), await KeysOf(context.RecordedGameLines
                .Where(l => l.UserID == userID && context.RecordedGames.Any(g => g.RecordedGameID == l.RecordedGameID
                    && (g.SeasonID == null || seasons.Any(s => s.SeasonID == g.SeasonID))))
                .Select(l => l.RecordedGameParticipantID), ct)),
        ];
    }

    private static string Key(int id) => id.ToString(CultureInfo.InvariantCulture);

    private static async Task<List<string>> KeysOf(IQueryable<int> ids, CancellationToken ct)
        => [.. (await ids.ToListAsync(ct)).Order().Select(Key)];

    /// <summary>
    /// <paramref name="entity"/> <paramref name="key"/>'s rows, the cells that made it first, then the ones the latest run read
    /// it from, then the changes. A user's include the rows of every user merged into them (the placeholders the import
    /// made, which a merge folds into the real account).
    /// </summary>
    public async Task<List<HistoricalProvenanceDto>> ForEntity(string entity, string key, CancellationToken ct)
    {
        (entity, key) = (entity.Trim(), key.Trim());
        var keys = new List<string> { key };
        if (entity == nameof(Domain.Players.User) && int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var userID))
            keys.AddRange((await MergedInto(userID, ct)).Select(id => id.ToString(CultureInfo.InvariantCulture)));
        var rows = await context.HistoricalProvenance.AsNoTracking()
            .Where(p => p.Entity == entity && keys.Contains(p.EntityKey))
            .OrderBy(p => p.Kind).ThenBy(p => p.SourceID).ThenBy(p => p.Sheet).ThenBy(p => p.Cells).ThenBy(p => p.HistoricalProvenanceID)
            .Take(MaxRows)
            .ToListAsync(ct);
        return await Dtos(rows, ct);
    }

    /// <summary>What <paramref name="sourceID"/> (its <paramref name="sheet"/> only, when given) made and was read for, by
    /// entity and cells, a page at a time.</summary>
    public async Task<List<HistoricalProvenanceDto>> ForSource(string sourceID, string? sheet, int skip, int take, CancellationToken ct)
    {
        var query = context.HistoricalProvenance.AsNoTracking().Where(p => p.SourceID == sourceID);
        if (!string.IsNullOrWhiteSpace(sheet))
            query = query.Where(p => p.Sheet == sheet);
        var rows = await query
            .OrderBy(p => p.Sheet).ThenBy(p => p.Cells).ThenBy(p => p.Entity).ThenBy(p => p.EntityKey).ThenBy(p => p.HistoricalProvenanceID)
            .Skip(Math.Max(0, skip))
            .Take(Math.Clamp(take, 1, MaxRows))
            .ToListAsync(ct);
        return await Dtos(rows, ct);
    }

    /// <summary>Every user merged into <paramref name="userID"/>, directly or through another merged user, by merges still standing
    /// (an undone merge's placeholder is its own again).</summary>
    private async Task<List<int>> MergedInto(int userID, CancellationToken ct)
    {
        var found = new HashSet<int> { userID };
        var frontier = new List<int> { userID };
        for (var depth = 0; depth < MaxMergeDepth && frontier.Count > 0; depth++)
        {
            var targets = frontier;
            frontier = (await context.UserMerges.AsNoTracking().Where(Domain.Players.UserMerge.Standing).Where(m => targets.Contains(m.TargetUserID)).Select(m => m.SourceUserID).ToListAsync(ct))
                .Where(found.Add).ToList();
        }
        found.Remove(userID);
        return [.. found];
    }

    private async Task<List<HistoricalProvenanceDto>> Dtos(List<HistoricalProvenance> rows, CancellationToken ct)
    {
        // A count asks for no rows: no sources to read
        if (rows.Count == 0)
            return [];
        var sourceIDs = rows.Select(r => r.SourceID).Distinct().ToList();
        var found = await context.HistoricalSources.AsNoTracking().Where(s => sourceIDs.Contains(s.HistoricalSourceID))
            .Select(s => new { s.HistoricalSourceID, s.Title, s.Url, s.SheetKey, s.Gid, s.CsvSheetName, s.TabGids })
            .ToListAsync(ct);
        // Each source's tabs read once, not once a row
        var sources = found.ToDictionary(s => s.HistoricalSourceID, s => (Source: s, Tabs: HistoricalSource.TabGidsOf(s.TabGids)));
        return [.. rows.Select(r =>
        {
            var (source, tabs) = sources.GetValueOrDefault(r.SourceID);
            return new HistoricalProvenanceDto
            {
                HistoricalProvenanceID = r.HistoricalProvenanceID,
                Entity = r.Entity,
                EntityKey = r.EntityKey,
                Kind = r.Kind,
                RecordedAt = r.RecordedAt,
                HistoricalImportJobID = r.HistoricalImportJobID,
                HistoricalSourceSnapshotID = r.HistoricalSourceSnapshotID,
                SourceID = r.SourceID,
                SourceTitle = source?.Title,
                SourceUrl = source?.Url,
                Sheet = r.Sheet,
                Cells = r.Cells,
                CellsUrl = source is null ? null : CellsUrl(source.SheetKey, source.Gid, source.CsvSheetName, r.Sheet, r.Cells, tabs),
                Value = r.Value,
                Detail = r.Detail,
            };
        })];
    }

    /// <summary>
    /// The cells in Google Sheets: a source that is one tab by its gid (the tab the row names); a whole workbook by the gid of the
    /// row's tab among <paramref name="tabGids"/> (HistoricalSource.TabGids, listed with the Sheets API, read with TabGidsOf). Neither: none, and the row
    /// links the workbook (<see cref="HistoricalProvenanceDto.SourceUrl"/>).
    /// </summary>
    public static string? CellsUrl(string? sheetKey, string? gid, string? csvSheetName, string? sheet, string? cells, IReadOnlyDictionary<string, string>? tabGids = null)
    {
        if (csvSheetName is not null && sheet is not null && !string.Equals(csvSheetName.Trim(), sheet.Trim(), StringComparison.OrdinalIgnoreCase))
            return null;
        gid ??= sheet is null ? null : HistoricalSource.GidAmong(tabGids, sheet);
        if (string.IsNullOrWhiteSpace(sheetKey) || string.IsNullOrWhiteSpace(gid) || string.IsNullOrWhiteSpace(cells))
            return null;
        return $"https://docs.google.com/spreadsheets/d/{Uri.EscapeDataString(sheetKey)}/edit#gid={Uri.EscapeDataString(gid)}&range={Uri.EscapeDataString(cells)}";
    }
}
