using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using GrifballWebApp.Domain.Halo;
using GrifballWebApp.Infrastructure.Jobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Quartz;
using Surprenant.Grunt.Core;
using Surprenant.Grunt.Models;
using Surprenant.Grunt.Models.HaloInfinite;
using File = System.IO.File;
using FilmChunk = GrifballWebApp.Domain.Halo.FilmChunk;

namespace GrifballWebApp.Infrastructure.HaloInfinite;

public class MatchFilmsOptions
{
    /// <summary>Whether the film job fetches or decodes anything.</summary>
    public bool Enabled { get; set; } = true;
    /// <summary>Matches whose film one run fetches (one Halo call and the film's download each).</summary>
    public int MatchesPerRun { get; set; } = 4;
    /// <summary>Saved films one run decodes (a few seconds each).</summary>
    public int DecodesPerRun { get; set; } = 12;
    /// <summary>A fetch that failed (Halo not answering, a chunk cut short) is tried again after this long.</summary>
    public TimeSpan RetryFailedAfter { get; set; } = TimeSpan.FromHours(1);
    /// <summary>A film Halo is still writing (its game has not ended) is asked for again after this long.</summary>
    public TimeSpan RetryRecordingAfter { get; set; } = TimeSpan.FromMinutes(10);
    /// <summary>The decoder's file: a name on the PATH or a path (<c>film-replay</c>, in the image).</summary>
    public string DecoderPath { get; set; } = "film-replay";
    /// <summary>A decode that takes longer than this fails.</summary>
    public TimeSpan DecodeTimeout { get; set; } = TimeSpan.FromMinutes(2);
    /// <summary>The largest film kept, all its chunks together.</summary>
    public long MaxFilmBytes { get; set; } = 256L * 1024 * 1024;
    /// <summary>The largest chunk kept.</summary>
    public int MaxChunkBytes { get; set; } = 16 * 1024 * 1024;
    /// <summary>The most chunks a film may have.</summary>
    public int MaxChunks { get; set; } = 2000;
    /// <summary>Replays one run gives their court (a map's file is fetched once for all the replays on it).</summary>
    public int CourtsPerRun { get; set; } = 50;
    /// <summary>
    /// How long after a match "no such film" is taken as "not yet": until then the match is asked about again (a film
    /// can come late, and an answer on the way can be a 404 that is not Halo's).
    /// </summary>
    public TimeSpan UnavailableAfter { get; set; } = TimeSpan.FromDays(2);
    /// <summary>The largest map file read for its court.</summary>
    public int MaxMapBytes { get; set; } = 32 * 1024 * 1024;
    /// <summary>The largest file of a map's baked light probes sent with it for its court's model: what the render service takes.</summary>
    public int MaxLightProbesBytes { get; set; } = 32 * 1024 * 1024;
    /// <summary>Whether the courts' 3D models (the theater view's) are asked of the render service.</summary>
    public bool CourtModels { get; set; } = true;
    /// <summary>
    /// How far around a court its model reaches, in the game's units (10 ft each). The largest the render service takes:
    /// the whole map, so nothing the map's builder placed is cut off.
    /// </summary>
    public double CourtModelRadius { get; set; } = 1000;
    /// <summary>Maps one run asks the render service for the model of.</summary>
    public int CourtModelsPerRun { get; set; } = 2;
    /// <summary>A court model the render service has not finished after this long has failed.</summary>
    public TimeSpan CourtModelTimeout { get; set; } = TimeSpan.FromHours(2);
    /// <summary>A court model that failed is asked for again after this long.</summary>
    public TimeSpan CourtModelRetryAfter { get; set; } = TimeSpan.FromHours(6);
}

/// <summary>What a run of the film job did.</summary>
public sealed class MatchFilmsReport
{
    public bool Disabled { get; set; }
    /// <summary>Films it tried to fetch, and how each went.</summary>
    public int Fetched { get; set; }
    public int Saved { get; set; }
    public int Unavailable { get; set; }
    public int FetchFailed { get; set; }
    /// <summary>Set when Halo, or the gateway's budget for it, answered 429: the fetches stopped there.</summary>
    public bool Throttled { get; set; }
    /// <summary>Films it gave the decoder, and how each went.</summary>
    public int Tried { get; set; }
    public int Decoded { get; set; }
    public int Unsupported { get; set; }
    public int DecodeFailed { get; set; }
    /// <summary>Replays given their court, and maps whose file could not be fetched or read (tried again next run).</summary>
    public int Courts { get; set; }
    public int CourtsFailed { get; set; }
    /// <summary>Set when the decoder isn't installed (a development machine): films are still saved.</summary>
    public bool NoDecoder { get; set; }
    /// <summary>One line per match with a problem.</summary>
    public List<string> Lines { get; } = [];
}

