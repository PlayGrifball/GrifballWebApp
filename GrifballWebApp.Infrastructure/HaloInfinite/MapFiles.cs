using GrifballWebApp.Domain.Halo;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Infrastructure.HaloInfinite;

/// <summary>
/// Map files (map.mvar) by map version: the kept one, else Halo's, kept the first time it is fetched (<see cref="MapFile"/>).
/// The film job reads a court from one and the court model job sends one to the render service; once kept, neither needs
/// Halo's map storage for that version again.
/// </summary>
public sealed class MapFiles(GrifballContext context, IFilmChunkDownloader downloader, TimeProvider time)
{
    /// <summary>
    /// The file of a map's version: the kept one, else Halo's (at most <paramref name="maxBytes"/>), then kept. Throws as
    /// <see cref="IFilmChunkDownloader.DownloadMapAsync"/> does when it was never kept and Halo does not give it.
    /// </summary>
    public async Task<byte[]> GetAsync(Guid assetID, Guid versionID, int maxBytes, CancellationToken ct)
    {
        if (await KeptAsync(assetID, versionID, ct) is { } kept)
            return kept;
        var content = await downloader.DownloadMapAsync(assetID, versionID, maxBytes, ct);
        var file = MapFile.Keep(assetID, versionID, content, time.GetUtcNow().UtcDateTime);
        context.MapFiles.Add(file);
        try
        {
            await context.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Another run kept the same version meanwhile: one file a version, and it is the same file. Anything else
            // is the database's own failure.
            context.Entry(file).State = EntityState.Detached;
            if (await KeptAsync(assetID, versionID, ct) is null)
                throw;
            return content;
        }
        // Megabytes: the caller's context does not hold them for the rest of its run
        context.Entry(file).State = EntityState.Detached;
        return content;
    }

    private async Task<byte[]?> KeptAsync(Guid assetID, Guid versionID, CancellationToken ct) =>
        await context.MapFiles.AsNoTracking()
            .Where(f => f.MapAssetID == assetID && f.MapVersionID == versionID)
            .Select(f => f.Content)
            .FirstOrDefaultAsync(ct);
}
