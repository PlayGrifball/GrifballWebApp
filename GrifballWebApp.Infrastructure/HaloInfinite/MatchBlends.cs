using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using GrifballWebApp.Application.Jobs;
using GrifballWebApp.Application.MatchDetails;
using GrifballWebApp.Application.Spartan;
using GrifballWebApp.Domain.Halo;
using GrifballWebApp.Infrastructure.Jobs;
using GrifballWebApp.Infrastructure.Spartan;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PlayGrifball.InfiniteSpartanRender.Client;
using Quartz;

namespace GrifballWebApp.Infrastructure.HaloInfinite;

/// <summary>Where a match's file stands at the render service.</summary>
public enum MatchBlendState
{
    /// <summary>Waiting for its turn, or being made.</summary>
    Pending,
    Done,
    Failed,
    /// <summary>The render service does not know it (it restarted, or no longer keeps the file).</summary>
    Unknown,
}

public sealed record MatchBlendAnswer(MatchBlendState State, string? Error = null);

/// <summary>The render service's match files (its <c>POST /matches</c>): a match as a tar in, a Blender file out.</summary>
public interface IMatchBlendRenderer
{
    /// <summary>Hands a match over (<see cref="MatchBlendTar"/>) and gives the job's ID; null when the render service takes none now.</summary>
    /// <exception cref="InvalidOperationException">The render service refused this match, or makes no matches (an older one).</exception>
    Task<string?> SubmitAsync(Stream tar, CancellationToken ct);

    Task<MatchBlendAnswer> GetAsync(string renderID, CancellationToken ct);

    /// <summary>The finished file, or the part of it the Range header names; null when it is not there (any more).</summary>
    Task<MatchBlendContent?> OpenAsync(string renderID, string? range, CancellationToken ct);
}

public sealed class HttpMatchBlendRenderer(HttpClient http) : IMatchBlendRenderer
{
    /// <summary>How long one look may take: a page waits for it. (A match on its way there, or its file, takes minutes.)</summary>
    public static readonly TimeSpan LookFor = TimeSpan.FromSeconds(10);

    private sealed record Answer(string? Id, string? State, string? Error);

    public async Task<string?> SubmitAsync(Stream tar, CancellationToken ct)
    {
        using var content = new StreamContent(tar);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/x-tar");
        using var response = await http.PostAsync("matches", content, ct);
        if (response.StatusCode is HttpStatusCode.ServiceUnavailable or HttpStatusCode.TooManyRequests)
            return null;
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed)
            throw new InvalidOperationException("The render service makes no Blender files of matches yet");
        if (response.StatusCode is HttpStatusCode.BadRequest)
            throw new InvalidOperationException($"The render service refused the match: {(await response.Content.ReadFromJsonAsync<Answer>(ct))?.Error}");
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<Answer>(ct))?.Id is { Length: > 0 } id ? id : throw new InvalidOperationException("The render service gave the match no ID");
    }

    public async Task<MatchBlendAnswer> GetAsync(string renderID, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(LookFor);
        using var response = await http.GetAsync($"matches/{Uri.EscapeDataString(renderID)}", limit.Token);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return new MatchBlendAnswer(MatchBlendState.Unknown);
        response.EnsureSuccessStatusCode();
        var answer = await response.Content.ReadFromJsonAsync<Answer>(limit.Token);
        return answer?.State switch
        {
            "done" => new MatchBlendAnswer(MatchBlendState.Done),
            "failed" => new MatchBlendAnswer(MatchBlendState.Failed, answer.Error),
            "queued" or "running" => new MatchBlendAnswer(MatchBlendState.Pending),
            _ => new MatchBlendAnswer(MatchBlendState.Unknown),
        };
    }

    public async Task<MatchBlendContent?> OpenAsync(string renderID, string? range, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"matches/{Uri.EscapeDataString(renderID)}/file");
        // (one that cannot be read asks for the whole, as a server may answer any Range)
        if (RangeHeaderValue.TryParse(range, out var part))
            request.Headers.Range = part;
        var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
        {
            var length = response.Content.Headers.ContentRange?.ToString();
            response.Dispose();
            return new MatchBlendContent(new CourtModelContent(Stream.Null, () => ValueTask.CompletedTask), 0, length) { OutOfRange = true };
        }
        if (!response.IsSuccessStatusCode)
        {
            response.Dispose();
            return response.StatusCode is HttpStatusCode.NotFound ? null : throw new HttpRequestException("The render service did not give the match's file", null, response.StatusCode);
        }
        var body = await response.Content.ReadAsStreamAsync(ct);
        var content = new CourtModelContent(body, () =>
        {
            response.Dispose();
            return ValueTask.CompletedTask;
        });
        return new MatchBlendContent(content, response.Content.Headers.ContentLength, response.StatusCode == HttpStatusCode.PartialContent ? response.Content.Headers.ContentRange?.ToString() : null);
    }
}

