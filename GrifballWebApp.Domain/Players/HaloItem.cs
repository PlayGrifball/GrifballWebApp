using GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Domain.Players;

/// <summary>
/// A customization item of Halo Infinite (a core, a helmet, a coating, ...) as a profile's Spartan editor shows it: its name, its
/// coating id when it is a coating, and its small picture. The item job lists Halo's items and reads each one; Halo's data
/// only, rewritten when read again.
/// </summary>
[AggregateRoot]
public class HaloItem
{
    public const int MaxPathLength = 300;
    public const int MaxTypeLength = 60;
    public const int MaxNameLength = 200;
    public const int MaxContentTypeLength = 100;
    public const int MaxImageBytes = 512 * 1024;

    /// <summary>The item types the editor offers.</summary>
    public static readonly IReadOnlyList<string> Types =
    [
        "ArmorCoating", "WeaponCoating", "ArmorCore", "ArmorHelmet", "ArmorVisor", "ArmorGlove", "ArmorKneePad", "ArmorLeftShoulderPad",
        "ArmorRightShoulderPad", "ArmorChestAttachment", "ArmorWristAttachment", "ArmorHipAttachment", "ArmorHelmetAttachment",
    ];

    private HaloItem()
    {
    }

    public int Id { get; private set; }
    /// <summary>Halo's path of the item's definition.</summary>
    public string Path { get; private set; } = "";
    public string Type { get; private set; } = "";
    /// <summary>The item's title; null until it is read (or when Halo gives it none).</summary>
    public string? Name { get; private set; }
    /// <summary>A coating's style id, which is what the render service calls it.</summary>
    public int? StyleId { get; private set; }
    public byte[]? Image { get; private set; }
    public string? ImageContentType { get; private set; }
    /// <summary>When Halo last answered for it, or a read last failed; null while it waits for its first read.</summary>
    public DateTime? CheckedAt { get; private set; }
    /// <summary>The last read failed: it is read again later.</summary>
    public bool Failed { get; private set; }

    public static HaloItem Listed(string path, string type)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > MaxPathLength)
            throw new ArgumentException("A Halo item has a path of a bounded length", nameof(path));
        if (!Types.Contains(type, StringComparer.Ordinal))
            throw new ArgumentException($"The editor offers no items of type {type}", nameof(type));
        return new HaloItem { Path = path, Type = type };
    }

    /// <summary>What Halo says the item is. A picture that is missing or too large is left out.</summary>
    public void Read(string? name, int? styleId, byte[]? image, string? contentType, DateTime now)
    {
        var title = name?.Trim();
        Name = string.IsNullOrEmpty(title) ? null : title.Length > MaxNameLength ? title[..MaxNameLength] : title;
        StyleId = styleId;
        var fits = image is { Length: > 0 and <= MaxImageBytes } && contentType is not null;
        Image = fits ? image : null;
        ImageContentType = fits ? contentType : null;
        CheckedAt = now;
        Failed = false;
    }

    public void ReadFailed(DateTime now)
    {
        CheckedAt = now;
        Failed = true;
    }
}
