using System.Security.Cryptography;
using GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Domain.Players;

/// <summary>
/// A picture of an armor's coating (a wear pattern, a part's masks) that the rendered models of many Spartans show, kept once: the
/// models name it (<see cref="UserSpartanFile.Pictures"/>) instead of each holding its own copy. Known by its content, so
/// one address is only ever one picture.
/// </summary>
[AggregateRoot]
public class SpartanPicture
{
    /// <summary>The first 16 bytes of the content's SHA-256, in hexadecimal.</summary>
    public const int IdLength = 32;
    public const int MaxContentTypeLength = 100;

    /// <summary>
    /// A picture no file names any more stays this long after a file last did: a page opened before still asks for it, and
    /// the next render of the same armor finds it.
    /// </summary>
    public static readonly TimeSpan KeptUnused = TimeSpan.FromDays(30);

    private SpartanPicture()
    {
    }

    public string Id { get; private set; } = "";
    public string ContentType { get; private set; } = "";
    public byte[] Content { get; private set; } = [];
    /// <summary>When a file that names it was last kept.</summary>
    public DateTime NamedAt { get; private set; }

    public static string IdOf(ReadOnlySpan<byte> content) => Convert.ToHexStringLower(SHA256.HashData(content).AsSpan(0, IdLength / 2));

    /// <summary>Whether <paramref name="id"/> is written as a picture's is.</summary>
    public static bool IsId(string? id) => id is { Length: IdLength } && id.All(char.IsAsciiHexDigitLower);

    public static SpartanPicture Of(byte[] content, string contentType, DateTime now)
    {
        if (content.Length == 0)
            throw new ArgumentException("A picture has content", nameof(content));
        if (string.IsNullOrWhiteSpace(contentType) || contentType.Length > MaxContentTypeLength)
            throw new ArgumentException("A picture has a content type of a bounded length", nameof(contentType));
        return new SpartanPicture { Id = IdOf(content), ContentType = contentType, Content = content, NamedAt = now };
    }
}

/// <summary>That a user's rendered file shows a <see cref="SpartanPicture"/>, by its id: what keeps the picture.</summary>
public class UserSpartanFilePicture
{
    public int UserId { get; set; }
    public string Name { get; set; } = "";
    public string PictureId { get; set; } = "";
}