/// <summary>Writes what a match's Blender file is made from.</summary>
public interface IMatchBlendTar
{
    /// <summary>Writes the match to <paramref name="into"/> (which can seek) as a tar, file by file, none of them whole in memory but the small ones.</summary>
    /// <exception cref="InvalidOperationException">The site lacks what the file is made of; the message says what, for the page.</exception>
    Task WriteAsync(Guid matchID, Stream into, CancellationToken ct);
}

/// <summary>
/// A match as the render service takes it: a tar of its replay, its map's own files and court, its players' models and first-person
/// arms, and the clips, the ball, the Thruster and the sounds they play with (the names are the render service's). A player with
/// no rendered Spartan stands in the file as a plain Mark VII.
/// </summary>
public sealed class MatchBlendTar(
    GrifballContext context,
    ICourtModelFiles courts,
    ISpartanFiles spartans,
    ISpartanClipFiles clips,
    MapFiles maps,
    InfiniteSpartanRenderClient client,
    IOptions<MatchFilmsOptions> options,
    ILogger<MatchBlendTar> logger) : IMatchBlendTar
{
    private const string Full = "glb";

    /// <summary>A player's files: what the site keeps each as, what the match has it as, and its size at the render service.</summary>
    private static readonly (string Kept, string Name, string Size)[] Models =
        [(Full, "full", "small"), ("glb-lite", "lite", SpartanLoadout.Lite), (SpartanService.FirstPersonArms, "fp", SpartanRenderSource.FirstPersonSize)];

    /// <summary>What every match has beside its own: the kept files' keys, their names, and whether a match can do without.</summary>
    private static IEnumerable<(string Key, string Name, bool Needed)> Shared() =>
    [
        .. SpartanClips.WeaponClasses.Select(w => (w, $"clips-{w}.glb", true)),
        .. SpartanClips.WeaponClasses.Select(w => (SpartanClips.FirstPersonKey(w), $"fpclips-{w}.glb", true)),
        (SpartanClips.BallModel, "ball.glb", true),
        (SpartanClips.Shared, "clips-shared.glb", false),
        (SpartanClips.ThrusterModel, "thruster.glb", false),
        (SpartanClips.Sounds, "sounds.glb", false),
    ];

    public async Task WriteAsync(Guid matchID, Stream into, CancellationToken ct)
    {
        var match = await context.MatchFilms.AsNoTracking().Where(f => f.MatchID == matchID && f.Replay != null)
            .Select(f => new { f.Replay!.Content, f.Replay.MapAssetID, f.Replay.MapVersionID }).FirstOrDefaultAsync(ct)
            ?? throw new InvalidOperationException("The match has no replay");
        if (match.MapAssetID is not { } asset || match.MapVersionID is not { } version)
            throw new InvalidOperationException("The match's replay names no map");
        using var replay = new MemoryStream();
        await using (var compressed = new BrotliStream(new MemoryStream(match.Content), CompressionMode.Decompress))
            await compressed.CopyToAsync(replay, ct);

        await using var tar = new TarWriter(into, TarEntryFormat.Pax, leaveOpen: true);
        await AddAsync(tar, "replay.json", replay, ct);
        await AddAsync(tar, "map.mvar", new MemoryStream(await maps.GetAsync(asset, version, options.Value.MaxMapBytes, ct)), ct);
        if (await LightProbesAsync(asset, version, ct) is { } probes)
            await AddAsync(tar, "lightprobes.blob", new MemoryStream(probes), ct);
        if (!await AddAsync(tar, "court.glb", await courts.OpenAsync(asset, version, phone: false, ct), ct))
            throw new InvalidOperationException("The match's map has no 3D court yet");
        foreach (var (key, name, needed) in Shared())
            if (!await AddAsync(tar, name, await clips.OpenAsync(key, ct), ct) && needed)
                throw new InvalidOperationException($"The site has no {name} from the render service yet");
        await AddPlayersAsync(tar, PlayersOf(replay), ct);
    }

    /// <summary>The replay's players: their IDs in it, and their Xbox accounts when it knows them.</summary>
    private static List<(int Id, long? Xuid)> PlayersOf(MemoryStream replay)
    {
        replay.Position = 0;
        using var document = JsonDocument.Parse(replay);
        return [.. document.RootElement.GetProperty("players").EnumerateArray().Select(p => (p.GetProperty("id").GetInt32(),
            p.TryGetProperty("xuid", out var xuid) && long.TryParse(xuid.ToString(), out var account) ? account : (long?)null))];
    }

    private async Task AddPlayersAsync(TarWriter tar, List<(int Id, long? Xuid)> players, CancellationToken ct)
    {
        var accounts = players.Select(p => p.Xuid).OfType<long>().ToList();
        // Only those with a model and arms: a Spartan rendered before there were arms is stood in for whole, not in part
        string[] needed = [Full, SpartanService.FirstPersonArms];
        var users = await context.Users.AsNoTracking().Where(u => u.XboxUserID != null && accounts.Contains(u.XboxUserID.Value)).Select(u => new { u.Id, Xuid = u.XboxUserID!.Value })
            .Where(u => context.UserSpartanFiles.Count(f => f.UserId == u.Id && needed.Contains(f.Name)) == needed.Length).ToDictionaryAsync(u => u.Xuid, u => u.Id, ct);
        var plain = new Dictionary<string, byte[]>();
        foreach (var (id, xuid) in players)
        {
            int? user = xuid is { } account && users.TryGetValue(account, out var known) ? known : null;
            foreach (var (kept, name, size) in Models)
            {
                await using var file = user is { } own ? await spartans.OpenAsync(own, kept, ct) : null;
                if (file is null && !plain.ContainsKey(kept))
                    plain[kept] = await PlainAsync(size, ct);
                await AddAsync(tar, $"{name}-{id}.glb", file?.Content ?? new MemoryStream(plain[kept]), ct);
            }
        }
    }

    /// <summary>
    /// A plain Spartan's model, from the render service (which keeps it once it is made), with the hammer and the sword as every rendered one has them: for a
    /// player who has none. Also the light one alone, for a Spartan rendered without a stance, which has none: only its skeleton and how it holds its
    /// weapons are read, which are everyone's alike, and the player is seen as their own full model.
    /// </summary>
    private async Task<byte[]> PlainAsync(string size, CancellationToken ct)
    {
        // (the arms hold no pose)
        var poses = size == SpartanRenderSource.FirstPersonSize ? null
            : ((await client.GetCatalogAsync(ct)).Poses ?? []).Where(p => p.Weapon is { } held && SpartanRenderSource.ExtraPoseWeapons.Contains(held)).Select(p => p.Stance).ToList();
        return await client.RenderAsync(new SpartanLoadout { Core = "Mark VII", Output = "glb", Size = size, Priority = SpartanPriority.Asked, ExtraPoses = poses }, TimeSpan.FromSeconds(5), ct);
    }

    /// <summary>The map's light probes, from Halo; null when it has none, or Halo does not give them: its file is then made without.</summary>
    private async Task<byte[]?> LightProbesAsync(Guid asset, Guid version, CancellationToken ct)
    {
        try
        {
            return await maps.LightProbesAsync(asset, version, options.Value.MaxLightProbesBytes, ct);
        }
        catch (Exception e) when (e is InvalidOperationException or HttpRequestException or IOException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            logger.LogWarning("Could not fetch the light probes of map {AssetID} version {VersionID}: the match's Blender file is made without them: {Error}", asset, version, e.GetType().Name);
            return null;
        }
    }

    private static async Task<bool> AddAsync(TarWriter tar, string name, CourtModelContent? file, CancellationToken ct)
    {
        if (file is null)
            return false;
        await using (file)
            await AddAsync(tar, name, file.Content, ct);
        return true;
    }

    private static Task AddAsync(TarWriter tar, string name, Stream content, CancellationToken ct)
    {
        if (content.CanSeek)
            content.Position = 0;
        return tar.WriteEntryAsync(new PaxTarEntry(TarEntryType.RegularFile, name) { DataStream = content }, ct);
    }
}

