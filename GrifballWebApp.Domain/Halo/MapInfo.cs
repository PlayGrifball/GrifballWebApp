using GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Domain.Halo;

/// <summary>
/// What Halo's map service (its UGC discovery) says of a map's version a replay was played on: its name, description and
/// author, and the map's latest version, so the site can name the map and link to it on Waypoint.
/// <list type="bullet">
/// <item>read once (<see cref="Read"/>), and read again (<see cref="Refresh"/>) when <see cref="CheckedAt"/> is old
/// enough that the map may have a newer version;</item>
/// <item>or not found (<see cref="Fail"/>), to be asked again once <see cref="RetryAfter"/> has passed.</item>
/// </list>
/// </summary>
[AggregateRoot]
public class MapInfo
{
    public const int MaxNameLength = 200;
    public const int MaxDescriptionLength = 1000;
    public const int MaxAuthorLength = 100;
    public const int MaxErrorLength = 500;

    /// <summary>Waypoint's page of a map, where players bookmark it to play it in the game.</summary>
    public const string WaypointPage = "https://www.halowaypoint.com/halo-infinite/ugc/browse/maps/";
    /// <summary>Where Halo keeps a map version's pictures: <c>{asset}/{version}/images/thumbnail.jpg</c> (and hero, screenshot1...).</summary>
    public const string PicturesRoot = "https://blobs-infiniteugc.svc.halowaypoint.com/ugcstorage/map/";

    /// <summary>For EF. A map's info begins through <see cref="Read"/> or <see cref="Unread"/>.</summary>
    private MapInfo() { }

    /// <summary>What the map service said of the version, and which version is the map's latest.</summary>
    public static MapInfo Read(Guid mapAssetID, Guid mapVersionID, DateTime now, string name, string? description, string? author, Guid? latestVersionID)
    {
        var info = new MapInfo { MapAssetID = mapAssetID, MapVersionID = mapVersionID };
        info.Refresh(now, name, description, author, latestVersionID);
        return info;
    }

    /// <summary>The map service could not say what the version is (gone, or not answering): asked again after <paramref name="retryAfter"/>.</summary>
    public static MapInfo Unread(Guid mapAssetID, Guid mapVersionID, DateTime now, string error, DateTime retryAfter)
    {
        var info = new MapInfo { MapAssetID = mapAssetID, MapVersionID = mapVersionID };
        info.Fail(now, error, retryAfter);
        return info;
    }

    public Guid MapAssetID { get; private set; }
    public Guid MapVersionID { get; private set; }
    /// <summary>The map's public name; null until it was read.</summary>
    public string? Name { get; private set; }
    public string? Description { get; private set; }
    /// <summary>Its author as the map service names them (its first contributor: <c>xuid(…)</c> for a player).</summary>
    public string? Author { get; private set; }
    /// <summary>The map's latest version when it was last checked; null when the service did not say.</summary>
    public Guid? LatestVersionID { get; private set; }
    /// <summary>When the map service was last asked.</summary>
    public DateTime CheckedAt { get; private set; }
    /// <summary>When an unread one is asked again; null once read.</summary>
    public DateTime? RetryAfter { get; private set; }
    public string? Error { get; private set; }

    /// <summary>The author's Xbox user ID, when the map service names a player (<c>xuid(…)</c>).</summary>
    public long? AuthorXuid => Author is { } author && author.StartsWith("xuid(", StringComparison.Ordinal) && author.EndsWith(')')
        && long.TryParse(author.AsSpan(5, author.Length - 6), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var xuid) ? xuid : null;

    /// <summary>Whether the version is the map's latest (unknown until the latest was read).</summary>
    public bool? IsLatest => LatestVersionID is { } latest ? latest == MapVersionID : null;

    /// <summary>What the map service says now.</summary>
    public void Refresh(DateTime now, string name, string? description, string? author, Guid? latestVersionID)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = Cut(name.Trim(), MaxNameLength);
        Description = string.IsNullOrWhiteSpace(description) ? null : Cut(description.Trim(), MaxDescriptionLength);
        Author = string.IsNullOrWhiteSpace(author) ? null : Cut(author.Trim(), MaxAuthorLength);
        LatestVersionID = latestVersionID;
        CheckedAt = now;
        RetryAfter = null;
        Error = null;
    }

    /// <summary>The map service could not say: what was read before is kept, and it is asked again after <paramref name="retryAfter"/>.</summary>
    public void Fail(DateTime now, string error, DateTime retryAfter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        if (retryAfter <= now)
            throw new ArgumentException("A retry is after now", nameof(retryAfter));
        CheckedAt = now;
        RetryAfter = retryAfter;
        Error = Cut(error, MaxErrorLength);
    }

    /// <summary>Whether the map service is to be asked again at <paramref name="now"/>: an unread one once its retry is
    /// due, a read one once it was checked longer than <paramref name="staleAfter"/> ago.</summary>
    public bool IsDue(DateTime now, TimeSpan staleAfter) => RetryAfter is { } retry ? retry <= now : now - CheckedAt >= staleAfter;

    /// <summary>The map's Waypoint page.</summary>
    public string WaypointUrl => WaypointPage + MapAssetID.ToString("D");
    /// <summary>The version's thumbnail picture.</summary>
    public string ThumbnailUrl => $"{PicturesRoot}{MapAssetID:D}/{MapVersionID:D}/images/thumbnail.jpg";

    private static string Cut(string value, int max) => value.Length <= max ? value : value[..max];
}
