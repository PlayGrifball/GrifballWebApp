namespace GrifballWebApp.Domain.Halo;

/// <summary>
/// What Halo's UGC discovery service says of a version of a player-made asset a match was played with (a map, a game
/// mode): its name, description and author, and the asset's latest version, so the site can name it and link to it on
/// Waypoint.
/// <list type="bullet">
/// <item>read once (<see cref="Refresh"/>), and read again when <see cref="CheckedAt"/> is old enough that the asset may
/// have a newer version;</item>
/// <item>or not found (<see cref="Fail"/>), to be asked again once <see cref="RetryAfter"/> has passed: an asset its
/// author took down, which Waypoint has no page for either.</item>
/// </list>
/// </summary>
public abstract class UgcInfo
{
    public const int MaxNameLength = 200;
    public const int MaxDescriptionLength = 1000;
    public const int MaxAuthorLength = 100;
    public const int MaxErrorLength = 500;

    /// <summary>Waypoint's UGC pages: <c>{kind}/{asset}</c>, where players bookmark an asset to play it in the game.</summary>
    public const string WaypointRoot = "https://www.halowaypoint.com/halo-infinite/ugc/";

    /// <summary>For EF and the kinds' factories.</summary>
    protected UgcInfo() { }

    public Guid AssetID { get; protected set; }
    public Guid VersionID { get; protected set; }
    /// <summary>The asset's public name; null until it was read.</summary>
    public string? Name { get; private set; }
    public string? Description { get; private set; }
    /// <summary>Its author as the service names them (its first contributor: <c>xuid(…)</c> for a player).</summary>
    public string? Author { get; private set; }
    /// <summary>The asset's latest version when it was last checked; null when the service did not say.</summary>
    public Guid? LatestVersionID { get; private set; }
    /// <summary>When the service was last asked.</summary>
    public DateTime CheckedAt { get; private set; }
    /// <summary>When an unread one is asked again; null once read.</summary>
    public DateTime? RetryAfter { get; private set; }
    public string? Error { get; private set; }

    /// <summary>Waypoint's path for this kind of asset (<c>maps</c>, <c>modes</c>).</summary>
    protected abstract string WaypointKind { get; }

    /// <summary>The author's Xbox user ID, when the service names a player (<c>xuid(…)</c>).</summary>
    public long? AuthorXuid => Author is { } author && author.StartsWith("xuid(", StringComparison.Ordinal) && author.EndsWith(')')
        && long.TryParse(author.AsSpan(5, author.Length - 6), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var xuid) ? xuid : null;

    /// <summary>Whether the version is the asset's latest (unknown until the latest was read).</summary>
    public bool? IsLatest => LatestVersionID is { } latest ? latest == VersionID : null;

    /// <summary>The asset's Waypoint page (only one that was read has one: Waypoint shows what the service shows).</summary>
    public string WaypointUrl => $"{WaypointRoot}{WaypointKind}/{AssetID:D}";

    /// <summary>What the service says now.</summary>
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

    /// <summary>The service could not say: what was read before is kept, and it is asked again after <paramref name="retryAfter"/>.</summary>
    public void Fail(DateTime now, string error, DateTime retryAfter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        if (retryAfter <= now)
            throw new ArgumentException("A retry is after now", nameof(retryAfter));
        CheckedAt = now;
        RetryAfter = retryAfter;
        Error = Cut(error, MaxErrorLength);
    }

    /// <summary>Whether the service is to be asked again at <paramref name="now"/>: an unread one once its retry is
    /// due, a read one once it was checked longer than <paramref name="staleAfter"/> ago.</summary>
    public bool IsDue(DateTime now, TimeSpan staleAfter) => RetryAfter is { } retry ? retry <= now : now - CheckedAt >= staleAfter;

    private static string Cut(string value, int max) => value.Length <= max ? value : value[..max];
}