/// <param name="RequestedByUserID">Who queued it (it runs as them); null for none.</param>
public sealed record MatchBlendRequest(Guid MatchID, int? RequestedByUserID = null) : IRequestedByUser;

/// <summary>
/// Has a match made into a Blender file (from its page): gathers what it is made of, hands that to the render service and follows
/// it until the file is made there, which its report names (<see cref="MatchBlends.RenderMetric"/>). One at a time across the pods: each is
/// hundreds of megabytes, and the render service makes one at a time anyway.
/// </summary>
[DisallowConcurrentExecution]
[ExecutionGroup(JobsServiceCollectionExtensions.MatchBlends)]
public sealed class MatchBlendJob(IMatchBlendTar match, IMatchBlendRenderer renderer, TimeProvider time, ILogger<MatchBlendJob> logger) : IJob<MatchBlendRequest>
{
    public const string Description = "Makes a match into a Blender file at the Spartan render service (from the match's page)";

    /// <summary>A match's run: one queued or running at a time.</summary>
    public static string RunName(Guid matchID) => $"match-blend-{matchID:N}";

    /// <summary>How long the whole may take, its wait for the render service's other work with it.</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromHours(2);
    /// <summary>How long making one takes, about: for how far it got.</summary>
    private static readonly TimeSpan Usual = TimeSpan.FromMinutes(12);
    public static readonly TimeSpan LookEvery = TimeSpan.FromSeconds(10);
    /// <summary>The wait before a match is handed over again: the render service was busy, or did not answer.</summary>
    public static readonly TimeSpan HandOverEvery = TimeSpan.FromMinutes(1);
    /// <summary>How many times in a row the render service may not answer: it is then down, not only starting again.</summary>
    public const int MostUnanswered = 10;

