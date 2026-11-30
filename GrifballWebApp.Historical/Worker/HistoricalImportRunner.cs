using GrifballWebApp.Domain.Archive;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using GrifballWebApp.Application.Historical;
using GrifballWebApp.Application.Historical.Vods;
using GrifballWebApp.Historical.Parsing;
using GrifballWebApp.Historical.Sources;
using Microsoft.Extensions.Logging;
using GrifballWebApp.Historical.Import;
using GrifballWebApp.Infrastructure;

namespace GrifballWebApp.Historical.Worker;

/// <summary>
/// Runs the worker's jobs of the sources (HistoricalImportWorker runs uploads itself):
/// <list type="bullet">
/// <item>Refresh: downloads the sources. A scheduled one queues a guarded import of the seasons the changed sources make
/// up, and nothing when none changed.</item>
/// <item>Preview: a dry run of importing every source's latest snapshot; each season's removals are listed. Applying it
/// imports those same snapshots.</item>
/// <item>Import: parses the snapshots (the job's, or each source's latest) and imports them, the guardrail stopping a
/// season that would remove too much when the job is guarded.</item>
/// </list>
/// HistoricalImportService stays the only importer; this only builds its input from the snapshots.
/// </summary>
public partial class HistoricalImportRunner
{
    private readonly GrifballContext _context;
    private readonly HistoricalSourceService _sources;
    private readonly IHistoricalImportService _import;
    private readonly HistoricalImportJobs _jobs;
    private readonly HistoricalGuardrailOptions _guardrail;
    private readonly ILogger<HistoricalImportRunner> _logger;
    private readonly VodService? _vods;

    /// <param name="context">The database: the jobs, the sources and their snapshots.</param>
    /// <param name="sources">The sources' downloads (a refresh) and snapshots (an import's input).</param>
    /// <param name="import">The importer, the only one.</param>
    /// <param name="jobs">The job queue: a scheduled refresh queues its import here.</param>
    /// <param name="guardrail">How much a guarded import may remove from a season before it stops for review.</param>
    /// <param name="logger">Each job's outcome.</param>
    /// <param name="vods">The VODs, found on each refresh and matched again after each import; null leaves them out.</param>
    public HistoricalImportRunner(GrifballContext context, HistoricalSourceService sources, IHistoricalImportService import, HistoricalImportJobs jobs,
        IOptions<HistoricalGuardrailOptions> guardrail, ILogger<HistoricalImportRunner> logger, VodService? vods = null)
    {
        _context = context;
        _sources = sources;
        _import = import;
        _jobs = jobs;
        _guardrail = guardrail.Value;
        _logger = logger;
        _vods = vods;
    }

    /// <summary>Runs the job the worker claimed as <paramref name="claim"/> (its start, which its moves carry).</summary>
    public async Task<HistoricalImportReport> Run(int jobId, DateTime claim, Func<HistoricalImportProgress, Task> progress, CancellationToken ct)
    {
        var job = await _context.HistoricalImportJobs.AsNoTracking().FirstAsync(j => j.HistoricalImportJobID == jobId, ct);
        return job.Kind switch
        {
            HistoricalImportJobKind.Refresh => await Refresh(job, progress, ct),
            HistoricalImportJobKind.Preview => await Import(job, claim, dryRun: true, progress, ct),
            _ => await Import(job, claim, dryRun: false, progress, ct),
        };
    }

    private async Task<HistoricalImportReport> Refresh(HistoricalImportJob job, Func<HistoricalImportProgress, Task> progress, CancellationToken ct)
    {
        var result = await _sources.Refresh(stage => progress(new HistoricalImportProgress(stage, 0, 0)), ct);
        var report = new HistoricalImportReport
        {
            SourcesChanged = result.Changed.Select(c => c.SourceID).ToList(),
            SourcesFailed = result.Failed.Select(f => $"{f.SourceID}: {f.Reason}").ToList(),
            SourcesUnchanged = result.Unchanged,
        };
        // The channel pages were just downloaded: their VODs (and the feed's) are found now, on the same schedule
        await VodStep(async vods =>
        {
            var found = await vods.Sync(stage => progress(new HistoricalImportProgress(stage, 0, 0)), ct);
            report.SourcesFailed.AddRange(found.Failed.Select(f => $"VODs: {f}"));
        }, report, ct);
        var scheduled = job.Trigger == HistoricalImportJobTrigger.Scheduled;
        // Only a source the import reads (one with a config) is worth an import: the channel page differs on every
        // download, and its VODs were just synced above
        var changedIds = result.Changed.Select(c => c.SourceID).ToList();
        var imported = changedIds.Count == 0 ? 0 : await _context.HistoricalSources.Where(HistoricalSource.Imported).CountAsync(s => changedIds.Contains(s.HistoricalSourceID), ct);
        if (scheduled && imported > 0)
        {
            report.ImportJobID = await _jobs.Enqueue(HistoricalImportJob.ScheduledImport(
                string.Join(',', await _sources.LatestSnapshotIds(ct)), string.Join(',', report.SourcesChanged)), ct);
        }
        if (result.Failed.Count > 0)
            _logger.LogWarning("Historical sources refreshed ({Trigger}): {Changed} changed, {Unchanged} unchanged, {Failed} failed ({Failures}); import job {ImportJobID}",
                job.Trigger, result.Changed.Count, result.Unchanged, result.Failed.Count, string.Join("; ", report.SourcesFailed), report.ImportJobID);
        else
            LogSourcesRefreshed(_logger, job.Trigger, result.Changed.Count, result.Unchanged, result.Failed.Count, report.ImportJobID);
        return report;
    }

