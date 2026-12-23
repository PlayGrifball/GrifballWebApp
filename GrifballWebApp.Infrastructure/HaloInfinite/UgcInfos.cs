using GrifballWebApp.Domain.Halo;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Surprenant.Grunt.Core;
using Surprenant.Grunt.Models;
using Surprenant.Grunt.Models.HaloInfinite.Foundation;
using HaloMap = Surprenant.Grunt.Models.HaloInfinite.Map;
using HaloMode = Surprenant.Grunt.Models.HaloInfinite.UGCGameVariant;

namespace GrifballWebApp.Infrastructure.HaloInfinite;

/// <summary>What a run did about the names of one kind of player-made asset (maps, game modes).</summary>
public sealed class UgcInfosReport
{
    public int Read { get; set; }
    public int Failed { get; set; }
    /// <summary>Set when Halo said to wait (or the Halo client cannot ask): the rest wait for the next run.</summary>
    public bool Throttled { get; set; }
}

/// <summary>
/// Keeps what Halo's UGC discovery says of every version of a kind of player-made asset the matches were played with
/// (<see cref="UgcInfo"/>): its name, description, author and the asset's latest version. A few a run: the ones never
/// read first, then the ones whose read is older than <see cref="StaleAfter"/> (an asset gets new versions), and a
/// failed one once its retry is due.
/// </summary>
public abstract class UgcInfoSource<TInfo, TAsset>(TimeProvider time, ILogger logger) where TInfo : UgcInfo where TAsset : Asset
{
    /// <summary>How many a run asks Halo about.</summary>
    public const int PerRun = 10;
    /// <summary>How old a read may be before it is asked about again.</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromDays(1);
    /// <summary>How long one the service could not say anything of is left alone.</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromHours(6);

    /// <summary>The kind, as messages name it ("map", "game mode").</summary>
    protected abstract string Kind { get; }
    protected abstract DbSet<TInfo> Infos { get; }
    /// <summary>Every version of the kind the matches were played with.</summary>
    protected abstract Task<List<(Guid AssetID, Guid VersionID)>> PlayedAsync(CancellationToken ct);
    protected abstract Task<HaloApiResultContainer<TAsset, HaloApiErrorContainer>> AskVersionAsync(Guid assetID, Guid versionID);
    protected abstract Task<HaloApiResultContainer<TAsset, HaloApiErrorContainer>> AskLatestAsync(Guid assetID);
    protected abstract TInfo NewRead(Guid assetID, Guid versionID, DateTime now, string name, string? description, string? author, Guid? latestVersionID);
    protected abstract TInfo NewUnread(Guid assetID, Guid versionID, DateTime now, string error, DateTime retryAfter);
    protected abstract Task SaveAsync(CancellationToken ct);

    public async Task<UgcInfosReport> RunAsync(CancellationToken ct = default)
    {
        var report = new UgcInfosReport();
        var now = time.GetUtcNow().UtcDateTime;
        var played = await PlayedAsync(ct);
        var known = await Infos.ToDictionaryAsync(m => (m.AssetID, m.VersionID), ct);
        var due = played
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
        await SaveAsync(ct);
        return report;
    }

    /// <summary>Asks about one version; false when Halo said to wait (the run stops).</summary>
    private async Task<bool> ReadAsync(Guid assetID, Guid versionID, TInfo? info, DateTime now, UgcInfosReport report)
    {
        var asked = await AskAsync(() => AskVersionAsync(assetID, versionID));
        if (asked.Throttled)
        {
            report.Throttled = true;
            return false;
        }
        if (asked.Asset is not { } asset || string.IsNullOrWhiteSpace(asset.PublicName))
        {
            var error = asked.Error ?? $"the {Kind} service named no {Kind}";
            if (info is null)
                Infos.Add(NewUnread(assetID, versionID, now, error, now + RetryAfter));
            else
                info.Fail(now, error, now + RetryAfter);
            report.Failed++;
            logger.LogWarning("The {Kind} {AssetID} version {VersionID} could not be read: {Error}", Kind, assetID, versionID, error);
            return true;
        }
        // Its latest version, to say when a match's is an older one; unknown when the service does not say
        var latest = await AskAsync(() => AskLatestAsync(assetID));
        if (latest.Throttled)
        {
            report.Throttled = true;
            return false;
        }
        var latestID = latest.Asset?.VersionId is { } id && id != Guid.Empty ? id : (Guid?)null;
        var author = asset.Contributors?.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c));
        if (info is null)
            Infos.Add(NewRead(assetID, versionID, now, asset.PublicName, asset.Description, author, latestID));
        else
            info.Refresh(now, asset.PublicName, asset.Description, author, latestID);
        report.Read++;
        return true;
    }

    private sealed record Asked(TAsset? Asset, string? Error, bool Throttled);

    private async Task<Asked> AskAsync(Func<Task<HaloApiResultContainer<TAsset, HaloApiErrorContainer>>> ask)
    {
        try
        {
            var response = await ask();
            if (response.Result is not null)
                return new Asked(response.Result, null, false);
            return response.Error?.Code == 429
                ? new Asked(null, null, true)
                : new Asked(null, $"the {Kind} service answered {response.Error?.Code.ToString() ?? "nothing"}: {HaloErrors.Describe(response.Error?.Message)}", false);
        }
        catch (NotSupportedException)
        {
            // A Halo client that cannot make this call (the gateway exposes only some): nothing kept, asked again next run
            return new Asked(null, null, true);
        }
        catch (HttpRequestException e)
        {
            return new Asked(null, $"no answer from the {Kind} service ({e.GetType().Name})", false);
        }
    }
}

