using GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Domain.Halo;

/// <summary>
/// The game's own Spartan clips for a weapon class (<see cref="WeaponClasses"/>): a GLB of animations alone, the same for
/// every Spartan, made by the render service for the replay's theater view and kept here (<see cref="SpartanClipsFile"/>),
/// so that the site serves it when the render service is down or building.
/// <list type="bullet">
/// <item>waiting: asked for, but the render service has none to give yet (<see cref="NotReady"/>, it builds them on
/// demand) or refused (<see cref="Fail"/>), asked again once <see cref="RetryAfter"/> has passed;</item>
/// <item>done with its file (<see cref="Finish"/>), checked again from time to time (<see cref="Confirm"/>, or
/// <see cref="Finish"/> with a newer file) and fetched again when the app's <see cref="Version"/> of fetching it
/// is raised: the file it has is kept, and served, until the new one is done.</item>
/// </list>
/// Bookkeeping of the clips job with a whole file, so no history is kept.
/// </summary>
[AggregateRoot]
public class SpartanClips
{
    public const int MaxWeaponClassLength = 20;
    public const int MaxHashLength = 64;
    public const int MaxETagLength = 200;
    public const int MaxErrorLength = 500;

    /// <summary>The weapon classes the render service has clips for.</summary>
    public static readonly IReadOnlyList<string> WeaponClasses = ["hammer", "sword", "ball"];

    /// <summary>The key of the clips every Spartan shares whatever they hold (their recorded deaths, their lean, and what
    /// their ragdoll is made of), kept and served as a weapon class's are (the render service's <c>GET /spartan-animations/shared</c>).
    /// An older render service has none: the theater then lets the dead fall its own way.</summary>
    public const string Shared = "shared";

    /// <summary>The key of the game's ball model (a GLB, the render service's <c>GET /objects/ball</c>), kept in the same
    /// rows as the clips: a file the render service makes for the theater view, kept so the site serves it when the render
    /// service is down. It is no weapon class, and a class's clips are not it.</summary>
    public const string BallModel = "ball-model";

    /// <summary>The key of the game's Thruster (a GLB, the render service's <c>GET /objects/thruster</c>), the armor ability on a
    /// Spartan's lower back, kept as the ball model is. An older render service has none: the theater then shows none.</summary>
    public const string ThrusterModel = "thruster-model";

    /// <summary>The key of the weapons' own sounds (a GLB with no scene, the render service's <c>GET /objects/sounds</c>: one recording
    /// of them all, and where each is in it), kept as the ball model is. A render service without them has none: the theater is then silent.</summary>
    public const string Sounds = "sounds";

    /// <summary>The key of the game's own pictures of its medals (a GLB with no scene, the render service's <c>GET /objects/medals</c>), kept
    /// as the ball model is. A render service without them has none: a replay then shows none.</summary>
    public const string Medals = "medals";

    /// <summary>The key a weapon class's first-person clips are kept under (the render service's
    /// <c>GET /first-person-animations/{weaponClass}</c>): the class with <c>fp-</c> before it, <c>fp-hammer</c>, <c>fp-sword</c>
    /// and <c>fp-ball</c>. The game's first-person clips play on a player's first-person arms, not on their whole Spartan,
    /// so a class's two files are kept apart.</summary>
    public static string FirstPersonKey(string weaponClass) => $"fp-{weaponClass}";

    /// <summary>Every file kept here: the weapon classes' clips, their first-person clips, the ball and Thruster models, the sounds, the medals' pictures and the clips they share.</summary>
    public static readonly IReadOnlyList<string> Keys = [.. WeaponClasses, .. WeaponClasses.Select(FirstPersonKey), BallModel, ThrusterModel, Sounds, Medals, Shared];

    /// <summary>For EF. Clips begin through <see cref="Ask"/>.</summary>
    private SpartanClips() { }

    /// <summary>The clips of <paramref name="weaponClass"/>, due to be asked of the render service.</summary>
    public static SpartanClips Ask(string weaponClass)
    {
        if (!Keys.Contains(weaponClass))
            throw new ArgumentException($"There is no file kept under '{weaponClass}'", nameof(weaponClass));
        return new SpartanClips { WeaponClass = weaponClass, State = SpartanClipsState.Waiting };
    }