    private async Task<HistoricalImportReport> Import(HistoricalImportJob job, DateTime claim, bool dryRun, Func<HistoricalImportProgress, Task> progress, CancellationToken ct)
    {
        await progress(new HistoricalImportProgress("Reading the sources", 0, 0));
        var snapshotIds = await SnapshotsToRead(job, ct);
        var changed = job.ChangedSourceIDs?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // One snapshot at a time: each is parsed and let go of before the next is fetched
        var builder = new HistoricalArchiveBuilder(changed);
        var read = new List<int>();
        await foreach (var content in _sources.Read(snapshotIds, ct))
        {
            builder.Add(content);
            read.Add(content.SnapshotID);
        }
        var build = builder.Finish();
        var seasons = job.SeasonKeys?.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase)
            ?? build.Seasons;
        // The snapshots read are the job's: applying a preview (or approving a season) imports what was seen
        await HistoricalImportJob.RecordSnapshotsReadAsync(_context.HistoricalImportJobs, job.HistoricalImportJobID, claim, read, ct);

        var options = new HistoricalImportRunOptions
        {
            DryRun = dryRun,
            Guardrail = job.Guarded ? _guardrail : null,
            Seasons = seasons,
            JobID = job.HistoricalImportJobID,
        };
        var report = await _import.Run(build.Input, options, progress, ct);
        report.Warnings.InsertRange(0, build.Warnings);
        // Seasons and teams the import added can be what a VOD waited for
        if (!dryRun)
            await VodStep(async vods => await vods.Rematch(ct), report, ct);

        // Seasons a sysadmin decides on: the stopped ones, and every one a preview would remove rows from
        var decide = report.SeasonRemovals.Where(r => r.Stopped || (dryRun && r.RemovesAnything)).ToList();
        if (decide.Count > 0)
        {
            var tracked = await _context.HistoricalImportJobs.FirstAsync(j => j.HistoricalImportJobID == job.HistoricalImportJobID, ct);
            // A review shows a Late League season's ladder rows with its stat rows (the guardrail measured them apart)
            foreach (var r in decide)
                tracked.AddReview(r.SeasonKey, r.SeasonName, r.Stopped,
                    new HistoricalSeasonRemovals(r.StatsBefore + r.LadderBefore, r.StatsRemoved + r.LadderRemoved, r.TeamsBefore, r.TeamsRemoved, r.TitlesBefore, r.TitlesRemoved));
            await _context.SaveChangesAsync(ct);
        }

        var stopped = decide.Count(r => r.Stopped);
        if (stopped > 0 || report.Errors.Count > 0)
            _logger.LogWarning("Historical {Kind} job {JobID} ({Trigger}): {Seasons} seasons, {Stopped} need review, {Errors} failed",
                job.Kind, job.HistoricalImportJobID, job.Trigger, report.SeasonsCreated + report.SeasonsUpdated, stopped, report.Errors.Count);
        else
            LogImported(_logger, job.Kind, job.HistoricalImportJobID, job.Trigger, report.SeasonsCreated + report.SeasonsUpdated);
        return report;
    }

    /// <summary>
    /// A preview reads each source's latest snapshot, on its first run and when queued again after a restart (the
    /// snapshots its first run read are recorded on it by then), and so does an import with none pinned: with this
    /// build's source configs, written first as a refresh would. A job pinned to snapshots (an applied preview, an
    /// approved season, a scheduled refresh's import) reads those, and doesn't sync the configs itself: it reads with
    /// whatever is stored, which a preview or the sources page may have synced meanwhile.
    /// </summary>
    private async Task<List<int>> SnapshotsToRead(HistoricalImportJob job, CancellationToken ct)
    {
        if (job.Kind != HistoricalImportJobKind.Preview && ParseIds(job.SnapshotIDs) is { } pinned)
            return pinned;
        await _sources.EnsureCatalog(ct);
        _context.ChangeTracker.Clear();
        return await _sources.LatestSnapshotIds(ct);
    }

    /// <summary>A VOD step: a failure there is reported, never the job's (the sources' refresh and import stand).</summary>
    private async Task VodStep(Func<VodService, Task> step, HistoricalImportReport report, CancellationToken ct)
    {
        if (_vods is null)
            return;
        try
        {
            await step(_vods);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _logger.LogError(ex, "The VODs could not be refreshed");
            report.SourcesFailed.Add($"VODs: {ex.Message}");
            // What the step left unsaved would fail the job's own saves after it (the context is shared)
            _context.ChangeTracker.Clear();
        }
    }

    private static List<int>? ParseIds(string? ids)
        => ids is null ? null : ids.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(int.Parse).ToList();

    [LoggerMessage(Level = LogLevel.Information, Message = "Historical sources refreshed ({Trigger}): {Changed} changed, {Unchanged} unchanged, {Failed} failed; import job {ImportJobID}")]
    private static partial void LogSourcesRefreshed(ILogger logger, HistoricalImportJobTrigger trigger, int changed, int unchanged, int failed, int? importJobID);

    [LoggerMessage(Level = LogLevel.Information, Message = "Historical {Kind} job {JobID} ({Trigger}): {Seasons} seasons, none need review")]
    private static partial void LogImported(ILogger logger, HistoricalImportJobKind kind, int jobID, HistoricalImportJobTrigger trigger, int seasons);
}