/// <summary>Downloads a chunk of a film from Halo's film storage.</summary>
public interface IFilmChunkDownloader
{
    /// <summary>
    /// The chunk at <paramref name="url"/>, which is exactly <paramref name="size"/> bytes; throws
    /// <see cref="InvalidOperationException"/> (its message says why) for anything else.
    /// </summary>
    Task<byte[]> DownloadAsync(Uri url, int size, CancellationToken ct);

    /// <summary>
    /// The map file (map.mvar) of a map's version, from Halo's map storage beside the films', at most
    /// <paramref name="maxBytes"/>; throws <see cref="InvalidOperationException"/> (its message says why) for anything else.
    /// </summary>
    Task<byte[]> DownloadMapAsync(Guid assetID, Guid versionID, int maxBytes, CancellationToken ct);

    /// <summary>
    /// The baked light probes of a map's version (lightprobes.blob), which Halo keeps beside its file, at most
    /// <paramref name="maxBytes"/>; null for a map whose author baked none. Throws as <see cref="DownloadMapAsync"/> for anything else.
    /// </summary>
    Task<byte[]?> DownloadLightProbesAsync(Guid assetID, Guid versionID, int maxBytes, CancellationToken ct);
}

public sealed class FilmChunkDownloader(HttpClient http) : IFilmChunkDownloader
{
    /// <summary>Where Halo keeps films: no other address a manifest names is fetched.</summary>
    public const string Host = "blobs-infiniteugc.svc.halowaypoint.com";
    public const string PathPrefix = "/ugcstorage/film/";

    public static void Configure(HttpClient client)
    {
        client.Timeout = TimeSpan.FromMinutes(2);
        client.DefaultRequestHeaders.UserAgent.ParseAdd("GrifballWebApp/1.0 (match films)");
    }

    /// <summary>Whether <paramref name="url"/> is a file in Halo's film storage, over https.</summary>
    public static bool IsFilmStorage(Uri url) =>
        url.IsAbsoluteUri && url.Scheme == Uri.UriSchemeHttps && url.IsDefaultPort
        && string.Equals(url.Host, Host, StringComparison.OrdinalIgnoreCase)
        && url.AbsolutePath.StartsWith(PathPrefix, StringComparison.Ordinal)
        && !url.AbsolutePath.Contains("..", StringComparison.Ordinal)
        && url.Query.Length == 0 && url.UserInfo.Length == 0;

    /// <summary>Where Halo keeps a map version's file: built from its two IDs alone, so no other address is asked.</summary>
    public static Uri MapAddress(Guid assetID, Guid versionID) => new($"https://{Host}/ugcstorage/map/{assetID:D}/{versionID:D}/map.mvar");

    /// <summary>Where Halo keeps a map version's baked light probes, when it has them.</summary>
    public static Uri LightProbesAddress(Guid assetID, Guid versionID) => new(MapAddress(assetID, versionID), "lightprobes.blob");

    /// <summary>
    /// A token that also ends when the whole download has taken the client's timeout: with the headers read first,
    /// HttpClient's own timeout stops at them, and a body that stalls would hold the job for good.
    /// </summary>
    public static CancellationTokenSource Limit(HttpClient http, CancellationToken ct)
    {
        var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (http.Timeout > TimeSpan.Zero)
            limit.CancelAfter(http.Timeout);
        return limit;
    }

    public async Task<byte[]> DownloadMapAsync(Guid assetID, Guid versionID, int maxBytes, CancellationToken ct)
    {
        using var limit = Limit(http, ct);
        return await MapStorageAsync(MapAddress(assetID, versionID), "map", maxBytes, limit.Token)
            ?? throw new InvalidOperationException("The map's address answered 404");
    }

    public async Task<byte[]?> DownloadLightProbesAsync(Guid assetID, Guid versionID, int maxBytes, CancellationToken ct)
    {
        using var limit = Limit(http, ct);
        return await MapStorageAsync(LightProbesAddress(assetID, versionID), "light probe", maxBytes, limit.Token);
    }