    public string WeaponClass { get; private set; } = "";
    public SpartanClipsState State { get; private set; }
    /// <summary>The app's version of fetching clips that the kept file was fetched by: a file fetched by an older one is
    /// fetched again.</summary>
    public int Version { get; private set; }
    /// <summary>A name for the kept file's contents (a hash), which changes when they do: the file's ETag for visitors.</summary>
    public string ContentHash { get; private set; } = "";
    /// <summary>The render service's own ETag for the kept file, to ask it "has it changed?"; null when it sent none.</summary>
    public string? RendererETag { get; private set; }
    /// <summary>When the kept file was fetched; null until it is.</summary>
    public DateTime? FetchedAt { get; private set; }
    /// <summary>When the kept file was last found to be the render service's current one.</summary>
    public DateTime? CheckedAt { get; private set; }
    /// <summary>The render service is not asked again before this (it is still building, refused, or did not give a newer
    /// file); null when it may be asked.</summary>
    public DateTime? RetryAfter { get; private set; }
    /// <summary>Why the render service gave none (State Failed).</summary>
    public string? Error { get; private set; }

    public SpartanClipsFile? File { get; private set; }

    /// <summary>The file the render service gave (<paramref name="content"/>: a GLB), by <paramref name="version"/> of the
    /// app's way of fetching it.</summary>
    public void Finish(DateTime now, int version, byte[] content, string contentHash, string? rendererETag)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Length == 0)
            throw new ArgumentException("Clips have content", nameof(content));
        ArgumentException.ThrowIfNullOrWhiteSpace(contentHash);
        if (contentHash.Length > MaxHashLength)
            throw new ArgumentException($"A content hash is at most {MaxHashLength} characters", nameof(contentHash));
        if (rendererETag is { Length: > MaxETagLength })
            throw new ArgumentException($"An ETag is at most {MaxETagLength} characters", nameof(rendererETag));
        // Clips fetched again keep their file's row: only what is in it changes
        if (File is null)
            File = new SpartanClipsFile(this, content);
        else
            File.Replace(content);
        State = SpartanClipsState.Done;
        Version = version;
        ContentHash = contentHash;
        RendererETag = rendererETag;
        FetchedAt = now;
        CheckedAt = now;
        RetryAfter = null;
        Error = null;
    }

    /// <summary>The render service says the kept file is still its current one.</summary>
    public void Confirm(DateTime now)
    {
        if (State != SpartanClipsState.Done)
            throw new InvalidOperationException($"The {WeaponClass} clips are {State}: only a kept file is confirmed");
        CheckedAt = now;
        RetryAfter = null;
    }

    /// <summary>The render service is still making the clips: asked again once <paramref name="retryAfter"/> has passed.
    /// A kept file stays as it is.</summary>
    public void NotReady(DateTime retryAfter)
    {
        RetryAfter = retryAfter;
        if (State == SpartanClipsState.Done)
            return;
        State = SpartanClipsState.Waiting;
        Error = null;
    }

    /// <summary>The render service refused (<paramref name="error"/>): asked again once <paramref name="retryAfter"/> has
    /// passed. A kept file stays, and is served, as it is.</summary>
    public void Fail(string error, DateTime retryAfter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        RetryAfter = retryAfter;
        if (State == SpartanClipsState.Done)
            return;
        State = SpartanClipsState.Failed;
        Error = error.Length <= MaxErrorLength ? error : error[..MaxErrorLength];
    }

    /// <summary>Whether the render service is to be asked: nothing is kept (or it was fetched by an older
    /// <paramref name="version"/>, or last checked <paramref name="refreshEvery"/> ago), and it was not put off.</summary>
    public bool IsDue(DateTime now, int version, TimeSpan refreshEvery)
    {
        if (RetryAfter > now)
            return false;
        return State != SpartanClipsState.Done || Version != version || CheckedAt + refreshEvery <= now;
    }

    /// <summary>Whether the file is to be fetched whole, not asked about with its ETag: none is kept, or it was fetched by
    /// an older <paramref name="version"/>.</summary>
    public bool NeedsWholeFile(int version) => State != SpartanClipsState.Done || Version != version;
}

public enum SpartanClipsState
{
    /// <summary>No file is kept: the render service is making it, or has not been asked.</summary>
    Waiting = 1,
    /// <summary>The file is kept.</summary>
    Done = 2,
    /// <summary>The render service refused; <see cref="SpartanClips.Error"/> says why.</summary>
    Failed = 3,
}

/// <summary>A weapon class's file of clips (a GLB), kept apart so that reading where the clips stand does not read
/// megabytes. Made only by its clips.</summary>
[AggregatePart(typeof(SpartanClips))]
public class SpartanClipsFile
{
    public const string ContentType = "model/gltf-binary";

    /// <summary>For EF.</summary>
    private SpartanClipsFile() { }

    internal SpartanClipsFile(SpartanClips clips, byte[] content)
    {
        Clips = clips;
        WeaponClass = clips.WeaponClass;
        Content = content;
    }

    public string WeaponClass { get; private set; } = "";
    public byte[] Content { get; private set; } = [];

    public SpartanClips Clips { get; private set; } = null!;

    /// <summary>The clips fetched again: the new file in place of the old.</summary>
    internal void Replace(byte[] content) => Content = content;
}
