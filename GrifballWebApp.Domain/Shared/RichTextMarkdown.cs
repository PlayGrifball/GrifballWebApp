using System.Text;
using System.Text.Json;

namespace GrifballWebApp.Domain.Shared;

/// <summary>
/// A rich text document (<see cref="RichTextContent"/>) as Markdown, for where there is no page to draw it: a Discord message,
/// an agent's tool. Headings, lists, bold, italic and links stay; sizes and fonts go; an image, a video or a card of the site's
/// pages is a line saying so. Reads a document <see cref="RichTextContent.Clean"/> kept, and returns nothing it didn't hold.
/// </summary>
public static class RichTextMarkdown
{
    /// <summary>
    /// The document as Markdown, a blank line between blocks. A path on this site (a link, a card) is made an address with
    /// <paramref name="siteUrl"/> (no trailing slash) when one is given, so it works outside the site.
    /// </summary>
    public static string From(string content, string? siteUrl = null)
    {
        using var parsed = JsonDocument.Parse(content);
        var blocks = new List<string>();
        foreach (var block in Children(parsed.RootElement))
        {
            if (Block(block, siteUrl) is { Length: > 0 } text)
                blocks.Add(text);
        }
        return string.Join("\n\n", blocks);
    }

    private static string Block(JsonElement block, string? siteUrl)
    {
        switch (Type(block))
        {
            case "heading":
                var level = block.TryGetProperty("attrs", out var attrs) && attrs.TryGetProperty("level", out var asked) && asked.ValueKind == JsonValueKind.Number && asked.TryGetInt32(out var number)
                    ? Math.Clamp(number, 1, RichTextContent.MaxHeadingLevel)
                    : 1;
                // The text of the heading alone: bold marks add nothing to a heading
                return new string('#', level) + " " + Inlines(block, siteUrl, marks: false, breaks: false);
            case "bulletList" or "orderedList":
                var ordered = Type(block) == "orderedList";
                var position = 0;
                var lines = new List<string>();
                foreach (var item in Children(block))
                {
                    position++;
                    var paragraphs = Children(item).Select(p => Inlines(p, siteUrl, marks: true, breaks: false)).Where(p => p.Length > 0);
                    lines.Add((ordered ? $"{position}. " : "- ") + string.Join(" ", paragraphs));
                }
                return string.Join("\n", lines);
            case "image":
                return Attribute(block, "alt") is { Length: > 0 } alt ? $"[Image: {alt}]" : "[Image]";
            case "embed":
                return "[Video]";
            case "siteCard":
                return Card(block, siteUrl);
            default:
                return Inlines(block, siteUrl, marks: true, breaks: true);
        }
    }

    private static string Card(JsonElement card, string? siteUrl)
    {
        var kind = Attribute(card, "kind");
        var id = card.TryGetProperty("attrs", out var attrs) && attrs.TryGetProperty("id", out var number) && number.ValueKind == JsonValueKind.Number && number.TryGetInt32(out var value) ? value : 0;
        var path = kind switch
        {
            "season" => $"/season/{id}",
            "team" => null,
            "player" => $"/profile/{id}",
            "match" => $"/seasonmatch/{id}",
            _ => null,
        };
        return path is null ? $"[{kind} {id}]" : $"[{Capitalized(kind)} {id}]({Absolute(path, siteUrl)})";
    }

    private static string Capitalized(string? text) => string.IsNullOrEmpty(text) ? "" : char.ToUpperInvariant(text[0]) + text[1..];

    // `breaks`: whether a hard break is a line break; not in a heading or a list item, which a line break would end
    private static string Inlines(JsonElement block, string? siteUrl, bool marks, bool breaks)
    {
        var text = new StringBuilder();
        foreach (var inline in Children(block))
        {
            if (Type(inline) == "hardBreak")
            {
                text.Append(breaks ? '\n' : ' ');
                continue;
            }

            var run = Escaped(String(inline, "text") ?? "");
            if (marks)
                run = Marked(inline, run, siteUrl);
            text.Append(run);
        }
        return AtLineStart(text.ToString().Trim());
    }

    /// <summary>What starts a list in Markdown ("- ", "+ ", "1. ", "1) ") at the start of a line of the writer's own text, escaped so it stays text.</summary>
    private static string AtLineStart(string text)
        => string.Join('\n', text.Split('\n').Select(line =>
        {
            var trimmed = line.TrimStart();
            var indent = line.Length - trimmed.Length;
            var marker = 0;
            while (marker < trimmed.Length && char.IsAsciiDigit(trimmed[marker]))
                marker++;
            if (marker > 0 && marker + 1 < trimmed.Length && trimmed[marker] is '.' or ')' && trimmed[marker + 1] == ' ')
                return line[..indent] + trimmed[..marker] + "\\" + trimmed[marker..];
            return trimmed.Length > 1 && trimmed[0] is '-' or '+' && trimmed[1] == ' ' ? line[..indent] + "\\" + trimmed : line;
        }));

    private static string Marked(JsonElement inline, string run, string? siteUrl)
    {
        if (run.Length == 0 || !inline.TryGetProperty("marks", out var listed) || listed.ValueKind != JsonValueKind.Array)
            return run;
        foreach (var mark in listed.EnumerateArray())
        {
            // Whitespace stays outside the markers: "** text**" isn't bold in Markdown
            var trimmed = run.Trim();
            if (trimmed.Length == 0)
                return run;
            var before = run[..(run.Length - run.TrimStart().Length)];
            var after = run[run.TrimEnd().Length..];
            run = Type(mark) switch
            {
                "bold" => $"{before}**{trimmed}**{after}",
                "italic" => $"{before}*{trimmed}*{after}",
                "link" when Attribute(mark, "href") is { } href => $"{before}[{trimmed}]({Absolute(href, siteUrl)}){after}",
                _ => run,
            };
        }
        return run;
    }

    /// <summary>The address as a link's target: its parentheses made percent codes, so one inside it can't end the link early.</summary>
    private static string Absolute(string href, string? siteUrl)
        => (href.StartsWith('/') && siteUrl is not null ? siteUrl.TrimEnd('/') + href : href).Replace("(", "%28", StringComparison.Ordinal).Replace(")", "%29", StringComparison.Ordinal);

    /// <summary>What would be Markdown in the writer's own text, shown as written.</summary>
    private static string Escaped(string text)
    {
        var escaped = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c is '\\' or '*' or '_' or '[' or ']' or '`' or '#' or '>' or '~' or '|')
                escaped.Append('\\');
            escaped.Append(c);
        }
        return escaped.ToString();
    }

    private static string? Type(JsonElement node) => String(node, "type");

    private static string? String(JsonElement node, string name)
        => node.ValueKind == JsonValueKind.Object && node.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string? Attribute(JsonElement node, string name) => node.TryGetProperty("attrs", out var attrs) ? String(attrs, name) : null;

    private static JsonElement[] Children(JsonElement node)
        => node.ValueKind == JsonValueKind.Object && node.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array
            ? [.. content.EnumerateArray()]
            : [];
}