    public async ValueTask Execute(IJobExecutionContext context, MatchBlendRequest input, CancellationToken cancellationToken = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(Longest);
        try
        {
            context.ReportProgress(0, "Gathering the match, its map and its Spartans");
            var id = await HandOverAsync(input.MatchID, () => context.ReportProgress(10, "Handing the match to the render service"), limit.Token);
            await FollowAsync(id, (percent, message) => context.ReportProgress(percent, message), limit.Token);
            context.Result = JobRunReport.Succeeded("The match's Blender file is made").With(MatchBlends.RenderMetric, id);
        }
        catch (Exception e) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(e, "The Blender file of match {MatchID} was not made", input.MatchID);
            context.Result = JobRunReport.Failed(Describe(e));
        }
    }

    /// <summary>What the page says of a failure: ours as it is, another's in words of ours.</summary>
    private static string Describe(Exception e) => e switch
    {
        InvalidOperationException => e.Message,
        OperationCanceledException => "It took too long",
        HttpRequestException or IOException or SpartanRenderException => "The render service did not answer",
        _ => "Something went wrong",
    };

    private async Task<string> HandOverAsync(Guid matchID, Action sending, CancellationToken ct)
    {
        ReadyFolder();
        // On disk, not in memory: some 300 MB, sent again as it is while the render service is busy
        await using var tar = new FileStream(Path.Combine(TemporaryFolder, $"{Guid.NewGuid():N}.tar"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920,
            FileOptions.Asynchronous | FileOptions.DeleteOnClose);
        var written = false;
        for (var unanswered = 0; ;)
        {
            try
            {
                if (!written)
                {
                    tar.SetLength(0);
                    await match.WriteAsync(matchID, tar, ct);
                    written = true;
                    sending();
                }
                tar.Position = 0;
                if (await renderer.SubmitAsync(new Unclosed(tar), ct) is { } id)
                    return id;
                unanswered = 0;
            }
            catch (Exception e) when (MayPass(e, ct) && ++unanswered < MostUnanswered)
            {
                logger.LogWarning("The render service did not take match {MatchID}, which is handed over again: {Error}", matchID, e.GetType().Name);
            }
            await Task.Delay(HandOverEvery, time, ct);
        }
    }

    /// <summary>Whether a failure is the render service's for a moment (it starts again, or is busy), not the match's.</summary>
    private static bool MayPass(Exception e, CancellationToken ct) => e is HttpRequestException or IOException or SpartanRenderException { StatusCode: HttpStatusCode.ServiceUnavailable or HttpStatusCode.TooManyRequests }
        || (e is OperationCanceledException && !ct.IsCancellationRequested);

    /// <summary>Where a match is on its way to the render service.</summary>
    public string TemporaryFolder { get; init; } = Path.Combine(Path.GetTempPath(), "grif-matches");

    /// <summary>Makes the folder, and deletes what a process that was killed on the way left there (a container's /tmp outlives it).</summary>
    private void ReadyFolder()
    {
        var old = time.GetUtcNow().UtcDateTime - Longest;
        try
        {
            foreach (var left in Directory.CreateDirectory(TemporaryFolder).EnumerateFiles("*.tar").Where(f => f.LastWriteTimeUtc < old))
                left.Delete();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Could not ready the folder the matches go in: {Error}", e.GetType().Name);
        }
    }

    private async Task FollowAsync(string id, Action<int, string> report, CancellationToken ct)
    {
        var began = time.GetUtcNow();
        while (true)
        {
            var answer = await LookAsync(id, ct);
            if (answer.State == MatchBlendState.Done)
                return;
            if (answer.State == MatchBlendState.Failed)
                throw new InvalidOperationException(answer.Error ?? "The render service could not make the file");
            if (answer.State == MatchBlendState.Unknown)
                throw new InvalidOperationException("The render service restarted while it made the file: try once more");
            report(15 + (int)(80 * Math.Min(1, (time.GetUtcNow() - began) / Usual)), "Building the Blender file (some ten minutes)");
            await Task.Delay(LookEvery, time, ct);
        }
    }

    /// <summary>A look that got no answer is no failure: the render service is asked again.</summary>
    private async Task<MatchBlendAnswer> LookAsync(string id, CancellationToken ct)
    {
        try
        {
            return await renderer.GetAsync(id, ct);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return new MatchBlendAnswer(MatchBlendState.Pending);
        }
    }

    /// <summary>The tar as a request's body, which lets go of what it sent: the file is sent again when it was not taken.</summary>
    private sealed class Unclosed(Stream file) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => file.Length;
        public override long Position { get => file.Position; set => file.Position = value; }
        public override int Read(byte[] buffer, int offset, int count) => file.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => file.ReadAsync(buffer, cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => file.Seek(offset, origin);
        public override void Flush() => file.Flush();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

/// <summary>The matches' Blender files (<see cref="IMatchBlends"/>) as runs of <see cref="MatchBlendJob"/>: where one is comes from the jobs' status and history, the file from the render service.</summary>
public sealed class MatchBlends(OnDemandJobs jobs, IMatchBlendRenderer renderer, GrifballContext context, ILogger<MatchBlends> logger) : IMatchBlends
{
    /// <summary>What a run's report names the file at the render service by.</summary>
    public const string RenderMetric = "render";

    private Task<bool> HasReplayAsync(Guid matchID, CancellationToken ct) => context.MatchFilms.AnyAsync(f => f.MatchID == matchID && f.Replay != null, ct);

    public async Task<MatchBlendDto?> QueueAsync(Guid matchID, int? requestedByUserID, CancellationToken ct = default)
        => !await HasReplayAsync(matchID, ct) ? null
            : await DescribeAsync(matchID, await jobs.Enqueue<MatchBlendJob, MatchBlendRequest>(MatchBlendJob.RunName(matchID), new MatchBlendRequest(matchID, requestedByUserID),
                $"Match {matchID}", JobsServiceCollectionExtensions.MatchBlends, ct), ct);

    public async Task<MatchBlendDto?> StatusAsync(Guid matchID, CancellationToken ct = default)
        => await HasReplayAsync(matchID, ct) ? await DescribeAsync(matchID, await jobs.Status<MatchBlendJob>(MatchBlendJob.RunName(matchID), ct), ct) : null;

    public async Task<MatchBlendContent?> OpenAsync(Guid matchID, string? range, string? ifRange, CancellationToken ct = default)
    {
        if (RenderOf(await jobs.LastSucceeded<MatchBlendJob>(MatchBlendJob.RunName(matchID), ct)) is not { } id)
            return null;
        var tag = $"\"{id}\"";
        // A part of another file than the one there now would not fit what the caller has: the whole of this one
        var part = string.IsNullOrEmpty(ifRange) || ifRange == tag ? range : null;
        return await renderer.OpenAsync(id, part, ct) is { } file ? file with { ETag = tag } : null;
    }

    /// <summary>The file a run made, by its ID at the render service.</summary>
    private static string? RenderOf(OnDemandRunDto? run) => run is null ? null : DatabaseBackup.BackupRuns.Text(DatabaseBackup.BackupRuns.ParseMetrics(run.MetricsJson), RenderMetric);

    /// <summary>The file is the last one that was made: one that could not be made again since leaves it there, and says why.</summary>
    private async Task<MatchBlendDto> DescribeAsync(Guid matchID, OnDemandJobStatusDto status, CancellationToken ct)
    {
        var made = await jobs.LastSucceeded<MatchBlendJob>(MatchBlendJob.RunName(matchID), ct);
        var shown = made ?? status.LastRun;
        return new MatchBlendDto
        {
            State = status.State,
            Progress = status.Progress,
            ProgressMessage = status.ProgressMessage,
            Ready = RenderOf(made) is { } id && await IsThereAsync(id, ct),
            FinishedAt = shown?.FiredAt.AddMilliseconds(shown.DurationMs),
            Error = status.LastRun?.Error,
        };
    }

    /// <summary>Whether the render service still keeps the file; taken to when it does not answer (the download then says so).</summary>
    private async Task<bool> IsThereAsync(string id, CancellationToken ct)
    {
        try
        {
            return (await renderer.GetAsync(id, ct)).State == MatchBlendState.Done;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            logger.LogWarning("The render service did not say whether it keeps a match's file: {Error}", e.GetType().Name);
            return true;
        }
    }
}
