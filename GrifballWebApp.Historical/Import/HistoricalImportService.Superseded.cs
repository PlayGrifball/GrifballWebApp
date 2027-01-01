using GrifballWebApp.Application.Queries;
using GrifballWebApp.Domain.Archive;
using Microsoft.Extensions.Logging;
using GrifballWebApp.Domain.League;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Historical.Import;

public partial class HistoricalImportService
{
    /// <summary>
    /// A season several of whose sheets once made seasons of their own, now made one (its entries share a name): the
    /// imported seasons keyed by its other entries' sheets are leftovers, whatever they have. Each goes with its teams,
    /// rosters, titles, awards and season matches, which the merged season has again, under the guardrail like any
    /// season's removals, unless anything else points at it (stats, signups, VODs, recorded games, claims): then it stays
    /// and the report says why.
    /// </summary>
    /// <returns>The groups a leftover stays for. On a dry run, the leftovers that would go are noted
    /// (<see cref="DryRunState.Leftovers"/>), for each season's import to take away again.</returns>
    private async Task<List<string>> RetireSupersededSeasons(Dictionary<string, SeasonGroup> groups, HashSet<string> archiveKeys, HistoricalImportReport report, HistoricalImportRunOptions options, CancellationToken ct)
    {
        var blocked = new List<string>();
        // Retired, or on a dry run would be
        var gone = new Dictionary<int, Leftover>();
        var candidates = groups.Where(g => !g.Value.IsMatchmaking)
            .Select(g => (g.Key, Group: g.Value, Keys: AllKeys(g.Value)
                .Where(k => !archiveKeys.Contains(k)).Distinct(StringComparer.OrdinalIgnoreCase).ToList()))
            .Where(c => c.Keys.Count > 0).ToList();
        if (candidates.Count == 0)
            return blocked;
        var allKeys = candidates.SelectMany(c => c.Keys).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var imported = await _context.Seasons.AsNoTracking()
            .Where(Season.ImportedFromArchive).Where(s => allKeys.Contains(s.HistoricalSourceID))
            .Select(s => new ImportedSheetSeason(s.SeasonID, s.HistoricalSourceID, s.SeasonName))
            .ToListAsync(ct);
        foreach (var (groupKey, group, keys) in candidates)
        {
            var leftovers = imported.Where(s => keys.Contains(s.Key, StringComparer.OrdinalIgnoreCase)).ToList();
            var allGone = true;
            foreach (var season in leftovers)
                if (!await RetireOnce(season, group, gone, report, options, ct))
                    allGone = false;
            if (!allGone)
                blocked.Add(groupKey);
        }
        if (options.DryRun)
            _rolledBack.Leftovers.AddRange(gone.Values);
        return blocked;
    }

    /// <summary>Retires the leftover unless <paramref name="gone"/> has it (another group lists it too).</summary>
    /// <returns>False when it stays.</returns>
    private async Task<bool> RetireOnce(ImportedSheetSeason season, SeasonGroup merged, Dictionary<int, Leftover> gone, HistoricalImportReport report, HistoricalImportRunOptions options, CancellationToken ct)
    {
        if (gone.ContainsKey(season.SeasonID))
            return true;
        var leftover = await RetireSupersededSeason(season, merged, report, options, ct);
        if (leftover is null)
            return false;
        gone.Add(season.SeasonID, leftover);
        return true;
    }

    /// <returns>The leftover, retired (on a dry run, one that would be); null when it stays.</returns>
    private async Task<Leftover?> RetireSupersededSeason(ImportedSheetSeason season, SeasonGroup merged, HistoricalImportReport report, HistoricalImportRunOptions options, CancellationToken ct)
    {
        var leftover = new Leftover(season.SeasonID, await RecordedGamesComeBack(season.SeasonID, merged, ct));
        string[] ignoredUses = leftover.GamesComeBack ? ["season matches", "recorded games"] : ["season matches"];
        var outcome = await RetireSeason(new SeasonRetirement(season.SeasonID, season.Key, season.Name, $"it is part of {merged.SeasonName} now", ignoredUses),
            removal => RemoveSupersededSeason(leftover, removal, ct), report, options, ct);
        return outcome == RetireOutcome.Kept ? null : leftover;
    }