/// <summary>The maps' names: every map version a replay was played on (<see cref="MapInfo"/>).</summary>
public sealed class MapInfoSource(GrifballContext context, IHaloInfiniteClient halo, TimeProvider time, ILogger<MapInfoSource> logger)
    : UgcInfoSource<MapInfo, HaloMap>(time, logger)
{
    protected override string Kind => "map";
    protected override DbSet<MapInfo> Infos => context.MapInfos;

    protected override async Task<List<(Guid AssetID, Guid VersionID)>> PlayedAsync(CancellationToken ct) =>
        (await context.MatchFilms
            .Where(f => f.Replay != null && f.Replay.MapAssetID != null && f.Replay.MapVersionID != null)
            .Select(f => new { AssetID = f.Replay!.MapAssetID!.Value, VersionID = f.Replay.MapVersionID!.Value })
            .Distinct()
            .ToListAsync(ct))
        .Select(m => (m.AssetID, m.VersionID)).ToList();

    protected override Task<HaloApiResultContainer<HaloMap, HaloApiErrorContainer>> AskVersionAsync(Guid assetID, Guid versionID) =>
        halo.HIUGCDiscoveryGetMap(assetID.ToString(), versionID.ToString());
    protected override Task<HaloApiResultContainer<HaloMap, HaloApiErrorContainer>> AskLatestAsync(Guid assetID) =>
        halo.HIUGCDiscoveryGetMapWithoutVersion(assetID.ToString());
    protected override MapInfo NewRead(Guid assetID, Guid versionID, DateTime now, string name, string? description, string? author, Guid? latestVersionID) =>
        MapInfo.Read(assetID, versionID, now, name, description, author, latestVersionID);
    protected override MapInfo NewUnread(Guid assetID, Guid versionID, DateTime now, string error, DateTime retryAfter) =>
        MapInfo.Unread(assetID, versionID, now, error, retryAfter);
    protected override Task SaveAsync(CancellationToken ct) => context.SaveChangesAsync(ct);
}

/// <summary>The game modes' names: every mode version a match was played in (<see cref="ModeInfo"/>).</summary>
public sealed class ModeInfoSource(GrifballContext context, IHaloInfiniteClient halo, TimeProvider time, ILogger<ModeInfoSource> logger)
    : UgcInfoSource<ModeInfo, HaloMode>(time, logger)
{
    protected override string Kind => "game mode";
    protected override DbSet<ModeInfo> Infos => context.ModeInfos;

    protected override async Task<List<(Guid AssetID, Guid VersionID)>> PlayedAsync(CancellationToken ct) =>
        (await context.Matches
            .Where(m => m.UgcGameVariantAssetID != null && m.UgcGameVariantVersionID != null)
            .Select(m => new { AssetID = m.UgcGameVariantAssetID!.Value, VersionID = m.UgcGameVariantVersionID!.Value })
            .Distinct()
            .ToListAsync(ct))
        .Select(m => (m.AssetID, m.VersionID)).ToList();

    protected override Task<HaloApiResultContainer<HaloMode, HaloApiErrorContainer>> AskVersionAsync(Guid assetID, Guid versionID) =>
        halo.HIUGCDiscoveryGetUgcGameVariant(assetID.ToString(), versionID.ToString());
    protected override Task<HaloApiResultContainer<HaloMode, HaloApiErrorContainer>> AskLatestAsync(Guid assetID) =>
        halo.HIUGCDiscoveryGetUgcGameVariantWithoutVersion(assetID.ToString());
    protected override ModeInfo NewRead(Guid assetID, Guid versionID, DateTime now, string name, string? description, string? author, Guid? latestVersionID) =>
        ModeInfo.Read(assetID, versionID, now, name, description, author, latestVersionID);
    protected override ModeInfo NewUnread(Guid assetID, Guid versionID, DateTime now, string error, DateTime retryAfter) =>
        ModeInfo.Unread(assetID, versionID, now, error, retryAfter);
    protected override Task SaveAsync(CancellationToken ct) => context.SaveChangesAsync(ct);
}
