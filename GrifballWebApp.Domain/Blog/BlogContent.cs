using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace GrifballWebApp.Domain.Blog;

/// <summary>
/// A post's rich text, as the editor (TipTap) writes it: a JSON document of paragraphs and images, a paragraph of text and
/// line breaks, text marked bold, italic, a link, a size or a font. Never HTML: the pages draw it element by element, and
/// <see cref="Clean"/> keeps only what is listed here.
/// </summary>
public static partial class BlogContent
{
    /// <summary>The longest a document can be, in characters.</summary>
    public const int MaxLength = 200_000;
    /// <summary>The longest a link's address or an image's description can be.</summary>
    public const int MaxAttributeLength = 2000;
    /// <summary>Where an uploaded image is read from: the only images a document may show.</summary>
    public const string ImagePath = "/api/blog/images/";

    /// <summary>The text sizes a writer can pick (the editor's list, richTextOptions.ts).</summary>
    public static readonly IReadOnlyList<string> FontSizes = ["0.8rem", "1.25rem", "1.5rem", "2rem", "3rem"];

    /// <summary>The fonts a writer can pick (the editor's list, richTextOptions.ts).</summary>
    public static readonly IReadOnlyList<string> FontFamilies =
    [
        "Rajdhani, sans-serif",
        "'Share Tech Mono', monospace",
        "Arial, Helvetica, sans-serif",
        "Georgia, serif",
        "'Times New Roman', Times, serif",
        "'Courier New', Courier, monospace",
    ];

    [GeneratedRegex("^" + ImagePath + "[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$", RegexOptions.None, 1000)]
    private static partial Regex ImageSource();

    /// <summary>
    /// The document with only what a post may hold: an attribute or mark value not listed is dropped. Refuses
    /// (<see cref="BlogRuleException"/>) what isn't a document, one with no text or image, a node of another kind, an image
    /// from elsewhere, and one longer than <see cref="MaxLength"/>.
    /// </summary>
    public static string Clean(string? content)
    {
        if (string.IsNullOrWhiteSpace(content))
            throw Empty();
        if (content.Length > MaxLength)
            throw TooLong();

        JsonDocument parsed;
        try
        {
            parsed = JsonDocument.Parse(content);
        }
        catch (JsonException)
        {
            throw Invalid();
        }

        using (parsed)
        {
            try
            {
                return Cleaned(parsed.RootElement);
            }
            // Half a character (an unpaired surrogate escape) parses, and throws only when read
            catch (InvalidOperationException)
            {
                throw Invalid();
            }
        }
    }

    private static string Cleaned(JsonElement root)
    {
        if (TypeOf(root) != "doc")
            throw Invalid();
        var blocks = new JsonArray();
        var shows = false;
        foreach (var block in ChildrenOf(root))
        {
            switch (TypeOf(block))
            {
                case "paragraph":
                    var inlines = Inlines(block, ref shows);
                    var paragraph = new JsonObject { ["type"] = "paragraph" };
                    if (inlines.Count > 0)
                        paragraph["content"] = inlines;
                    blocks.Add((JsonNode)paragraph);
                    break;
                case "image":
                    blocks.Add((JsonNode)Image(block));
                    shows = true;
                    break;
                default:
                    throw Invalid();
            }
        }

        if (!shows)
            throw Empty();
        var cleaned = new JsonObject { ["type"] = "doc", ["content"] = blocks }.ToJsonString();
        // Escaping can make it longer than what came in
        return cleaned.Length > MaxLength ? throw TooLong() : cleaned;
    }

