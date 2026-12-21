using GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Domain.Halo;

/// <summary>
/// A map version's file (map.mvar) as Halo's map storage gave it, kept the first time it was fetched: a court is read
/// from it and its 3D model made from it again (a better render service, a replay of a new match), and Halo may one day
/// stop serving it. A version's file never changes, so it is kept as it came, once.
/// </summary>
[AggregateRoot]
public class MapFile
{
    /// <summary>For EF.</summary>
    private MapFile() { }

    private MapFile(Guid mapAssetID, Guid mapVersionID, byte[] content, DateTime keptAt)
    {
        MapAssetID = mapAssetID;
        MapVersionID = mapVersionID;
        Content = content;
        KeptAt = keptAt;
    }

    public Guid MapAssetID { get; private set; }
    public Guid MapVersionID { get; private set; }
    public byte[] Content { get; private set; } = [];
    /// <summary>When it was fetched and kept (UTC).</summary>
    public DateTime KeptAt { get; private set; }

    /// <summary>A map version's file as Halo gave it. An empty file is no map.</summary>
    public static MapFile Keep(Guid mapAssetID, Guid mapVersionID, byte[] content, DateTime keptAt)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Length == 0)
            throw new ArgumentException("A map file has bytes", nameof(content));
        return new MapFile(mapAssetID, mapVersionID, content, keptAt);
    }
}
