using GrifballWebApp.Application.MatchDetails;
using GrifballWebApp.Domain.Halo;
using GrifballWebApp.Infrastructure.Spartan;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Data;
using System.Globalization;
using System.Net.Http.Json;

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
    /// the render service has no court export (an older one), is busy or cannot be reached.
    /// </summary>
    /// <exception cref="InvalidOperationException">The render service refused this map file.</exception>
    Task<string?> SubmitAsync(byte[] mapFile, CancellationToken ct);

    /// <summary>Where the job stands.</summary>
    Task<CourtRenderStatus> GetAsync(string renderID, CancellationToken ct);

    /// <summary>The model a finished job made (a GLB).</summary>
    Task<byte[]> FileAsync(string renderID, CancellationToken ct);
}

/// <summary>
/// What the film job waits on between its runs, so that a map that can't be fetched or read, or a render service that
/// takes no court jobs, is not asked again every few minutes. Kept in memory: after a restart each is tried once more.
/// </summary>
public sealed class CourtWaits
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, DateTime> _maps = new();
    private long _rendererDue;

    /// <summary>Leaves a map's version alone until <paramref name="until"/>.</summary>
    public void Wait(Guid mapVersionID, DateTime until) => _maps[mapVersionID] = until;

    /// <summary>The map versions left alone at <paramref name="now"/>.</summary>
    public List<Guid> Waiting(DateTime now)
    {
        foreach (var (version, until) in _maps)
        {
            if (until <= now)
                _maps.TryRemove(version, out _);
        }
        return [.. _maps.Keys];
    }

    /// <summary>When the render service is asked for a court again; it is, until one run found it takes none.</summary>
    public DateTime RendererDue
    {
        get => new(Interlocked.Read(ref _rendererDue), DateTimeKind.Utc);
        set => Interlocked.Exchange(ref _rendererDue, value.Ticks);
    }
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
    CourtWaits waits,
    IOptions<MatchFilmsOptions> options,
    TimeProvider time,
    ILogger<MapCourtModelSource> logger)
{
    /// <summary>
    /// The version of the app's way of making court models. Raise it to have every kept model made again (a render
    /// service that now makes them better: with materials, say), a few a run, each served as it is until its new one
    /// is done.
    /// </summary>
    public const int ModelVersion = 1;

    private readonly MatchFilmsOptions _options = options.Value;

    /// <summary>What a model is asked with now: one kept that was asked another way is asked for again.</summary>
    public static string RecipeOf(MatchFilmsOptions options) => string.Create(CultureInfo.InvariantCulture, $"v{ModelVersion} radius {options.CourtModelRadius:R}");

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
            await LookInOnAsync(report, model, ct);
            await context.SaveChangesAsync(ct);
        }
        context.ChangeTracker.Clear();
    }

    /// <summary>Where one model's render stands, taken down on it.</summary>
    private async Task LookInOnAsync(MapCourtModelsReport report, MapCourtModel model, CancellationToken ct)
    {
        var now = time.GetUtcNow().UtcDateTime;
        try
        {
            var status = await renderer.GetAsync(model.RenderID, ct);
            if (status.State == CourtRenderState.Done)
            {
                model.Finish(now, await renderer.FileAsync(model.RenderID, ct), status.Placed, status.Skipped);
                report.Finished++;
            }
            else if (status.State != CourtRenderState.Pending || TimedOut(model, now))
            {
                Fail(report, model, now, status.State switch
                {
                    CourtRenderState.Failed => string.IsNullOrWhiteSpace(status.Error) ? "the render failed" : status.Error,
                    CourtRenderState.Unknown => "the render service no longer knows the job",
                    _ => $"the render took longer than {_options.CourtModelTimeout}",
                });
            }
        }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidOperationException or System.Text.Json.JsonException
            || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            // The render service not answering, or not handing its file over: looked in on again next run, but not for good
            logger.LogWarning("Could not look in on the court model of map {AssetID}: {Error}", model.MapAssetID, e.GetType().Name);
            if (TimedOut(model, now))
                Fail(report, model, now, $"the render service gave no model in {_options.CourtModelTimeout}");
            else
                report.NoRenderer = true;
        }
    }

    private bool TimedOut(MapCourtModel model, DateTime now) => now - model.RequestedAt > _options.CourtModelTimeout;

    private void Fail(MapCourtModelsReport report, MapCourtModel model, DateTime now, string why)
    {
        model.Fail(now, why, now + _options.CourtModelRetryAfter);
        report.Failed++;
        logger.LogWarning("The court model of map {AssetID} version {VersionID} failed: {Error}", model.MapAssetID, model.MapVersionID, why);
    }

    /// <summary>Asks for the models of the maps that have none yet, whose failed one is due again, or whose model was
    /// asked for another way than models now are (a smaller radius, an older <see cref="ModelVersion"/>).</summary>
    private async Task RequestAsync(MapCourtModelsReport report, CancellationToken ct)
    {
        if (report.NoRenderer)
            return;
        var now = time.GetUtcNow().UtcDateTime;
        if (waits.RendererDue > now)
        {
            // It took no court job a while ago: not sent a map file every run to find out again
            report.NoRenderer = true;
            return;
        }
        var waiting = waits.Waiting(now);
        var recipe = RecipeOf(_options);
        // A map some replay has a court for, with no model row, a failed one that is due, or a done one asked another way
        var maps = await context.MatchFilms
            .Where(f => f.Replay != null && f.Replay.Court != null && f.Replay.MapAssetID != null && f.Replay.MapVersionID != null)
            .Where(f => !waiting.Contains(f.Replay!.MapVersionID!.Value))
            .Select(f => new { AssetID = f.Replay!.MapAssetID!.Value, VersionID = f.Replay.MapVersionID!.Value })
            .Distinct()
            .Where(m => !context.MapCourtModels.Any(c => c.MapAssetID == m.AssetID && c.MapVersionID == m.VersionID
                && (c.State == MapCourtModelState.Rendering
                    || (c.State == MapCourtModelState.Failed && c.RetryAfter > now)
                    || (c.State == MapCourtModelState.Done && c.Recipe == recipe))))
            .OrderBy(m => m.AssetID).ThenBy(m => m.VersionID)
            .Take(Math.Max(0, _options.CourtModelsPerRun))
            .ToListAsync(ct);

        foreach (var map in maps)
        {
            ct.ThrowIfCancellationRequested();
            var file = await FetchMapAsync(map.AssetID, map.VersionID, ct);
            if (file is null)
            {
                waits.Wait(map.VersionID, now + _options.RetryFailedAfter);
                report.Failed++;
                continue;
            }
            string? renderID;
            try
            {
                renderID = await renderer.SubmitAsync(file, ct);
            }
            catch (InvalidOperationException e)
            {
                // The render service will not take this map: it is failed and asked for again later, the others go on
                await RecordAsync(map.AssetID, map.VersionID, RefusedID, ct, refused: e.Message);
                report.Failed++;
                continue;
            }
            if (renderID is null)
            {
                // No court export there (yet), or no answer: nothing recorded, every map stays due
                waits.RendererDue = now + _options.RetryFailedAfter;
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

    /// <summary>The render ID of a map the render service refused: there is no job.</summary>
    public const string RefusedID = "refused";

    /// <summary>The render asked for, on the map's model row: a new one, or the one it has asked for again.</summary>
    private async Task RecordAsync(Guid assetID, Guid versionID, string renderID, CancellationToken ct, string? refused = null)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var model = await context.MapCourtModels.FirstOrDefaultAsync(c => c.MapAssetID == assetID && c.MapVersionID == versionID, ct);
        var recipe = RecipeOf(_options);
        if (model is null)
            context.MapCourtModels.Add(model = MapCourtModel.Request(assetID, versionID, now, renderID, recipe));
        else
            model.RequestAgain(now, renderID, recipe);
        if (refused is not null)
        {
            model.Fail(now, refused, now + _options.CourtModelRetryAfter);
            logger.LogWarning("The court model of map {AssetID} version {VersionID} failed: {Error}", assetID, versionID, refused);
        }
        await context.SaveChangesAsync(ct);
    }
}

/// <summary>
/// The courts' model files read straight from the database as they are sent: a whole map's model is tens of megabytes,
/// which read into memory first would be held once for every visitor fetching it.
/// </summary>
public sealed class CourtModelFiles(GrifballContext context) : ICourtModelFiles
{
    public async Task<CourtModelContent?> OpenAsync(Guid mapAssetID, Guid mapVersionID, CancellationToken ct)
    {
        var command = context.MapCourtModels
            .Where(m => m.MapAssetID == mapAssetID && m.MapVersionID == mapVersionID && m.File != null)
            .Select(m => m.File!.Content)
            .CreateDbCommand();
        await context.Database.OpenConnectionAsync(ct);
        // Sequential: the column is read from the database as the stream is, never whole
        var reader = await command.ExecuteReaderAsync(CommandBehavior.SequentialAccess | CommandBehavior.SingleRow, ct);
        if (await reader.ReadAsync(ct))
            return new CourtModelContent(reader.GetStream(0), Release);
        await Release();
        return null;

        async ValueTask Release()
        {
            await reader.DisposeAsync();
            await command.DisposeAsync();
            await context.Database.CloseConnectionAsync();
        }
    }
}

/// <summary>
/// The render service's court export over HTTP: <c>POST /courts</c> with the map file, <c>GET /courts/{id}</c> for
/// where the job stands, and <c>GET /courts/{id}/file</c> for the GLB. A render service without the routes (an older
/// one), one without Forge data, a full queue or no answer all mean "nothing to ask now".
/// </summary>
public sealed class HttpCourtRenderer(HttpClient http, IOptions<MatchFilmsOptions> options, ILogger<HttpCourtRenderer> logger) : ICourtRenderer
{
    /// <summary>The largest model kept.</summary>
    public const int MaxModelBytes = 128 * 1024 * 1024;

    /// <summary>The render service's address and this app's key there: the ones the Spartans' renders use.</summary>
    public static void Configure(HttpClient client, IConfiguration configuration)
    {
        var address = configuration[SpartanRenderServiceExtensions.BaseAddressKey];
        client.BaseAddress = new Uri(string.IsNullOrWhiteSpace(address) ? SpartanRenderServiceExtensions.DefaultBaseAddress : address.Trim());
        if (configuration[SpartanRenderServiceExtensions.ApiKeyKey] is { } key && !string.IsNullOrWhiteSpace(key))
            client.DefaultRequestHeaders.Add("X-Api-Key", key.Trim());
        client.Timeout = TimeSpan.FromMinutes(2);
    }

    private sealed record CourtAnswer(string? Id, string? State, string? Error, int? Placed, int? Skipped);

    public async Task<string?> SubmitAsync(byte[] mapFile, CancellationToken ct)
    {
        try
        {
            using var response = await http.PostAsJsonAsync("courts", new { map = Convert.ToBase64String(mapFile), radius = options.Value.CourtModelRadius }, ct);
            if (response.StatusCode is System.Net.HttpStatusCode.BadRequest or System.Net.HttpStatusCode.RequestEntityTooLarge or System.Net.HttpStatusCode.UnprocessableEntity)
                throw new InvalidOperationException($"the render service refused the map file ({(int)response.StatusCode})");
            if (!response.IsSuccessStatusCode)
            {
                if (logger.IsEnabled(LogLevel.Information))
                    logger.LogInformation("The render service took no court job: {Status}", (int)response.StatusCode);
                return null;
            }
            return (await response.Content.ReadFromJsonAsync<CourtAnswer>(ct))?.Id is { Length: > 0 } id ? id : null;
        }
        catch (Exception e) when (e is HttpRequestException or System.Text.Json.JsonException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            logger.LogWarning("The render service did not answer a court job: {Error}", e.GetType().Name);
            return null;
        }
    }

    public async Task<CourtRenderStatus> GetAsync(string renderID, CancellationToken ct)
    {
        using var response = await http.GetAsync($"courts/{Uri.EscapeDataString(renderID)}", ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            return new CourtRenderStatus(CourtRenderState.Unknown);
        response.EnsureSuccessStatusCode();
        var answer = await response.Content.ReadFromJsonAsync<CourtAnswer>(ct);
        return answer?.State switch
        {
            "done" => new CourtRenderStatus(CourtRenderState.Done, answer.Placed ?? 0, answer.Skipped ?? 0),
            "failed" => new CourtRenderStatus(CourtRenderState.Failed, Error: answer.Error),
            "queued" or "running" => new CourtRenderStatus(CourtRenderState.Pending),
            _ => new CourtRenderStatus(CourtRenderState.Unknown),
        };
    }

    public async Task<byte[]> FileAsync(string renderID, CancellationToken ct)
    {
        using var limit = FilmChunkDownloader.Limit(http, ct);
        return await ModelAsync(renderID, limit.Token);
    }

    private async Task<byte[]> ModelAsync(string renderID, CancellationToken ct)
    {
        using var response = await http.GetAsync($"courts/{Uri.EscapeDataString(renderID)}/file", HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > MaxModelBytes)
            throw new InvalidOperationException($"The court model is larger than {MaxModelBytes} bytes");
        var bytes = await response.Content.ReadAsByteArrayAsync(ct);
        return bytes.Length is > 0 and <= MaxModelBytes ? bytes : throw new InvalidOperationException("The court model is empty or too large");
    }
}
