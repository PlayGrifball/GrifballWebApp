using GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Domain.Halo;

/// <summary>
/// What Halo's map service (its UGC discovery) says of a map's version a replay was played on (<see cref="UgcInfo"/>):
/// its name, description, author and the map's latest version, its Waypoint page and the version's thumbnail.
/// </summary>
[AggregateRoot]
public class MapInfo : UgcInfo
{
    /// <summary>Waypoint's page of a map, where players bookmark it to play it in the game.</summary>
    public const string WaypointPage = WaypointRoot + "maps/";
    /// <summary>Where Halo keeps a map version's pictures: <c>{asset}/{version}/images/thumbnail.jpg</c> (and hero, screenshot1...).</summary>
    public const string PicturesRoot = "https://blobs-infiniteugc.svc.halowaypoint.com/ugcstorage/map/";

    /// <summary>For EF. A map's info begins through <see cref="Read"/> or <see cref="Unread"/>.</summary>
    private MapInfo() { }

    protected override string WaypointKind => "maps";

    /// <summary>What the map service said of the version, and which version is the map's latest.</summary>
    public static MapInfo Read(Guid mapAssetID, Guid mapVersionID, DateTime now, string name, string? description, string? author, Guid? latestVersionID)
    {
        var info = new MapInfo { AssetID = mapAssetID, VersionID = mapVersionID };
        info.Refresh(now, name, description, author, latestVersionID);
        return info;
    }

    /// <summary>The map service could not say what the version is (gone, or not answering): asked again after <paramref name="retryAfter"/>.</summary>
    public static MapInfo Unread(Guid mapAssetID, Guid mapVersionID, DateTime now, string error, DateTime retryAfter)
    {
        var info = new MapInfo { AssetID = mapAssetID, VersionID = mapVersionID };
        info.Fail(now, error, retryAfter);
        return info;
    }

    /// <summary>The version's thumbnail picture.</summary>
    public string ThumbnailUrl => $"{PicturesRoot}{AssetID:D}/{VersionID:D}/images/thumbnail.jpg";
}