    /// <summary>A file of Halo's map storage; null when it has none there.</summary>
    private async Task<byte[]?> MapStorageAsync(Uri address, string what, int maxBytes, CancellationToken ct)
    {
        using var response = await http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            return null;
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"The {what}'s address answered {(int)response.StatusCode}");
        if (response.Content.Headers.ContentLength > maxBytes)
            throw new InvalidOperationException($"The {what} file is larger than {maxBytes} bytes");
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        // The size it says, when it says: a buffer that grows by doubling leaves a copy of the file behind at each step
        using var buffer = new MemoryStream(response.Content.Headers.ContentLength is > 0 and var announced ? (int)announced : 0);
        var chunk = new byte[64 * 1024];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > maxBytes)
                throw new InvalidOperationException($"The {what} file is larger than {maxBytes} bytes");
            await buffer.WriteAsync(chunk.AsMemory(0, read), ct);
        }
        if (buffer.Length == 0)
            throw new InvalidOperationException($"The {what} file is empty");
        // Exactly as large as announced: the buffer is the file, no second copy
        return buffer.TryGetBuffer(out var whole) && whole.Offset == 0 && whole.Count == whole.Array!.Length ? whole.Array : buffer.ToArray();
    }

    public async Task<byte[]> DownloadAsync(Uri url, int size, CancellationToken ct)
    {
        if (!IsFilmStorage(url))
            throw new InvalidOperationException("The chunk's address isn't in Halo's film storage");
        using var limit = Limit(http, ct);
        return await ChunkAsync(url, size, limit.Token);
    }

    private async Task<byte[]> ChunkAsync(Uri url, int size, CancellationToken ct)
    {
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"The chunk's address answered {(int)response.StatusCode}");
        if (response.Content.Headers.ContentLength is { } length && length != size)
            throw new InvalidOperationException($"The chunk is {length} bytes, not the manifest's {size}");
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        var bytes = new byte[size];
        var read = 0;
        while (read < size)
        {
            var got = await stream.ReadAsync(bytes.AsMemory(read), ct);
            if (got == 0)
                throw new InvalidOperationException($"The chunk was cut short at {read} of {size} bytes");
            read += got;
        }
        if (await stream.ReadAsync(new byte[1], ct) != 0)
            throw new InvalidOperationException($"The chunk is larger than the manifest's {size} bytes");
        return bytes;
    }
}

/// <summary>How a decode went: the replay file, or why there is none.</summary>
public sealed record FilmDecodeResult(byte[]? Replay, bool Unsupported, string? Error)
{
    public static FilmDecodeResult Decoded(byte[] replay) => new(replay, false, null);
    public static FilmDecodeResult UnsupportedVersion() => new(null, true, null);
    public static FilmDecodeResult Failed(string error) => new(null, false, error);
}

/// <summary>The film decoder (<c>film-replay</c>): turns a film's chunks into its replay file.</summary>
public interface IFilmDecoder
{
    /// <summary>The decoder in use, as it names itself (its name, version and reader); null when it isn't installed.</summary>
    Task<string?> VersionAsync(CancellationToken ct);

    /// <summary>The replay of the film whose chunks are <paramref name="chunks"/> (each its number in the film and its bytes), read one at a time: only the chunk in hand is in memory.</summary>
    Task<FilmDecodeResult> DecodeAsync(IAsyncEnumerable<(int Index, byte[] Content)> chunks, CancellationToken ct);

    /// <summary>The court a map file (map.mvar) is, as the decoder's court JSON; null when it could not read the file.</summary>
    Task<string?> CourtAsync(byte[] mapFile, CancellationToken ct);
}

/// <summary>
/// Runs the decoder as a process: the chunks are written to a folder of their own under the temp folder as the files the
/// decoder reads (filmChunkN), the replay is read back from a file beside them, and the folder is removed. Exit code 2 is
/// the decoder saying the film's version is one it doesn't read.
/// </summary>
public sealed class ProcessFilmDecoder(IOptions<MatchFilmsOptions> options, ILogger<ProcessFilmDecoder> logger) : IFilmDecoder
{
    /// <summary>The decoder's exit code for a film whose version it doesn't read.</summary>
    public const int UnsupportedVersionExitCode = 2;

    private readonly MatchFilmsOptions _options = options.Value;

    public async Task<string?> VersionAsync(CancellationToken ct)
    {
        try
        {
            var (exit, output, _) = await RunAsync(["--version"], TimeSpan.FromSeconds(10), ct);
            var version = output.Trim();
            return exit == 0 && version.Length > 0 ? version : null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            // Not installed (a development machine, a test host): the films are still saved
            if (logger.IsEnabled(LogLevel.Debug))
                logger.LogDebug(e, "The film decoder {Path} could not be started", _options.DecoderPath);
            return null;
        }
    }

    public async Task<FilmDecodeResult> DecodeAsync(IAsyncEnumerable<(int Index, byte[] Content)> chunks, CancellationToken ct)
    {
        var folder = Path.Combine(Path.GetTempPath(), "grif-film-" + Guid.NewGuid().ToString("N"));
        var film = Path.Combine(folder, "film");
        Directory.CreateDirectory(film);
        try
        {
            await foreach (var (index, content) in chunks.WithCancellation(ct))
                await File.WriteAllBytesAsync(Path.Combine(film, $"filmChunk{index}"), content, ct);
            var replay = Path.Combine(folder, "replay.json");
            var (exit, _, error) = await RunAsync(["decode", film, "--out", replay], _options.DecodeTimeout, ct);
            if (exit == UnsupportedVersionExitCode)
                return FilmDecodeResult.UnsupportedVersion();
            if (exit != 0)
                return FilmDecodeResult.Failed($"exit code {exit}: {(error.Trim().Length > 0 ? error.Trim() : "no message")}");
            if (!File.Exists(replay))
                return FilmDecodeResult.Failed("the decoder wrote no replay");
            return FilmDecodeResult.Decoded(await File.ReadAllBytesAsync(replay, ct));
        }
        catch (TimeoutException)
        {
            return FilmDecodeResult.Failed($"the decoder took longer than {_options.DecodeTimeout}");
        }
        finally
        {
            Remove(folder);
        }
    }

