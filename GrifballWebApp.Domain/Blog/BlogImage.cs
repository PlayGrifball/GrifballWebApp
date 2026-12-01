using GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Domain.Blog;

/// <summary>An image uploaded for the blog, kept as its bytes. Never changed: posts show it by its ID.</summary>
[AggregateRoot]
public class BlogImage
{
    /// <summary>The largest image taken.</summary>
    public const int MaxBytes = 5 * 1024 * 1024;

    /// <summary>For EF. An image begins through <see cref="Upload"/>.</summary>
    private BlogImage() { }

    /// <summary>
    /// An image uploaded at <paramref name="at"/> (UTC). Its type is read from its bytes, whatever the upload called it.
    /// Refuses (<see cref="BlogRuleException"/>) an empty or too large file, and one that isn't a PNG, JPEG, GIF or WebP.
    /// </summary>
    public static BlogImage Upload(byte[] content, DateTime at)
    {
        if (content.Length == 0)
            throw new BlogRuleException("The image is empty.");
        if (content.Length > MaxBytes)
            throw new BlogRuleException($"An image is {MaxBytes / (1024 * 1024)} MB at most.");
        var type = TypeOf(content) ?? throw new BlogRuleException("Only PNG, JPEG, GIF and WebP images can be used.");
        // Random, not counted: a draft's images are read by whoever has their address, so it can't be guessed
        return new() { BlogImageID = Guid.NewGuid(), Content = content, ContentType = type, UploadedAt = at };
    }

    public Guid BlogImageID { get; private set; }
    public string ContentType { get; private set; } = null!;
    public byte[] Content { get; private set; } = null!;
    public DateTime UploadedAt { get; private set; }

    private static string? TypeOf(ReadOnlySpan<byte> content) => content switch
    {
        [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, ..] => "image/png",
        [0xFF, 0xD8, 0xFF, ..] => "image/jpeg",
        [0x47, 0x49, 0x46, 0x38, 0x37 or 0x39, 0x61, ..] => "image/gif",
        [0x52, 0x49, 0x46, 0x46, _, _, _, _, 0x57, 0x45, 0x42, 0x50, ..] => "image/webp",
        _ => null,
    };
}
