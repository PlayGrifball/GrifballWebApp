using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace GrifballWebApp.Domain.Shared;

/// <summary>
/// The videos a post can embed: a YouTube video, a Twitch video (a VOD) or a Twitch channel's stream, each by the ID the site
/// gives it. A post keeps the provider and the ID, never an address: the page makes the player's address from them, so only
/// these players can ever be on a page.
/// </summary>
public static partial class RichTextEmbeds
{
    public const string YouTube = "youtube";
    public const string TwitchVideo = "twitchVideo";
    public const string TwitchChannel = "twitchChannel";

    [GeneratedRegex("^[A-Za-z0-9_-]{11}$", RegexOptions.None, 1000)]
    private static partial Regex YouTubeId();

    [GeneratedRegex("^[0-9]{1,15}$", RegexOptions.None, 1000)]
    private static partial Regex TwitchVideoId();

    [GeneratedRegex("^[A-Za-z0-9_]{3,25}$", RegexOptions.None, 1000)]
    private static partial Regex TwitchChannelName();

    /// <summary>Whether <paramref name="id"/> is an ID <paramref name="provider"/> gives.</summary>
    public static bool IsValid(string provider, string id) => provider switch
    {
        YouTube => YouTubeId().IsMatch(id),
        TwitchVideo => TwitchVideoId().IsMatch(id),
        TwitchChannel => TwitchChannelName().IsMatch(id),
        _ => false,
    };

    /// <summary>The embed node as it is kept; refuses (<see cref="RichTextRuleException"/>) a provider or ID not listed.</summary>
    public static JsonObject Clean(JsonElement node)
    {
        string? provider = null, id = null;
        if (node.TryGetProperty("attrs", out var attrs) && attrs.ValueKind == JsonValueKind.Object)
        {
            provider = Text(attrs, "provider");
            id = Text(attrs, "id");
        }

        return provider is not null && id is not null && IsValid(provider, id)
            ? new JsonObject { ["type"] = "embed", ["attrs"] = new JsonObject { ["provider"] = provider, ["id"] = id } }
            : throw new RichTextRuleException("A video has to be a YouTube video or a Twitch video or channel.");
    }

    private static string? Text(JsonElement attrs, string name)
        => attrs.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