    private async Task<HistoricalImportReport> RemoveSupersededSeason(Leftover leftover, HistoricalSeasonRemoval removal, CancellationToken ct)
    {
        if (leftover.GamesComeBack)
            await DetachRecordedGamesOf(leftover.SeasonID, ct);
        return await RemoveSeasonWithItsSchedule(leftover.SeasonID, removal, ct);
    }

    /// <summary>
    /// A dry run rolled each retirement back, so the leftovers still hold names and games a real run has freed by now:
    /// every one is taken away again inside each season's own transaction, which the dry run rolls back too. A real run
    /// has none here. What they remove is in the report already.
    /// </summary>
    private async Task TakeAwayRolledBackLeftovers(CancellationToken ct)
    {
        foreach (var leftover in _rolledBack.Leftovers)
        {
            // Its removal is measured again only to be dropped
            await RemoveSupersededSeason(leftover, new HistoricalSeasonRemoval { SeasonKey = "" }, ct);
            _context.ChangeTracker.Clear();
        }
    }

    /// <summary>On a dry run, notes the season as its import leaves it, before it is rolled back: what a real run's later
    /// retirements find.</summary>
    private async Task NoteForDryRun(Season season, string key, HistoricalImportRunOptions options, CancellationToken ct)
    {
        if (options.DryRun)
            _rolledBack.Seasons.Add(new ImportedLeagueSeason(season.SeasonID, key, season.SeasonName, season.LeagueID,
                await _context.PlayerSeasonStats.AnyAsync(s => s.SeasonID == season.SeasonID, ct)));
    }

    /// <summary>The season with its teams, rosters, titles, awards, season matches and any stat rows left.</summary>
    private async Task<HistoricalImportReport> RemoveSeasonWithItsSchedule(int seasonID, HistoricalSeasonRemoval removal, CancellationToken ct)
    {
        var counts = new HistoricalImportReport();
        var season = await _context.Seasons.WithChampionships().WithAwards().SingleAsync(s => s.SeasonID == seasonID, ct);
        removal.TeamsBefore = await _context.Teams.CountAsync(t => t.SeasonID == seasonID, ct);
        removal.TitlesBefore = season.PlayerChampionships.Count;
        removal.AwardsBefore = await _context.Seasons.Awards().CountAsync(a => a.SeasonID == seasonID && !a.GivenByStaff, ct);
        removal.MatchesBefore = await _context.SeasonMatches.CountAsync(m => m.SeasonID == seasonID, ct);
        await RemoveTeamsNoLongerThere(season, new SeasonTeams(), counts, ct);
        counts.SeasonMatchesRemoved = removal.MatchesBefore;
        (removal.TeamsRemoved, removal.TitlesRemoved, removal.AwardsRemoved, removal.MatchesRemoved) = (counts.TeamsRemoved, removal.TitlesBefore, counts.AwardsRemoved, removal.MatchesBefore);
        var stats = await _context.PlayerSeasonStats.Where(s => s.SeasonID == seasonID).ToListAsync(ct);
        removal.StatsBefore = removal.StatsRemoved = counts.StatsRemoved = stats.Count;
        _context.PlayerSeasonStats.RemoveRange(stats);
        _context.Seasons.Remove(season);
        await _context.SaveChangesAsync(ct);
        return counts;
    }

