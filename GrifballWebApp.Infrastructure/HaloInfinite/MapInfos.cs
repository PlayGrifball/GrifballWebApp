using GrifballWebApp.Domain.Halo;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Surprenant.Grunt.Core;

namespace GrifballWebApp.Infrastructure.HaloInfinite;

/// <summary>What a run did about the maps' names.</summary>
public sealed class MapInfosReport
{
    public int Read { get; set; }
    public int Failed { get; set; }
    /// <summary>Set when Halo said to wait: the rest wait for the next run.</summary>
    public bool Throttled { get; set; }
}

/// <summary>
/// Keeps what Halo's map service says of every map version a replay was played on (<see cref="MapInfo"/>): its name,
/// description, author and the map's latest version. A few a run: the ones never read first, then the ones whose read
/// is older than <see cref="StaleAfter"/> (a map gets new versions), and a failed one once its retry is due.
/// </summary>
public sealed class MapInfoSource(GrifballContext context, IHaloInfiniteClient halo, TimeProvider time, ILogger<MapInfoSource> logger)
{
    /// <summary>How many maps a run asks Halo about.</summary>
    public const int PerRun = 10;
    /// <summary>How old a read may be before the map is asked about again.</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromDays(1);
    /// <summary>How long a map the service could not say anything of is left alone.</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromHours(6);

    public async Task<MapInfosReport> RunAsync(CancellationToken ct = default)
    {
        var report = new MapInfosReport();
        var now = time.GetUtcNow().UtcDateTime;
        var maps = await context.MatchFilms
            .Where(f => f.Replay != null && f.Replay.MapAssetID != null && f.Replay.MapVersionID != null)
            .Select(f => new { AssetID = f.Replay!.MapAssetID!.Value, VersionID = f.Replay.MapVersionID!.Value })
            .Distinct()
            .ToListAsync(ct);
        var known = await context.MapInfos.ToDictionaryAsync(m => (m.MapAssetID, m.MapVersionID), ct);
        var due = maps
            .Select(m => (m.AssetID, m.VersionID, Info: known.GetValueOrDefault((m.AssetID, m.VersionID))))
            .Where(m => m.Info is null || m.Info.IsDue(now, StaleAfter))
            // Never read first, then the oldest read
            .OrderBy(m => m.Info is null ? DateTime.MinValue : m.Info.CheckedAt)
            .Take(PerRun)
            .ToList();
        foreach (var (assetID, versionID, info) in due)
        {
            ct.ThrowIfCancellationRequested();
            if (!await ReadAsync(assetID, versionID, info, now, report))
                break;
        }
        await context.SaveChangesAsync(ct);
        return report;
    }

    /// <summary>Asks about one map version; false when Halo said to wait (the run stops).</summary>
    private async Task<bool> ReadAsync(Guid assetID, Guid versionID, MapInfo? info, DateTime now, MapInfosReport report)
    {
        var asked = await AskAsync(() => halo.HIUGCDiscoveryGetMap(assetID.ToString(), versionID.ToString()));
        if (asked.Throttled)
        {
            report.Throttled = true;
            return false;
        }
        if (asked.Map is not { } map || string.IsNullOrWhiteSpace(map.PublicName))
        {
            var error = asked.Error ?? "the map service named no map";
            if (info is null)
                context.MapInfos.Add(MapInfo.Unread(assetID, versionID, now, error, now + RetryAfter));
            else
                info.Fail(now, error, now + RetryAfter);
            report.Failed++;
            logger.LogWarning("Map {AssetID} version {VersionID} could not be read: {Error}", assetID, versionID, error);
            return true;
        }
        // Its latest version, to say when a replay's is an older one; unknown when the service does not say
        var latest = await AskAsync(() => halo.HIUGCDiscoveryGetMapWithoutVersion(assetID.ToString()));
        if (latest.Throttled)
        {
            report.Throttled = true;
            return false;
        }
        var latestID = latest.Map?.VersionId is { } id && id != Guid.Empty ? id : (Guid?)null;
        var author = map.Contributors?.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c));
        if (info is null)
            context.MapInfos.Add(MapInfo.Read(assetID, versionID, now, map.PublicName, map.Description, author, latestID));
        else
            info.Refresh(now, map.PublicName, map.Description, author, latestID);
        report.Read++;
        return true;
    }

    private sealed record Asked(Surprenant.Grunt.Models.HaloInfinite.Map? Map, string? Error, bool Throttled);

    private static async Task<Asked> AskAsync(Func<Task<Surprenant.Grunt.Models.HaloApiResultContainer<Surprenant.Grunt.Models.HaloInfinite.Map, Surprenant.Grunt.Models.HaloApiErrorContainer>>> ask)
    {
        try
        {
            var response = await ask();
            if (response.Result is not null)
                return new Asked(response.Result, null, false);
            return response.Error?.Code == 429
                ? new Asked(null, null, true)
                : new Asked(null, $"the map service answered {response.Error?.Code.ToString() ?? "nothing"}: {HaloErrors.Describe(response.Error?.Message)}", false);
        }
        catch (NotSupportedException)
        {
            // A Halo client that cannot make this call (the gateway exposes only some): nothing kept, asked again next run
            return new Asked(null, null, true);
        }
        catch (HttpRequestException e)
        {
            return new Asked(null, $"no answer from the map service ({e.GetType().Name})", false);
        }
    }
}