    public async Task<string?> CourtAsync(byte[] mapFile, CancellationToken ct)
    {
        var folder = Path.Combine(Path.GetTempPath(), "grif-map-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var map = Path.Combine(folder, "map.mvar");
            var court = Path.Combine(folder, "court.json");
            await File.WriteAllBytesAsync(map, mapFile, ct);
            var (exit, _, error) = await RunAsync(["court", map, "--out", court], _options.DecodeTimeout, ct);
            if (exit != 0 || !File.Exists(court))
            {
                logger.LogWarning("The decoder could not read a map's court: exit code {Exit}, {Error}", exit, error.Trim());
                return null;
            }
            return await File.ReadAllTextAsync(court, ct);
        }
        catch (TimeoutException)
        {
            logger.LogWarning("The decoder took longer than {Timeout} to read a map's court", _options.DecodeTimeout);
            return null;
        }
        finally
        {
            Remove(folder);
        }
    }

    private void Remove(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(e, "Could not remove the film folder {Folder}", folder);
        }
    }

    private async Task<(int Exit, string Output, string Error)> RunAsync(string[] arguments, TimeSpan timeout, CancellationToken ct)
    {
        var start = new ProcessStartInfo(_options.DecoderPath)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        using var process = new Process { StartInfo = start };
        process.Start();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(timeout);
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(deadline.Token);
            var error = process.StandardError.ReadToEndAsync(deadline.Token);
            await process.WaitForExitAsync(deadline.Token);
            return (process.ExitCode, await output, await error);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            ct.ThrowIfCancellationRequested();
            throw new TimeoutException();
        }
    }
}