    /// <summary>
    /// An imported season whose sheet key the archive no longer has, while the sheet it was read from still gives other seasons
    /// (renamed or split: "Summer League 2011" is now "Summer League 2011 (Pro)" and "(Amateur)"), and a season of the DB the archive has, named as its name and a variant in brackets, is the same games: it goes
    /// with its stats and schedule, under the guardrail, unless anything else points at it. A sheet the archive no longer
    /// reads at all keeps its seasons: its source may only have failed to load.
    /// </summary>
    private async Task RetireRenamedSeasons(HashSet<string> archiveKeys, HashSet<string> everyKey, HistoricalImportReport report, HistoricalImportRunOptions options, CancellationToken ct)
    {
        var sheets = everyKey.Select(SheetOf).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var imported = await _context.Seasons.AsNoTracking().Where(Season.ImportedFromArchive)
            .Select(s => new ImportedLeagueSeason(s.SeasonID, s.HistoricalSourceID, s.SeasonName, s.LeagueID, null)).ToListAsync(ct);
        // A dry run rolled its imports back: the seasons it noted stand for what a real run has in the DB by now (a new
        // one, or one it renamed, adopted under another key or changed the stats of)
        var noted = _rolledBack.Seasons;
        imported.RemoveAll(s => noted.Exists(n => n.SeasonID == s.SeasonID));
        var current = imported.Concat(noted).Where(s => archiveKeys.Contains(s.Key)).ToList();
        foreach (var season in imported.Where(s => !everyKey.Contains(s.Key) && (options.Seasons is not { } only || only.Contains(s.Key)) && sheets.Contains(SheetOf(s.Key))))
        {
            var successor = current.Find(c => c.LeagueID == season.LeagueID && c.Name.StartsWith(season.Name + " (", StringComparison.OrdinalIgnoreCase));
            if (successor is null || !(successor.HasStats ?? await _context.PlayerSeasonStats.AnyAsync(s => s.SeasonID == successor.SeasonID, ct)))
                continue;
            var outcome = await RetireSeason(new SeasonRetirement(season.SeasonID, season.Key, season.Name, $"it is {successor.Name} now", ["stats", "season matches", "recorded games"]),
                async removal =>
                {
                    await DeleteRecordedGamesOf(season.SeasonID, ct);
                    return await RemoveSeasonWithItsSchedule(season.SeasonID, removal, ct);
                }, report, options, ct);
            // The review's counts leave the recorded games out, and list nothing of a season with no rows
            if (outcome == RetireOutcome.WouldRetire)
                Warn(report, $"{season.Key}: it is {successor.Name} now; applying this retires it, with its recorded games");
        }
    }

    /// <summary>A season key without its season part: the sheet it was read from.</summary>
    private static string SheetOf(string key) => key.Contains('#', StringComparison.Ordinal) ? key[..key.IndexOf('#', StringComparison.Ordinal)] : key;

