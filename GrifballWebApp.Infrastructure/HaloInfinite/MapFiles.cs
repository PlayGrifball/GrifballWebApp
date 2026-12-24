using GrifballWebApp.Domain.Halo;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace GrifballWebApp.Infrastructure.HaloInfinite;

/// <summary>
/// Map files (map.mvar) by map version: the kept one, else Halo's, kept the first time it is fetched (<see cref="MapFile"/>).
/// The film job reads a court from one and the court model job sends one to the render service; once kept, neither needs
/// Halo's map storage for that version again. Keeping is a cache: a file that cannot be kept is still given, and one
/// the decoder reads no court from, or the render service refuses, is let go of (<see cref="ForgetAsync"/>) so a bad
/// download is not kept for good.
/// </summary>
public sealed class MapFiles(GrifballContext context, IFilmChunkDownloader downloader, TimeProvider time, ILogger<MapFiles> logger)
{
    /// <summary>
    /// The file of a map's version: the kept one, else Halo's (then kept), at most <paramref name="maxBytes"/> either
    /// way. Throws as <see cref="IFilmChunkDownloader.DownloadMapAsync"/> does when it was never kept and Halo does not
    /// give it, and <see cref="InvalidOperationException"/> for a kept file over the limit.
    /// </summary>
    public async Task<byte[]> GetAsync(Guid assetID, Guid versionID, int maxBytes, CancellationToken ct)
    {
        if (await KeptAsync(assetID, versionID, ct) is { } kept)
            return kept.Length <= maxBytes ? kept
                : throw new InvalidOperationException($"The kept map file is {kept.Length} bytes, larger than the {maxBytes} a map may be");
        var content = await downloader.DownloadMapAsync(assetID, versionID, maxBytes, ct);
        var file = MapFile.Keep(assetID, versionID, content, time.GetUtcNow().UtcDateTime);
        context.MapFiles.Add(file);
        try
        {
            await context.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e)
        {
            // Another run kept the same version meanwhile (the same file), or the database would not take it: either
            // way the file came, and is given
            if (await KeptAsync(assetID, versionID, ct) is null)
                logger.LogWarning(e, "Could not keep the file of map {AssetID} version {VersionID}; it is fetched again next time", assetID, versionID);
        }
        finally
        {
            // Megabytes: the caller's context does not hold them for the rest of its run
            context.Entry(file).State = EntityState.Detached;
        }
        return content;
    }

    /// <summary>The baked light probes of a map's version, from Halo (not kept: only its court model asks for them); null when it has none.</summary>
    public Task<byte[]?> LightProbesAsync(Guid assetID, Guid versionID, int maxBytes, CancellationToken ct) =>
        downloader.DownloadLightProbesAsync(assetID, versionID, maxBytes, ct);

    /// <summary>Lets go of a map version's kept file: the next <see cref="GetAsync"/> fetches it from Halo again.</summary>
    public Task ForgetAsync(Guid assetID, Guid versionID, CancellationToken ct) =>
        context.MapFiles.Where(f => f.MapAssetID == assetID && f.MapVersionID == versionID).ExecuteDeleteAsync(ct);

    private async Task<byte[]?> KeptAsync(Guid assetID, Guid versionID, CancellationToken ct) =>
        await context.MapFiles.AsNoTracking()
            .Where(f => f.MapAssetID == assetID && f.MapVersionID == versionID)
            .Select(f => f.Content)
            .FirstOrDefaultAsync(ct);
}
