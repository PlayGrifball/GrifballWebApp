using GrifballWebApp.Application.CourtModels;
using GrifballWebApp.Application.MatchDetails;
using GrifballWebApp.Domain.Halo;
using GrifballWebApp.Infrastructure.Spartan;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;
using System.Data;
using System.Data.Common;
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

/// <summary>The render service made a model larger than any that is kept.</summary>
public sealed class CourtModelTooLargeException(string message) : InvalidOperationException(message);

/// <summary>The render service's court export: a map's file in, the court's 3D model out.</summary>
public interface ICourtRenderer
{
    /// <summary>
    /// Asks for the model of the court <paramref name="mapFile"/> (a map.mvar) is, lit by the map's baked
    /// <paramref name="lightProbes"/> when it has them, and gives the job's ID; null when
    /// the render service has no court export (an older one), is busy or cannot be reached.
    /// </summary>
    /// <exception cref="InvalidOperationException">The render service refused this map file.</exception>
    Task<string?> SubmitAsync(byte[] mapFile, byte[]? lightProbes, CancellationToken ct);

    /// <summary>Where the job stands.</summary>
    Task<CourtRenderStatus> GetAsync(string renderID, CancellationToken ct);

    /// <summary>Writes the model a finished job made (a GLB, up to hundreds of megabytes) to <paramref name="into"/>.</summary>
    Task FileAsync(string renderID, Stream into, CancellationToken ct);

