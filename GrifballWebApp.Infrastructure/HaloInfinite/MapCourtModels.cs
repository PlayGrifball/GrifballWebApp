using GrifballWebApp.Domain.Halo;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GrifballWebApp.Infrastructure.HaloInfinite;

/// <summary>Where a court model's render stands at the render service.</summary>
public enum CourtRenderState
{
    /// <summary>Waiting for its turn, or being made.</summary>
    Pending,
    Done,
    Failed,
    /// <summary>The render service does not know the job (it restarted, or swept it).</summary>
    Unknown,
}

/// <summary>What the render service says of a court model's job.</summary>
public sealed record CourtRenderStatus(CourtRenderState State, int Placed = 0, int Skipped = 0, string? Error = null);

/// <summary>The render service's court export: a map's file in, the court's 3D model out.</summary>
public interface ICourtRenderer
{
    /// <summary>
    /// Asks for the model of the court <paramref name="mapFile"/> (a map.mvar) is, and gives the job's ID; null when
    /// the render service has no court export (an older one) or cannot be reached.
    /// </summary>
    Task<string?> SubmitAsync(byte[] mapFile, CancellationToken ct);

    /// <summary>Where the job stands.</summary>
    Task<CourtRenderStatus> GetAsync(string renderID, CancellationToken ct);

    /// <summary>The model a finished job made (a GLB).</summary>
    Task<byte[]> FileAsync(string renderID, CancellationToken ct);
}

/// <summary>What a run did about the courts' models.</summary>
public sealed class MapCourtModelsReport
{
    public int Requested { get; set; }
    public int Finished { get; set; }
    public int Failed { get; set; }
    /// <summary>Set when the render service has no court export, or cannot be reached: the models wait.</summary>
    public bool NoRenderer { get; set; }
}