/// <summary>
/// Keeps the theater films of league matches and decodes them into replays.
/// <list type="bullet">
/// <item>A film is fetched for the matches reported for a season match or a Late League match that have none yet, the most
/// recently played first, and for the fetches that failed and are due again: its manifest from Halo (through the gateway),
/// then every chunk from Halo's film storage, kept as downloaded.</item>
/// <item>Every saved film the decoder in use hasn't tried is decoded into its replay, the most recently played first: a new
/// decoder reads them all again, and a film it can't read yet is kept for one that can.</item>
/// </list>
/// </summary>
public sealed class MatchFilmSource(
    GrifballContext context,
    IHaloInfiniteClient halo,
    IFilmChunkDownloader downloader,
    MapFiles maps,
    IFilmDecoder decoder,
    CourtWaits waits,
    IOptions<MatchFilmsOptions> options,
    TimeProvider time,
    ILogger<MatchFilmSource> logger)
{
    private const int LineErrorLength = 120;

    private readonly MatchFilmsOptions _options = options.Value;

    public async Task<MatchFilmsReport> RunAsync(CancellationToken ct = default)
    {
        var report = new MatchFilmsReport();
        if (!_options.Enabled)
        {
            report.Disabled = true;
            return report;
        }
        await FetchAsync(report, ct);
        await DecodeAsync(report, ct);
        if (!report.NoDecoder)
            await CourtsAsync(report, ct);
        return report;
    }

    private async Task FetchAsync(MatchFilmsReport report, CancellationToken ct)
    {
        var now = time.GetUtcNow().UtcDateTime;
        // A league match with no film row, or one whose failed fetch is due again
        var due = await context.Matches
            .Where(m => m.SeriesGame != null || m.MatchedMatch != null)
            .Where(m => !context.MatchFilms.Any(f => f.MatchID == m.MatchID && (f.State != MatchFilmState.Failed || f.RetryAfter > now)))
            .OrderByDescending(m => m.EndTime ?? m.StartTime)
            .ThenBy(m => m.MatchID)
            .Select(m => new { m.MatchID, Played = m.EndTime ?? m.StartTime })
            .Take(Math.Max(0, _options.MatchesPerRun))
            .ToListAsync(ct);

        foreach (var (matchID, played) in due.Select(m => (m.MatchID, m.Played)))
        {
            ct.ThrowIfCancellationRequested();
            var film = await context.MatchFilms.FirstOrDefaultAsync(f => f.MatchID == matchID, ct);
            var outcome = await FetchOneAsync(matchID, ct);
            if (outcome is Fetch.Throttled)
            {
                // The gateway's budget, or Halo's: nothing recorded, the match stays due
                report.Throttled = true;
                return;
            }
            report.Fetched++;
            var recorded = time.GetUtcNow().UtcDateTime;
            // "No such film" soon after the match is "not yet": asked again, and only later taken as Halo's last word
            if (outcome is Fetch.None && recorded - played < _options.UnavailableAfter)
                outcome = new Fetch.Problem("Halo has no film of the match yet");
            Record(report, matchID, film, outcome, recorded);
            await context.SaveChangesAsync(ct);
            // A film's chunks are megabytes: don't hold them for the rest of the run
            context.ChangeTracker.Clear();
        }
    }

    /// <summary>What a fetch gave, on the match's film row: a new one, or the one whose earlier fetch failed.</summary>
    private void Record(MatchFilmsReport report, Guid matchID, MatchFilm? film, Fetch outcome, DateTime now)
    {
        switch (outcome)
        {
            case Fetch.Got got:
                if (film is null)
                    context.MatchFilms.Add(MatchFilm.Save(matchID, now, got.Facts, got.Chunks));
                else
                    film.SaveAfterFailure(now, got.Facts, got.Chunks);
                report.Saved++;
                break;
            case Fetch.None:
                if (film is null)
                    context.MatchFilms.Add(MatchFilm.Unavailable(matchID, now));
                else
                    film.UnavailableAfterFailure(now);
                report.Unavailable++;
                break;
            case Fetch.Problem problem:
                var retry = now + (problem.Recording ? _options.RetryRecordingAfter : _options.RetryFailedAfter);
                if (film is null)
                    context.MatchFilms.Add(MatchFilm.Failed(matchID, now, problem.Error, retry));
                else
                    film.FailAgain(now, problem.Error, retry);
                report.FetchFailed++;
                report.Lines.Add($"{matchID}: {JobSummary.Shorten(problem.Error, LineErrorLength)}");
                logger.LogWarning("Could not fetch the film of match {MatchID}: {Error}", matchID, problem.Error);
                break;
        }
    }

    private abstract record Fetch
    {
        public sealed record Got(FilmFacts Facts, List<FilmChunk> Chunks) : Fetch;
        public sealed record None : Fetch;
        public sealed record Throttled : Fetch;
        public sealed record Problem(string Error, bool Recording = false) : Fetch;
    }

    private async Task<Fetch> FetchOneAsync(Guid matchID, CancellationToken ct)
    {
        HaloApiResultContainer<Film, HaloApiErrorContainer> response;
        try
        {
            response = await halo.HIUGCDiscoverySpectateByMatchId(matchID.ToString());
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            return new Fetch.Problem($"no answer for the film's manifest ({e.GetType().Name})");
        }
        ct.ThrowIfCancellationRequested();

        if (response.Result is null)
        {
            return response.Error?.Code switch
            {
                404 or 410 => new Fetch.None(),
                429 => new Fetch.Throttled(),
                var code => new Fetch.Problem($"the film's manifest: {code?.ToString() ?? "no status"}, {HaloErrors.Describe(response.Error?.Message)}"),
            };
        }

        var plan = Plan(response.Result, _options);
        if (plan.Problem is not null)
            return plan.Problem;

        var chunks = new List<FilmChunk>(plan.Chunks.Count);
        foreach (var (index, type, size, url) in plan.Chunks)
        {
            try
            {
                chunks.Add(new FilmChunk(index, type, await downloader.DownloadAsync(url, size, ct)));
            }
            catch (Exception e) when (e is InvalidOperationException or HttpRequestException or IOException || (e is OperationCanceledException && !ct.IsCancellationRequested))
            {
                return new Fetch.Problem($"chunk {index}: {(e is InvalidOperationException ? e.Message : e.GetType().Name)}");
            }
        }
        var data = response.Result.CustomData;
        return new Fetch.Got(new FilmFacts(data.FilmMajorVersion, data.FilmMinorVersion, data.FilmLength), chunks);
    }

    private readonly record struct FilmPlan(List<(int Index, int Type, int Size, Uri Url)> Chunks, Fetch.Problem? Problem);

    /// <summary>
    /// What to download for a manifest: each chunk's number, kind, size and address, in order. A manifest that isn't a
    /// whole finished film within the limits is a problem instead, so nothing of it is downloaded.
    /// </summary>
    private static FilmPlan Plan(Film manifest, MatchFilmsOptions options)
    {
        static FilmPlan No(string error, bool recording = false) => new([], new Fetch.Problem(error, recording));

        var data = manifest.CustomData;
        if (data?.Chunks is null || data.Chunks.Length == 0 || string.IsNullOrEmpty(manifest.BlobStoragePathPrefix))
            return No("the film's manifest lists no chunks");
        if (!data.HasGameEnded)
            return No("Halo is still writing the film (its game has not ended)", recording: true);
        if (data.Chunks.Length > options.MaxChunks)
            return No($"the film has {data.Chunks.Length} chunks, more than {options.MaxChunks}");

        var ordered = data.Chunks.OrderBy(c => c.Index).ToList();
        var chunks = new List<(int, int, int, Uri)>(ordered.Count);
        long total = 0;
        for (var i = 0; i < ordered.Count; i++)
        {
            var chunk = ordered[i];
            if (chunk.Index != i)
                return No($"the film's manifest has no chunk {i}");
            if (chunk.ChunkSize <= 0 || chunk.ChunkSize > options.MaxChunkBytes)
                return No($"chunk {i} is {chunk.ChunkSize} bytes");
            total += chunk.ChunkSize;
            if (total > options.MaxFilmBytes)
                return No($"the film is larger than {options.MaxFilmBytes} bytes");
            var address = manifest.BlobStoragePathPrefix.TrimEnd('/') + "/" + (chunk.FileRelativePath ?? "").TrimStart('/');
            if (!Uri.TryCreate(address, UriKind.Absolute, out var url) || !FilmChunkDownloader.IsFilmStorage(url))
                return No($"chunk {i}'s address isn't in Halo's film storage");
            chunks.Add((i, chunk.ChunkType, chunk.ChunkSize, url));
        }
        return new FilmPlan(chunks, null);
    }

    private async Task DecodeAsync(MatchFilmsReport report, CancellationToken ct)
    {
        var take = Math.Max(0, _options.DecodesPerRun);
        if (take == 0 || !await context.MatchFilms.AnyAsync(MatchFilm.IsSaved, ct))
            return;
        var version = await decoder.VersionAsync(ct);
        if (version is null)
        {
            report.NoDecoder = true;
            return;
        }
        if (version.Length > MatchFilm.MaxDecoderLength)
            version = version[..MatchFilm.MaxDecoderLength];

        var due = await context.MatchFilms
            .Where(MatchFilm.IsSaved)
            .Where(f => f.Decoder == null || f.Decoder != version)
            .OrderByDescending(f => f.Match.EndTime ?? f.Match.StartTime)
            .ThenBy(f => f.MatchID)
            .Select(f => f.MatchID)
            .Take(take)
            .ToListAsync(ct);

        foreach (var matchID in due)
        {
            ct.ThrowIfCancellationRequested();
            report.Tried++;
            // Without its chunks: the decoder is given them one at a time, so a film (up to MaxFilmBytes) is never held whole
            var film = await context.MatchFilms.Include(f => f.Replay).FirstAsync(f => f.MatchID == matchID, ct);
            var result = await decoder.DecodeAsync(ChunksOf(matchID, ct), ct);
            var now = time.GetUtcNow().UtcDateTime;
            if (result.Replay is { } replay && Describe(replay) is { } facts)
            {
                film.Decode(now, version, facts.Format, Compress(replay), replay.Length, facts.MapAssetID, facts.MapVersionID);
                report.Decoded++;
            }
            else if (result.Unsupported)
            {
                film.CannotDecode(now, version, unsupported: true, error: null);
                report.Unsupported++;
            }
            else
            {
                var error = result.Error ?? "the decoder's replay isn't one this app reads";
                film.CannotDecode(now, version, unsupported: false, error);
                report.DecodeFailed++;
                report.Lines.Add($"{matchID}: {JobSummary.Shorten(error, LineErrorLength)}");
                logger.LogWarning("Could not decode the film of match {MatchID}: {Error}", matchID, error);
            }
            await context.SaveChangesAsync(ct);
            context.ChangeTracker.Clear();
        }
    }

    /// <summary>A saved film's chunks in order, each read from the database as it is asked for and not tracked.</summary>
    private async IAsyncEnumerable<(int Index, byte[] Content)> ChunksOf(Guid matchID, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var chunks = context.MatchFilms.AsNoTracking().Where(f => f.MatchID == matchID).SelectMany(f => f.Chunks);
        foreach (var index in await chunks.Select(c => c.Index).OrderBy(i => i).ToListAsync(ct))
            yield return (index, await chunks.Where(c => c.Index == index).Select(c => c.Content).FirstAsync(ct));
    }

    /// <summary>
    /// Gives the replays that have none their court: the newest first, a map at a time. A map another replay already has
    /// the court of is not read again; otherwise its file is fetched from Halo's map storage and read by the decoder. A
    /// map that can't be fetched or read is left for a later run (<see cref="MatchFilmsOptions.RetryFailedAfter"/> on).
    /// </summary>
    private async Task CourtsAsync(MatchFilmsReport report, CancellationToken ct)
    {
        var now = time.GetUtcNow().UtcDateTime;
        // A map that could not be fetched or read is not tried again every run
        var waiting = waits.Waiting(now);
        var due = await context.MatchFilms
            .Where(f => f.Replay != null && f.Replay.MapAssetID != null && f.Replay.MapVersionID != null && f.Replay.Court == null)
            .Where(f => !waiting.Contains(f.Replay!.MapVersionID!.Value))
            .OrderByDescending(f => f.Match.EndTime ?? f.Match.StartTime)
            .ThenBy(f => f.MatchID)
            .Select(f => new { f.MatchID, AssetID = f.Replay!.MapAssetID!.Value, VersionID = f.Replay.MapVersionID!.Value })
            .Take(Math.Max(0, _options.CourtsPerRun))
            .ToListAsync(ct);

        foreach (var map in due.GroupBy(d => (d.AssetID, d.VersionID)))
        {
            ct.ThrowIfCancellationRequested();
            var (assetID, versionID) = map.Key;
            var court = await context.MatchFilms
                .Where(f => f.Replay != null && f.Replay.MapAssetID == assetID && f.Replay.MapVersionID == versionID && f.Replay.Court != null)
                .Select(f => f.Replay!.Court)
                .FirstOrDefaultAsync(ct)
                ?? await ReadCourtAsync(assetID, versionID, ct);
            if (court is null)
            {
                waits.Wait(versionID, now + _options.RetryFailedAfter);
                report.CourtsFailed++;
                continue;
            }
            foreach (var matchID in map.Select(m => m.MatchID))
            {
                var film = await context.MatchFilms.Include(f => f.Replay).FirstAsync(f => f.MatchID == matchID, ct);
                film.GiveCourt(court);
                report.Courts++;
            }
            await context.SaveChangesAsync(ct);
            context.ChangeTracker.Clear();
        }
    }

    /// <summary>A map's court, from its file (kept, or from Halo's map storage: <see cref="MapFiles"/>); null (logged) when it can't be fetched or read.</summary>
    private async Task<string?> ReadCourtAsync(Guid assetID, Guid versionID, CancellationToken ct)
    {
        byte[] file;
        try
        {
            file = await maps.GetAsync(assetID, versionID, _options.MaxMapBytes, ct);
        }
        catch (Exception e) when (e is InvalidOperationException or HttpRequestException or IOException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            logger.LogWarning("Could not fetch map {AssetID} version {VersionID}: {Error}", assetID, versionID, e is InvalidOperationException ? e.Message : e.GetType().Name);
            return null;
        }
        var court = await decoder.CourtAsync(file, ct);
        if (court is { Length: > 0 and <= MatchReplay.MaxCourtLength })
            return court;
        // No court in it: perhaps a bad download, so it is not kept, and the next try fetches it again
        await maps.ForgetAsync(assetID, versionID, ct);
        return null;
    }

    /// <summary>What a replay file says of itself: its format's version and the map it was played on. Null when it isn't
    /// a replay file.</summary>
    internal static (int Format, Guid? MapAssetID, Guid? MapVersionID)? Describe(byte[] replay)
    {
        try
        {
            using var document = JsonDocument.Parse(replay);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("format", out var format) || !format.TryGetInt32(out var version))
                return null;
            Guid? Map(string name) =>
                root.TryGetProperty("map", out var map) && map.ValueKind == JsonValueKind.Object
                && map.TryGetProperty(name, out var id) && id.ValueKind == JsonValueKind.String && Guid.TryParse(id.GetString(), out var guid) ? guid : null;
            return (version, Map("asset_id"), Map("version_id"));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>A replay file as it is kept and served (<see cref="MatchReplay.ContentEncoding"/>).</summary>
    internal static byte[] Compress(byte[] replay)
    {
        using var output = new MemoryStream();
        using (var brotli = new BrotliStream(output, CompressionLevel.SmallestSize, leaveOpen: true))
            brotli.Write(replay);
        return output.ToArray();
    }
}

/// <summary>
/// Keeps league matches' theater films and decodes them (<see cref="MatchFilmSource.RunAsync"/>): every five minutes a run
/// fetches a few films, the most recently played match first, and decodes the saved films the decoder in use hasn't
/// tried. Once every league match has its film and replay, a run is two queries.
/// </summary>
[DisallowConcurrentExecution]
public sealed class MatchFilmJob(MatchFilmSource films, MapCourtModelSource courtModels, MapInfoSource? mapInfos = null, ModeInfoSource? modeInfos = null) : IJob
{
    public static readonly JobKey Key = new("match-films", RecurringJobs.Group);

    public static RecurringJob Definition => new()
    {
        Key = Key,
        Description = "Keeps the theater films of league matches from Halo Infinite, the most recent first, and decodes them into the replays the match page shows",
        DefaultSchedule = (trigger, now) => trigger
            .StartAt(now + TimeSpan.FromMinutes(6))
            .WithSimpleSchedule(s => s.WithInterval(TimeSpan.FromMinutes(5)).RepeatForever().WithMisfireInstruction(SimpleTriggerMisfireInstruction.NowWithExistingCount)),
    };

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        var report = await films.RunAsync(cancellationToken);
        var models = await courtModels.RunAsync(cancellationToken);
        // The names of the maps the replays were played on, from Halo's map service
        var maps = mapInfos is null ? null : await mapInfos.RunAsync(cancellationToken);
        // ... and of the game modes the matches were played in
        var modes = modeInfos is null ? null : await modeInfos.RunAsync(cancellationToken);
        context.Result = Report(report, models, maps, modes);
    }

    internal static JobRunReport Report(MatchFilmsReport report, MapCourtModelsReport? models = null, UgcInfosReport? maps = null, UgcInfosReport? modes = null)
    {
        var courtModels = models is null ? 0 : models.Requested + models.Finished + models.Failed;
        var names = (maps is null ? 0 : maps.Read + maps.Failed) + (modes is null ? 0 : modes.Read + modes.Failed);
        var nothing = report.Fetched == 0 && report.Tried == 0 && report.Courts == 0 && report.CourtsFailed == 0 && courtModels == 0 && names == 0;
        var summary = report.Disabled || nothing ? IdleSummary(report) : RunSummary(report);
        if (models is not null && courtModels > 0)
            summary = (summary.Length > 0 ? summary + "; " : "") + $"court models: {models.Requested} asked for, {models.Finished} kept, {models.Failed} failed";
        summary = Names(summary, "map names", maps);
        summary = Names(summary, "game mode names", modes);
        return Result(report, nothing, summary)
            .With("mapsRead", maps?.Read ?? 0).With("mapsFailed", maps?.Failed ?? 0)
            .With("modesRead", modes?.Read ?? 0).With("modesFailed", modes?.Failed ?? 0)
            .With("courtModelsRequested", models?.Requested ?? 0).With("courtModelsKept", models?.Finished ?? 0).With("courtModelsFailed", models?.Failed ?? 0)
            .With("saved", report.Saved).With("unavailable", report.Unavailable).With("fetchFailed", report.FetchFailed)
            .With("decoded", report.Decoded).With("unsupported", report.Unsupported).With("decodeFailed", report.DecodeFailed)
            .With("courts", report.Courts).With("courtsFailed", report.CourtsFailed);
    }

    /// <summary>The summary with what a run read of one kind's names, when it read or failed any.</summary>
    private static string Names(string summary, string what, UgcInfosReport? names) =>
        names is null || names.Read + names.Failed == 0 ? summary
            : (summary.Length > 0 ? summary + "; " : "") + $"{what}: {names.Read} read, {names.Failed} not found" + (names.Throttled ? " (Halo said to wait)" : "");

    /// <summary>A run with something to fetch or decode succeeded unless all it tried failed; one with nothing was skipped,
    /// but for Halo saying to wait.</summary>
    private static JobRunReport Result(MatchFilmsReport report, bool nothing, string summary)
    {
        if (report.Disabled || (nothing && !report.Throttled))
            return JobRunReport.Skipped(summary);
        var failed = report.FetchFailed + report.DecodeFailed + report.CourtsFailed;
        var done = report.Saved + report.Unavailable + report.Decoded + report.Unsupported + report.Courts;
        return failed > 0 && done == 0 ? JobRunReport.Failed(summary) : JobRunReport.Succeeded(summary);
    }

    /// <summary>Why a run fetched and decoded nothing.</summary>
    private static string IdleSummary(MatchFilmsReport report)
    {
        if (report.Disabled)
            return "The film job is turned off (MatchFilms:Enabled)";
        if (report.Throttled)
            return "Halo said to wait; the films wait";
        return report.NoDecoder ? "Every league match has its film; the decoder isn't installed, so none is decoded" : "Every league match has its film and replay";
    }

    /// <summary>What a run that fetched or decoded something did, with a line for each match that had a problem.</summary>
    private static string RunSummary(MatchFilmsReport report)
    {
        var parts = new List<string>();
        if (report.Fetched > 0)
            parts.Add($"{report.Saved} films saved, {report.Unavailable} not at Halo, {report.FetchFailed} to try again");
        if (report.Tried > 0)
            parts.Add($"{report.Decoded} decoded, {report.Unsupported} in a version the decoder doesn't read, {report.DecodeFailed} failed");
        if (report.Courts > 0 || report.CourtsFailed > 0)
            parts.Add($"{report.Courts} replays given their court, {report.CourtsFailed} maps not read");
        if (report.NoDecoder)
            parts.Add("the decoder isn't installed");
        if (report.Throttled)
            parts.Add("Halo said to wait");
        var summary = string.Join("; ", parts);
        return report.Lines.Count == 0 ? summary : JobSummary.Shorten(summary + ". " + string.Join("; ", report.Lines), JobSummary.MaxLength);
    }
}
