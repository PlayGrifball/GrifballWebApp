using GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Domain.Halo;

/// <summary>
/// What Halo's UGC discovery says of a game mode's version (a UGC game variant) a match was played in
/// (<see cref="UgcInfo"/>): its name, description, author and the mode's latest version, and its Waypoint page. A mode
/// its author took down (the service answers 404, Waypoint has no page) stays unread, so the site says it is no longer
/// published instead of linking to nothing.
/// </summary>
[AggregateRoot]
public class ModeInfo : UgcInfo
{
    /// <summary>Waypoint's page of a game mode (checked against Waypoint's own pages, 2026-12-23).</summary>
    public const string WaypointPage = WaypointRoot + "modes/";

    /// <summary>For EF. A mode's info begins through <see cref="Read"/> or <see cref="Unread"/>.</summary>
    private ModeInfo() { }

    protected override string WaypointKind => "modes";

    /// <summary>What the service said of the mode's version, and which version is the mode's latest.</summary>
    public static ModeInfo Read(Guid assetID, Guid versionID, DateTime now, string name, string? description, string? author, Guid? latestVersionID)
    {
        var info = new ModeInfo { AssetID = assetID, VersionID = versionID };
        info.Refresh(now, name, description, author, latestVersionID);
        return info;
    }

    /// <summary>The service could not say what the version is (taken down, or not answering): asked again after <paramref name="retryAfter"/>.</summary>
    public static ModeInfo Unread(Guid assetID, Guid versionID, DateTime now, string error, DateTime retryAfter)
    {
        var info = new ModeInfo { AssetID = assetID, VersionID = versionID };
        info.Fail(now, error, retryAfter);
        return info;
    }
}