/// <summary>
/// Keeps a 3D model of every court a replay was played on, for the theater view: for each map (its asset and
/// version) a replay with a court names, the map's file is fetched from Halo's map storage and handed to the render
/// service, whose job is looked in on each run until it is done (its GLB is kept) or failed (asked for again later).
/// </summary>
public sealed class MapCourtModelSource(
    GrifballContext context,
    IFilmChunkDownloader downloader,
    ICourtRenderer renderer,
    IOptions<MatchFilmsOptions> options,
    TimeProvider time,
    ILogger<MapCourtModelSource> logger)
{
    private readonly MatchFilmsOptions _options = options.Value;

    public async Task<MapCourtModelsReport> RunAsync(CancellationToken ct = default)
    {
        var report = new MapCourtModelsReport();
        if (!_options.Enabled || !_options.CourtModels)
            return report;
        await LookInAsync(report, ct);
        await RequestAsync(report, ct);
        return report;
    }

    /// <summary>The models being rendered: done (kept), failed, or still on their way.</summary>
    private async Task LookInAsync(MapCourtModelsReport report, CancellationToken ct)
    {
        var rendering = await context.MapCourtModels.Include(m => m.File).Where(m => m.State == MapCourtModelState.Rendering).ToListAsync(ct);
        foreach (var model in rendering)
        {
            ct.ThrowIfCancellationRequested();
            var now = time.GetUtcNow().UtcDateTime;
            try
            {
                var status = await renderer.GetAsync(model.RenderID, ct);
                if (status.State == CourtRenderState.Done)
                {
                    model.Finish(now, await renderer.FileAsync(model.RenderID, ct), status.Placed, status.Skipped);
                    report.Finished++;
                }
                else if (status.State != CourtRenderState.Pending || now - model.RequestedAt > _options.CourtModelTimeout)
                {
                    var why = status.State switch
                    {
                        CourtRenderState.Failed => status.Error ?? "the render failed",
                        CourtRenderState.Unknown => "the render service no longer knows the job",
                        _ => $"the render took longer than {_options.CourtModelTimeout}",
                    };
                    model.Fail(now, why, now + _options.CourtModelRetryAfter);
                    report.Failed++;
                    logger.LogWarning("The court model of map {AssetID} version {VersionID} failed: {Error}", model.MapAssetID, model.MapVersionID, why);
                }
            }
            catch (Exception e) when (e is HttpRequestException or IOException or InvalidOperationException || (e is OperationCanceledException && !ct.IsCancellationRequested))
            {
                // The render service not answering: looked in on again next run
                logger.LogWarning("Could not look in on the court model of map {AssetID}: {Error}", model.MapAssetID, e.GetType().Name);
                report.NoRenderer = true;
            }
            await context.SaveChangesAsync(ct);
        }
        context.ChangeTracker.Clear();
    }

    /// <summary>Asks for the models of the maps that have none yet, or whose failed one is due again.</summary>
    private async Task RequestAsync(MapCourtModelsReport report, CancellationToken ct)
    {
        if (report.NoRenderer)
            return;
        var now = time.GetUtcNow().UtcDateTime;
        // A map some replay has a court for, with no model row, or a failed one that is due
        var maps = await context.MatchFilms
            .Where(f => f.Replay != null && f.Replay.Court != null && f.Replay.MapAssetID != null && f.Replay.MapVersionID != null)
            .Select(f => new { AssetID = f.Replay!.MapAssetID!.Value, VersionID = f.Replay.MapVersionID!.Value })
            .Distinct()
            .Where(m => !context.MapCourtModels.Any(c => c.MapAssetID == m.AssetID && c.MapVersionID == m.VersionID
                && (c.State != MapCourtModelState.Failed || c.RetryAfter > now)))
            .OrderBy(m => m.AssetID).ThenBy(m => m.VersionID)
            .Take(Math.Max(0, _options.CourtModelsPerRun))
            .ToListAsync(ct);

        foreach (var map in maps)
        {
            ct.ThrowIfCancellationRequested();
            var file = await FetchMapAsync(map.AssetID, map.VersionID, ct);
            if (file is null)
            {
                report.Failed++;
                continue;
            }
            var renderID = await renderer.SubmitAsync(file, ct);
            if (renderID is null)
            {
                // No court export there (yet), or no answer: nothing recorded, every map stays due
                report.NoRenderer = true;
                return;
            }
            await RecordAsync(map.AssetID, map.VersionID, renderID, ct);
            report.Requested++;
        }
        context.ChangeTracker.Clear();
    }

    /// <summary>A map's file from Halo's map storage; null (logged) when it can't be fetched.</summary>
    private async Task<byte[]?> FetchMapAsync(Guid assetID, Guid versionID, CancellationToken ct)
    {
        try
        {
            return await downloader.DownloadMapAsync(assetID, versionID, _options.MaxMapBytes, ct);
        }
        catch (Exception e) when (e is InvalidOperationException or HttpRequestException or IOException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            logger.LogWarning("Could not fetch map {AssetID} version {VersionID} for its court model: {Error}", assetID, versionID,
                e is InvalidOperationException ? e.Message : e.GetType().Name);
            return null;
        }
    }

    /// <summary>The render asked for, on the map's model row: a new one, or the failed one asked for again.</summary>
    private async Task RecordAsync(Guid assetID, Guid versionID, string renderID, CancellationToken ct)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var model = await context.MapCourtModels.FirstOrDefaultAsync(c => c.MapAssetID == assetID && c.MapVersionID == versionID, ct);
        if (model is null)
            context.MapCourtModels.Add(MapCourtModel.Request(assetID, versionID, now, renderID));
        else
            model.RequestAgain(now, renderID);
        await context.SaveChangesAsync(ct);
    }
}

/// <summary>The court renderer of an app whose render service has no court export: there is none to ask.</summary>
public sealed class NoCourtRenderer : ICourtRenderer
{
    public Task<string?> SubmitAsync(byte[] mapFile, CancellationToken ct) => Task.FromResult<string?>(null);

    public Task<CourtRenderStatus> GetAsync(string renderID, CancellationToken ct) => Task.FromResult(new CourtRenderStatus(CourtRenderState.Unknown));

    public Task<byte[]> FileAsync(string renderID, CancellationToken ct) => throw new InvalidOperationException("The render service has no court export");
}