    /// <summary>The leftover has recorded games, every one imported and one the merged season brings back by its key: the
    /// import makes them again in the merged season, so they need not keep the leftover.</summary>
    private async Task<bool> RecordedGamesComeBack(int seasonID, SeasonGroup merged, CancellationToken ct)
    {
        // A game entered by hand has no key to come back by (null), so it keeps the leftover
        var games = await _context.RecordedGames.AsNoTracking().Where(g => g.SeasonID == seasonID)
            .Select(g => g.Origin == RecordedGameOrigin.Manual ? null : g.SourceKey).ToListAsync(ct);
        var coming = (merged.RecordedGames ?? []).Select(g => g.SourceKey.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return games.Count > 0 && games.TrueForAll(key => coming.Contains(key!));
    }

    /// <summary>Its games go with it, out of their series as a game the archive dropped does: the successor has the same games under other keys, so none comes back to it.</summary>
    private async Task DeleteRecordedGamesOf(int seasonID, CancellationToken ct)
    {
        var games = await _context.RecordedGames.Where(g => g.SeasonID == seasonID)
            .Include(g => g.Teams).Include(g => g.Participants).Include(g => g.SeriesGame)
            .AsSplitQuery().ToListAsync(ct);
        foreach (var game in games)
        {
            if (game.SeriesGame is { } seriesGame)
                _context.Remove(seriesGame);
            _context.RemoveRecordedGame(game);
        }
    }

    /// <summary>Its games leave it, out of their series, to be the merged season's again when it imports them by their keys: none is deleted.</summary>
    private async Task DetachRecordedGamesOf(int seasonID, CancellationToken ct)
    {
        var games = await _context.RecordedGames.Where(g => g.SeasonID == seasonID).Include(g => g.SeriesGame).ToListAsync(ct);
        foreach (var game in games)
        {
            if (game.SeriesGame is { } seriesGame)
                _context.Remove(seriesGame);
            game.LeaveSeason();
        }
    }

    /// <summary>
    /// Retires an imported season that no archive season is now, in a transaction of its own and under the guardrail. It
    /// stays, and the report says why, when anything but <paramref name="retiring"/>.IgnoredUses points at it, when the guardrail
    /// stops it, or when it fails. <paramref name="remove"/> removes it (saving) and returns what to add to the report.
    /// </summary>
    /// <returns>Whether it is gone, would go (a dry run: it is rolled back) or stays.</returns>
    private async Task<RetireOutcome> RetireSeason(SeasonRetirement retiring, Func<HistoricalSeasonRemoval, Task<HistoricalImportReport>> remove, HistoricalImportReport report, HistoricalImportRunOptions options, CancellationToken ct)
    {
        var (seasonID, key, name, why, ignoredUses) = retiring;
        var used = (await UsesOf(seasonID, ct)).Except(ignoredUses).ToList();
        if (used.Count > 0)
        {
            Warn(report, $"{key}: {why}, but it has {string.Join(", ", used)}; left for a sysadmin");
            return RetireOutcome.Kept;
        }

        var removal = new HistoricalSeasonRemoval { SeasonKey = key, SeasonName = name };
        await using var transaction = await _context.Database.BeginTransactionAsync(ct);
        try
        {
            var counts = await remove(removal);
            removal.Stopped = !options.DryRun && options.Guardrail?.Exceeded(removal) == true;
            report.SeasonRemovals.Add(removal);
            if (options.DryRun || removal.Stopped)
            {
                await transaction.RollbackAsync(ct);
                _context.ChangeTracker.Clear();
                if (removal.Stopped)
                    Warn(report, $"{key}: stopped for review, retiring it would remove {removal.Summary}");
                if (removal.Stopped)
                    return RetireOutcome.Kept;
                // A dry run's totals say what it would do, as its season imports' do
                CountRetirement(report, counts, removal);
                return RetireOutcome.WouldRetire;
            }
            await transaction.CommitAsync(ct);
            _context.ChangeTracker.Clear();
            CountRetirement(report, counts, removal);
            return RetireOutcome.Retired;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            _context.ChangeTracker.Clear();
            _logger.LogError(ex, "Retiring the season {Season} failed and was rolled back", key);
            report.Errors.Add($"{key}: {ex.GetBaseException().Message}");
            return RetireOutcome.Kept;
        }
    }

    private static void CountRetirement(HistoricalImportReport report, HistoricalImportReport counts, HistoricalSeasonRemoval removal)
    {
        Add(report, counts);
        report.ChampionshipsRemoved += removal.TitlesRemoved;
        report.SeasonsRetired++;
    }

    /// <summary>The season to retire, and why: <paramref name="IgnoredUses"/> are the things pointing at it that do not keep it.</summary>
    private sealed record SeasonRetirement(int SeasonID, string Key, string? Name, string Why, string[] IgnoredUses);

    /// <summary>An imported season that may be a leftover: its sheet key and name.</summary>
    private sealed record ImportedSheetSeason(int SeasonID, string Key, string Name);

    /// <summary>An imported season as the rename retirement sees it. <paramref name="HasStats"/> is null when the DB says
    /// (a dry run notes it, its rows rolled back).</summary>
    private sealed record ImportedLeagueSeason(int SeasonID, string Key, string Name, int LeagueID, bool? HasStats);

    /// <summary>What a dry run rolled back that its later steps must see as done, as a real run has committed it by then.
    /// Empty on a real run. Each <see cref="Run"/> starts its own.</summary>
    private sealed class DryRunState
    {
        /// <summary>The merged seasons' leftovers that would go.</summary>
        public List<Leftover> Leftovers { get; } = [];
        /// <summary>The seasons imported, as their imports left them.</summary>
        public List<ImportedLeagueSeason> Seasons { get; } = [];

        /// <summary>The season would be gone, or be a season of the archive's, by the time of a real run's retirements.</summary>
        public bool Took(int seasonID) => Leftovers.Exists(l => l.SeasonID == seasonID) || Seasons.Exists(s => s.SeasonID == seasonID);
    }

    /// <summary>A merged season's leftover that goes; its recorded games are detached first when the merged season brings
    /// them back.</summary>
    private sealed record Leftover(int SeasonID, bool GamesComeBack);

    private enum RetireOutcome
    {
        Retired,
        WouldRetire,
        Kept,
    }
}