    /// <summary>
    /// Writes the phone copy of the model a finished job made (a GLB: its pictures as small as a phone keeps them) to
    /// <paramref name="into"/>; false when it has none (an older render service, or its step failed).
    /// </summary>
    Task<bool> PhoneFileAsync(string renderID, Stream into, CancellationToken ct);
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
/// version) a replay with a court names, the map's file (kept, or fetched from Halo's map storage and kept: <see cref="MapFiles"/>) is handed to the render
/// service, whose job is looked in on each run until it is done (its GLB is kept) or failed (asked for again later).
/// </summary>
public sealed class MapCourtModelSource(
    GrifballContext context,
    MapFiles mapFiles,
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
    public const int ModelVersion = 7;

    /// <summary>
    /// How much of a model's file is in memory at once: it goes from the render service to a temporary file, and from
    /// there to the database this much at a time. A whole one (the largest map's is 305 MB) would take a fifth of the app's memory.
    /// </summary>
    public int PartBytes { get; init; } = 4 * 1024 * 1024;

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

    /// <summary>
    /// The models being rendered: done (kept), failed, or still on their way. One at a time and without the file a model
    /// already has (a model made again keeps its old one, tens of megabytes, until the new one replaces it): reading every
    /// rendering model with its file held all of them in memory at once.
    /// </summary>
    private async Task LookInAsync(MapCourtModelsReport report, CancellationToken ct)
    {
        var rendering = await context.MapCourtModels.AsNoTracking().Where(m => m.State == MapCourtModelState.Rendering)
            .Select(m => new { m.MapAssetID, m.MapVersionID }).ToListAsync(ct);
        if (rendering.Count > 0)
            DeleteLeftovers();
        foreach (var key in rendering)
        {
            ct.ThrowIfCancellationRequested();
            var model = await context.MapCourtModels.SingleAsync(m => m.MapAssetID == key.MapAssetID && m.MapVersionID == key.MapVersionID, ct);
            await LookInOnAsync(report, model, ct);
            await context.SaveChangesAsync(ct);
            // A model's file is megabytes: not held for the rest of the run
            context.ChangeTracker.Clear();
        }
    }

    /// <summary>
    /// A finished model's file in place of the one it has (the model was read without it): the old file's row is deleted
    /// and the new one saved together, so a reader gets one or the other. The model keeps the first part of its file, and the
    /// rest is added to it in the database, a part at a time.
    /// </summary>
    private async Task KeepAsync(MapCourtModel model, Stream content, Stream? phone, DateTime now, CourtRenderStatus status, CancellationToken ct)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(ct);
        await context.Set<MapCourtModelFile>().Where(f => f.MapAssetID == model.MapAssetID && f.MapVersionID == model.MapVersionID).ExecuteDeleteAsync(ct);
        content.Position = 0;
        phone?.Position = 0;
        model.Finish(now, await PartAsync(content, ct) ?? [], status.Placed, status.Skipped, phone is null ? null : await PartAsync(phone, ct));
        await context.SaveChangesAsync(ct);
        await WriteRestAsync(model, content, phone: false, ct);
        if (phone is not null)
            await WriteRestAsync(model, phone, phone: true, ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>
    /// Writes what follows a file's first part to its row, without ever holding the whole of it: SQL Server adds to a value a
    /// part at a time (its .WRITE), Postgres takes a stream, and SQLite's blob is written to in place.
    /// </summary>
    private async Task WriteRestAsync(MapCourtModel model, Stream file, bool phone, CancellationToken ct)
    {
        if (file.Position == file.Length)
            return;
        if (context.Database.IsSqlite())
        {
            await WriteBlobAsync(model, file, phone, ct);
        }
        else if (context.Database.IsNpgsql())
        {
            file.Position = 0;
            var sql = phone
                ? """UPDATE "Infinite"."MapCourtModelFiles" SET "PhoneContent" = @file WHERE "MapAssetID" = @asset AND "MapVersionID" = @version"""
                : """UPDATE "Infinite"."MapCourtModelFiles" SET "Content" = @file WHERE "MapAssetID" = @asset AND "MapVersionID" = @version""";
            MustBeOne(await context.Database.ExecuteSqlRawAsync(sql, [new NpgsqlParameter("file", NpgsqlDbType.Bytea) { Value = file },
                new NpgsqlParameter("asset", model.MapAssetID), new NpgsqlParameter("version", model.MapVersionID)], ct));
        }
        else
        {
            while (await PartAsync(file, ct) is { } part)
                MustBeOne(await context.Database.ExecuteSqlAsync(AddPart(model, part, phone), ct));
        }
    }

    /// <summary>Adds a part to the end of a kept file (SQL Server; a column's name can't be a parameter).</summary>
    private static FormattableString AddPart(MapCourtModel model, byte[] part, bool phone) => phone
        ? (FormattableString)$"UPDATE [Infinite].[MapCourtModelFiles] SET [PhoneContent].WRITE({part}, NULL, NULL) WHERE [MapAssetID] = {model.MapAssetID} AND [MapVersionID] = {model.MapVersionID}"
        : (FormattableString)$"UPDATE [Infinite].[MapCourtModelFiles] SET [Content].WRITE({part}, NULL, NULL) WHERE [MapAssetID] = {model.MapAssetID} AND [MapVersionID] = {model.MapVersionID}";

    /// <summary>Writes a file to its row in SQLite: room for all of it first, then the file into it.</summary>
    private async Task WriteBlobAsync(MapCourtModel model, Stream file, bool phone, CancellationToken ct)
    {
        MustBeOne(await context.Database.ExecuteSqlAsync(phone
            ? (FormattableString)$"""UPDATE "MapCourtModelFiles" SET "PhoneContent" = zeroblob({file.Length}) WHERE "MapAssetID" = {model.MapAssetID} AND "MapVersionID" = {model.MapVersionID}"""
            : (FormattableString)$"""UPDATE "MapCourtModelFiles" SET "Content" = zeroblob({file.Length}) WHERE "MapAssetID" = {model.MapAssetID} AND "MapVersionID" = {model.MapVersionID}""", ct));
        var row = await context.Database.SqlQuery<long>(
            $"""SELECT rowid AS "Value" FROM "MapCourtModelFiles" WHERE "MapAssetID" = {model.MapAssetID} AND "MapVersionID" = {model.MapVersionID}""").SingleAsync(ct);
        file.Position = 0;
        await using var blob = new SqliteBlob((SqliteConnection)context.Database.GetDbConnection(), "MapCourtModelFiles", phone ? "PhoneContent" : "Content", row);
        await file.CopyToAsync(blob, ct);
    }

    /// <summary>A write that found no row would leave a model cut off: it is an error, and nothing of the model is kept.</summary>
    private static void MustBeOne(int rows)
    {
        if (rows != 1)
            throw new InvalidOperationException($"A court model's file was written to {rows} rows");
    }

    /// <summary>The next part of a file; null at its end.</summary>
    private async Task<byte[]?> PartAsync(Stream file, CancellationToken ct)
    {
        var left = file.Length - file.Position;
        if (left <= 0)
            return null;
        var part = new byte[Math.Min(left, PartBytes)];
        await file.ReadExactlyAsync(part, ct);
        return part;
    }

    private const string TemporaryPrefix = "grif-court-";

    /// <summary>Deletes what a process that was killed in the middle of a transfer left behind (a container's /tmp outlives it).</summary>
    private void DeleteLeftovers()
    {
        var old = time.GetUtcNow().UtcDateTime.AddHours(-1);
        try
        {
            foreach (var left in new DirectoryInfo(Path.GetTempPath()).EnumerateFiles($"{TemporaryPrefix}*").Where(f => f.LastWriteTimeUtc < old))
                left.Delete();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Could not delete the court files left behind: {Error}", e.GetType().Name);
        }
    }

    /// <summary>A file on disk for a model on its way to the database, gone when it is let go of.</summary>
    private static FileStream TemporaryFile() => new(Path.Combine(Path.GetTempPath(), $"{TemporaryPrefix}{Guid.NewGuid():N}"),
        FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.Asynchronous | FileOptions.DeleteOnClose);

    /// <summary>Whether two files hold the same bytes.</summary>
    private async Task<bool> AreSameAsync(Stream one, Stream other, CancellationToken ct)
    {
        if (one.Length != other.Length)
            return false;
        one.Position = other.Position = 0;
        while (await PartAsync(one, ct) is { } part)
        {
            var beside = await PartAsync(other, ct);
            if (!part.AsSpan().SequenceEqual(beside))
                return false;
        }
        return true;
    }

    /// <summary>
    /// The phone copy of a finished model, when the render service has one. It never fails the model: without it a phone
    /// is given the model itself, as before there were copies.
    /// </summary>
    private async Task<FileStream?> PhoneCopyAsync(MapCourtModel model, Stream content, CancellationToken ct)
    {
        FileStream? phone = null;
        var kept = false;
        try
        {
            phone = TemporaryFile();
            // A service older than the copies gives the court itself for ?phone=true: that is no copy, and is not kept twice
            kept = await renderer.PhoneFileAsync(model.RenderID, phone, ct) && !await AreSameAsync(phone, content, ct);
            return kept ? phone : null;
        }
        // A download that broke off or ran out its own time too: only the job's own cancellation goes on
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidOperationException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            logger.LogWarning(e, "The phone copy of map {MapAssetID} version {MapVersionID}'s court could not be fetched: phones get the court itself", model.MapAssetID, model.MapVersionID);
            return null;
        }
        finally
        {
            if (!kept && phone is not null)
                await LetGoAsync(phone);
        }
    }

    /// <summary>Lets go of a file that is not wanted. What it had not written yet is written first, which a full disk refuses: no matter.</summary>
    private static async Task LetGoAsync(FileStream file)
    {
        try
        {
            await file.DisposeAsync();
        }
        catch (IOException)
        {
            // The file is closed and gone all the same
        }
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
                await using var content = TemporaryFile();
                await renderer.FileAsync(model.RenderID, content, ct);
                await using var phone = await PhoneCopyAsync(model, content, ct);
                await KeepAsync(model, content, phone, now, status, ct);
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
        catch (CourtModelTooLargeException e)
        {
            // It is no smaller the next time: said at once, and no other map waits for it
            Fail(report, model, now, e.Message);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidOperationException or System.Text.Json.JsonException or DbException or DbUpdateException
            || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            await TryAgainAsync(report, model, now, e, ct);
        }
    }

    /// <summary>The render service not answering, or not handing its file over, or the database not taking it: looked in on again next run, but not for good.</summary>
    private async Task TryAgainAsync(MapCourtModelsReport report, MapCourtModel model, DateTime now, Exception why, CancellationToken ct)
    {
        logger.LogWarning(why, "Could not look in on the court model of map {AssetID}: {Error}", model.MapAssetID, why.GetType().Name);
        // The model may say it is done, where the database took back all of it: read again as it stands there
        context.ChangeTracker.Clear();
        var asItStands = await context.MapCourtModels.SingleAsync(m => m.MapAssetID == model.MapAssetID && m.MapVersionID == model.MapVersionID, ct);
        if (TimedOut(asItStands, now))
            Fail(report, asItStands, now, $"the render service gave no model in {_options.CourtModelTimeout}");
        else
            report.NoRenderer = true;
    }

    private bool TimedOut(MapCourtModel model, DateTime now) => now - model.RequestedAt > _options.CourtModelTimeout;

    private void Fail(MapCourtModelsReport report, MapCourtModel model, DateTime now, string why)
    {
        model.Fail(now, why, now + _options.CourtModelRetryAfter);
        report.Failed++;
        logger.LogWarning("The court model of map {AssetID} version {VersionID} failed: {Error}", model.MapAssetID, model.MapVersionID, why);
    }

    /// <summary>Asks for the models of the maps that have none yet, whose failed one is due again, whose model was
    /// asked for another way than models now are (a smaller radius, an older <see cref="ModelVersion"/>), or that the
    /// staff asked for (<see cref="MapCourtModelPriority"/>), in the queue's order (<see cref="CourtModelQueue"/>): the
    /// staff's asks first, then the map with the most replays.</summary>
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
        // A map some replay has a court for, with no model row, a failed one that is due, a done one asked another way, or
        // one the staff asked for: those first, then the most played
        var maps = (await CourtModelQueue.ReadAsync(context, recipe, now, ct))
            .Where(m => m.Due && !waiting.Contains(m.MapVersionID))
            .Select(m => new { AssetID = m.MapAssetID, VersionID = m.MapVersionID })
            .Take(Math.Max(0, _options.CourtModelsPerRun))
            .ToList();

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
                renderID = await renderer.SubmitAsync(file, await FetchLightProbesAsync(map.AssetID, map.VersionID, ct), ct);
            }
            catch (InvalidOperationException e)
            {
                // The render service will not take this map: it is failed and asked for again later, the others go on.
                // The file may be a bad download, so it is not kept: the retry fetches it again.
                await mapFiles.ForgetAsync(map.AssetID, map.VersionID, ct);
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

    /// <summary>A map's file, kept or from Halo's map storage (<see cref="MapFiles"/>); null (logged) when it can't be fetched.</summary>
    private async Task<byte[]?> FetchMapAsync(Guid assetID, Guid versionID, CancellationToken ct)
    {
        try
        {
            return await mapFiles.GetAsync(assetID, versionID, _options.MaxMapBytes, ct);
        }
        catch (Exception e) when (e is InvalidOperationException or HttpRequestException or IOException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            logger.LogWarning("Could not fetch map {AssetID} version {VersionID} for its court model: {Error}", assetID, versionID,
                e is InvalidOperationException ? e.Message : e.GetType().Name);
            return null;
        }
    }

    /// <summary>A map's baked light probes, from Halo's map storage; null when it has none, or (logged) they can't be had: its court is made without them.</summary>
    private async Task<byte[]?> FetchLightProbesAsync(Guid assetID, Guid versionID, CancellationToken ct)
    {
        try
        {
            return await mapFiles.LightProbesAsync(assetID, versionID, _options.MaxLightProbesBytes, ct);
        }
        catch (Exception e) when (e is InvalidOperationException or HttpRequestException or IOException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            logger.LogWarning("Could not fetch the light probes of map {AssetID} version {VersionID}: its court model is made without them: {Error}", assetID, versionID,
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
        var ask = await context.MapCourtModelPriorities.FirstOrDefaultAsync(p => p.MapAssetID == assetID && p.MapVersionID == versionID, ct);
        var recipe = RecipeOf(_options);
        if (model is null)
            context.MapCourtModels.Add(model = MapCourtModel.Request(assetID, versionID, now, renderID, recipe));
        else
            model.RequestAgain(now, renderID, recipe, staffAsked: ask is not null);
        // The staff's ask is answered: the map is with the render service (or refused by it), and waits no turn
        if (ask is not null)
            context.MapCourtModelPriorities.Remove(ask);
        if (refused is not null)
        {
            model.Fail(now, refused, now + _options.CourtModelRetryAfter);
            logger.LogWarning("The court model of map {AssetID} version {VersionID} failed: {Error}", assetID, versionID, refused);
        }
        await context.SaveChangesAsync(ct);
    }
}

/// <summary>What the film job asks for a court model with now, for the staff's page to tell an outdated one by.</summary>
public sealed class CourtModelRecipe(IOptions<MatchFilmsOptions> options) : ICourtModelRecipe
{
    public string Current => MapCourtModelSource.RecipeOf(options.Value);
}

/// <summary>A column of a stored file read straight from the database as it is sent, never whole.</summary>
internal static class BlobStreams
{
    /// <summary>The first value of <paramref name="blobs"/> (a query of one binary column) as a stream the caller lets go of; null for no row.</summary>
    public static async Task<CourtModelContent?> OpenAsync(GrifballContext context, IQueryable<byte[]> blobs, CancellationToken ct)
    {
        var command = blobs.CreateDbCommand();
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
/// The courts' model files read straight from the database as they are sent: a whole map's model is tens of megabytes,
/// which read into memory first would be held once for every visitor fetching it.
/// </summary>
public sealed class CourtModelFiles(GrifballContext context) : ICourtModelFiles
{
    public Task<CourtModelContent?> OpenAsync(Guid mapAssetID, Guid mapVersionID, bool phone, CancellationToken ct)
        => BlobStreams.OpenAsync(context, context.MapCourtModels
            .Where(m => m.MapAssetID == mapAssetID && m.MapVersionID == mapVersionID && m.File != null)
            // A phone's copy, or the court itself when it has none
            .Select(m => phone ? m.File!.PhoneContent ?? m.File.Content : m.File!.Content), ct);
}

/// <summary>A user's rendered Spartan files (a model is megabytes) read straight from the database as they are sent.</summary>
public sealed class SpartanFiles(GrifballContext context) : Application.Spartan.ISpartanFiles
{
    public async Task<Application.Spartan.SpartanFileContent?> OpenAsync(int userId, string name, CancellationToken ct)
    {
        var file = context.UserSpartanFiles.AsNoTracking().Where(f => f.UserId == userId && f.Name == name);
        var facts = await file.Select(f => new { f.ContentType, f.Render.RenderedAt }).FirstOrDefaultAsync(ct);
        if (facts is null || await BlobStreams.OpenAsync(context, file.Select(f => f.Content), ct) is not { } content)
            return null;
        return new Application.Spartan.SpartanFileContent(facts.ContentType, facts.RenderedAt, content);
    }
}

/// <summary>
/// The court job's JSON body, <c>{"map":"&lt;base64&gt;","lightProbes":"&lt;base64&gt;","radius":n}</c> (the light probes when the
/// map has them), written in slices as it is sent: a map file of tens
/// of megabytes as a base64 string and as UTF-8 JSON on top is three copies of it (a string holds two bytes a character).
/// </summary>
internal sealed class CourtJobContent : HttpContent
{
    private static readonly byte[] Start = "{\"map\":\""u8.ToArray();
    // Whole groups of three bytes, so that only the last slice has padding
    private const int SliceBytes = 3 * 16 * 1024;

    private static readonly byte[] Between = "\",\"lightProbes\":\""u8.ToArray();

    private readonly byte[] _map;
    private readonly byte[]? _lightProbes;
    private readonly byte[] _end;

    public CourtJobContent(byte[] map, byte[]? lightProbes, double radius)
    {
        _map = map;
        _lightProbes = lightProbes;
        _end = System.Text.Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"\",\"radius\":{radius:R}}}"));
        Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
    }

    protected override bool TryComputeLength(out long length)
    {
        length = Start.Length + System.Buffers.Text.Base64.GetMaxEncodedToUtf8Length(_map.Length) + _end.Length
            + (_lightProbes is null ? 0 : Between.Length + System.Buffers.Text.Base64.GetMaxEncodedToUtf8Length(_lightProbes.Length));
        return true;
    }

    protected override async Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context)
    {
        await stream.WriteAsync(Start);
        await WriteBase64Async(stream, _map);
        if (_lightProbes is not null)
        {
            await stream.WriteAsync(Between);
            await WriteBase64Async(stream, _lightProbes);
        }
        await stream.WriteAsync(_end);
    }

    private static async Task WriteBase64Async(Stream stream, byte[] bytes)
    {
        var slice = System.Buffers.ArrayPool<byte>.Shared.Rent(System.Buffers.Text.Base64.GetMaxEncodedToUtf8Length(SliceBytes));
        try
        {
            for (var offset = 0; offset < bytes.Length; offset += SliceBytes)
            {
                var count = Math.Min(SliceBytes, bytes.Length - offset);
                System.Buffers.Text.Base64.EncodeToUtf8(bytes.AsSpan(offset, count), slice, out _, out var written);
                await stream.WriteAsync(slice.AsMemory(0, written));
            }
        }
        finally
        {
            System.Buffers.ArrayPool<byte>.Shared.Return(slice);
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
    /// <summary>The largest model kept: the largest map played (Winter League 2008, 5,100 pieces) is 305 MB.</summary>
    public const int MaxModelBytes = 384 * 1024 * 1024;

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

    public async Task<string?> SubmitAsync(byte[] mapFile, byte[]? lightProbes, CancellationToken ct)
    {
        try
        {
            using var response = await http.PostAsync("courts", new CourtJobContent(mapFile, lightProbes, options.Value.CourtModelRadius), ct);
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

    public async Task FileAsync(string renderID, Stream into, CancellationToken ct)
    {
        using var limit = FileLimit(ct);
        await ModelAsync(renderID, into, limit.Token);
    }

    public async Task<bool> PhoneFileAsync(string renderID, Stream into, CancellationToken ct)
    {
        using var limit = FileLimit(ct);
        try
        {
            await ModelAsync(renderID, into, limit.Token, "?phone=true");
            return true;
        }
        catch (HttpRequestException e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            // No copy (its step failed): the court itself serves phones
            return false;
        }
    }

    /// <summary>A file may take longer than an answer: hundreds of megabytes, at the 1 MB a second a busy disk can come down to.</summary>
    private const int TimesAnAnswer = 5;

    /// <summary>A token that also ends when a file's whole download has taken too long (a body that stalls would hold the job for good).</summary>
    private CancellationTokenSource FileLimit(CancellationToken ct)
    {
        var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (http.Timeout > TimeSpan.Zero)
            limit.CancelAfter(http.Timeout * TimesAnAnswer);
        return limit;
    }

    private async Task ModelAsync(string renderID, Stream into, CancellationToken ct, string query = "")
    {
        using var response = await http.GetAsync($"courts/{Uri.EscapeDataString(renderID)}/file{query}", HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > MaxModelBytes)
            throw new CourtModelTooLargeException($"The court model is larger than {MaxModelBytes} bytes");
        await using var body = await response.Content.ReadAsStreamAsync(ct);
        var buffer = new byte[81920];
        long total = 0;
        // Counted as it comes: a body need not say how long it is
        while (await body.ReadAsync(buffer, ct) is > 0 and var read)
        {
            total += read;
            if (total > MaxModelBytes)
                throw new CourtModelTooLargeException($"The court model is larger than {MaxModelBytes} bytes");
            await into.WriteAsync(buffer.AsMemory(0, read), ct);
        }
        if (total == 0)
            throw new InvalidOperationException("The court model is empty");
    }
}