    /// <summary>The document's text on one line, cut to <paramref name="length"/>: a list's preview and a page's description.</summary>
    public static string Excerpt(string content, int length = 200)
    {
        using var parsed = JsonDocument.Parse(content);
        var text = new StringBuilder();
        foreach (var block in ChildrenOf(parsed.RootElement))
        {
            foreach (var inline in ChildrenOf(block))
                text.Append(TypeOf(inline) == "text" ? String(inline, "text") : " ");
            text.Append(' ');
            if (text.Length > length * 4)
                break;
        }

        var line = string.Join(' ', text.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (line.Length <= length)
            return line;
        // Never half of a surrogate pair (an emoji)
        var cut = char.IsHighSurrogate(line[length - 1]) ? length - 1 : length;
        return line[..cut].TrimEnd() + "…";
    }

    private static JsonArray Inlines(JsonElement paragraph, ref bool shows)
    {
        var inlines = new JsonArray();
        foreach (var inline in ChildrenOf(paragraph))
        {
            switch (TypeOf(inline))
            {
                case "hardBreak":
                    inlines.Add((JsonNode)new JsonObject { ["type"] = "hardBreak" });
                    break;
                case "text":
                    var text = String(inline, "text");
                    if (string.IsNullOrEmpty(text))
                        throw Invalid();
                    shows |= !string.IsNullOrWhiteSpace(text);
                    var node = new JsonObject { ["type"] = "text", ["text"] = text };
                    var marks = Marks(inline);
                    if (marks.Count > 0)
                        node["marks"] = marks;
                    inlines.Add((JsonNode)node);
                    break;
                default:
                    throw Invalid();
            }
        }

        return inlines;
    }

    private static JsonArray Marks(JsonElement text)
    {
        var marks = new JsonArray();
        if (!text.TryGetProperty("marks", out var listed))
            return marks;
        if (listed.ValueKind != JsonValueKind.Array)
            throw Invalid();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var mark in listed.EnumerateArray())
        {
            var type = TypeOf(mark);
            var cleaned = type switch
            {
                "bold" or "italic" => new JsonObject { ["type"] = type },
                "link" => Link(mark),
                "textStyle" => TextStyle(mark),
                _ => throw Invalid(),
            };
            if (cleaned is not null && seen.Add(type))
                marks.Add((JsonNode)cleaned);
        }

        return marks;
    }

    /// <summary>A link to a web page or one of this site's; any other address (javascript:, data:) leaves plain text.</summary>
    private static JsonObject? Link(JsonElement mark)
    {
        var href = Attribute(mark, "href")?.Trim();
        return href is not null && IsLinkable(href)
            ? new JsonObject { ["type"] = "link", ["attrs"] = new JsonObject { ["href"] = href } }
            : null;
    }

    /// <summary>An absolute http or https address, or a path on this site (not "//host", which leaves it).</summary>
    public static bool IsLinkable(string href)
    {
        if (href.Length > MaxAttributeLength || href.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c == '\\'))
            return false;
        if (href.StartsWith('/'))
            return !href.StartsWith("//", StringComparison.Ordinal);
        return Uri.TryCreate(href, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }

    private static JsonObject? TextStyle(JsonElement mark)
    {
        var attrs = new JsonObject();
        if (Attribute(mark, "fontSize") is { } size && FontSizes.Contains(size))
            attrs["fontSize"] = size;
        if (Attribute(mark, "fontFamily") is { } asked && FontFamilies.FirstOrDefault(f => Unquoted(f) == Unquoted(asked)) is { } family)
            attrs["fontFamily"] = family;
        return attrs.Count == 0 ? null : new JsonObject { ["type"] = "textStyle", ["attrs"] = attrs };
    }

    /// <summary>A font list without its quotes: text copied within the editor comes back quoted as the browser writes it.</summary>
    private static string Unquoted(string family) => family.Replace("'", string.Empty).Replace("\"", string.Empty);

    private static JsonObject Image(JsonElement image)
    {
        var source = Attribute(image, "src");
        if (source is null || !ImageSource().IsMatch(source))
            throw new BlogRuleException("An image has to be uploaded: one from another site can't be used.");
        var alt = Attribute(image, "alt")?.Trim() ?? string.Empty;
        if (alt.Length > MaxAttributeLength)
            throw new BlogRuleException(string.Create(CultureInfo.InvariantCulture, $"An image's description is {MaxAttributeLength} characters at most."));
        return new JsonObject { ["type"] = "image", ["attrs"] = new JsonObject { ["src"] = source, ["alt"] = alt } };
    }

    private static string? TypeOf(JsonElement node) => String(node, "type") ?? throw Invalid();

    private static string? String(JsonElement node, string name)
        => node.ValueKind == JsonValueKind.Object && node.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string? Attribute(JsonElement node, string name)
        => node.TryGetProperty("attrs", out var attrs) ? String(attrs, name) : null;

    private static JsonElement[] ChildrenOf(JsonElement node)
    {
        if (!node.TryGetProperty("content", out var content))
            return [];
        return content.ValueKind == JsonValueKind.Array ? [.. content.EnumerateArray()] : throw Invalid();
    }

    private static BlogRuleException Empty() => new("A post needs some text or an image.");
    private static BlogRuleException Invalid() => new("The post's content couldn't be read.");
    private static BlogRuleException TooLong() => new("The post is too long.");
}
