using DiscordInterface.Generated;
using GrifballWebApp.Application;
using GrifballWebApp.Application.Rules;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Server.Commands;

/// <summary>
/// A season's rules in Discord: <c>/season rules</c> shows them to everyone once they are published (a long text is cut, with a
/// link to the whole of it on the site), and <c>/admin rules publish</c> and <c>unpublish</c> are staff's, held to the site's roles
/// as the rules endpoints are. Writing the text stays on the site, in its editor. <see cref="SeasonCommands"/> and
/// <see cref="AdminCommands"/> only wrap their context and call these.
/// </summary>
public class SeasonRulesCommandsHandler(DiscordCaller caller, CommandLookups lookups, SeasonService seasons, SeasonRulesService rules, UrlService urls)
{
    /// <summary>What a season with no published rules is told.</summary>
    public const string NoRulesYet = "has no published rules yet.";

    /// <summary>How much of the rules an embed shows: the rest is on the site (an embed's limit is 4096 characters).</summary>
    public const int ShownLimit = 3000;

    /// <summary>The rules of a season anyone sees, as an embed linking to the whole of them on the site.</summary>
    public async Task Show(IDiscordInteractionContext context, string? season)
    {
        await context.Defer(ephemeral: false);
        // The reply is the channel's: a season not announced yet is none, and so are rules not published
        if (await lookups.SeasonFor(context, season) is not int id)
            return;
        var name = (await seasons.GetSeasonName(id))!;
        var link = urls.SeasonRules(id);
        var shown = await rules.GetAsync(id, staff: false);
        await context.Reply(CommandReplies.Embed($"{name} rules", link,
            shown.Content is null ? $"{name} {NoRulesYet}" : Shown(RichTextMarkdown.From(shown.Content, urls.Page("")), link)));
    }

    /// <summary>The rules' Markdown, cut at the last blank line within <see cref="ShownLimit"/> when it is longer, with the link to the rest.</summary>
    public static string Shown(string markdown, string link)
    {
        if (markdown.Length <= ShownLimit)
            return markdown;
        // At a paragraph, so a mark isn't left open; else wherever the limit falls (never half of a surrogate pair)
        var cut = markdown.LastIndexOf("\n\n", ShownLimit - 1, StringComparison.Ordinal);
        if (cut < ShownLimit / 2)
            cut = char.IsHighSurrogate(markdown[ShownLimit - 1]) ? ShownLimit - 1 : ShownLimit;
        return $"{markdown[..cut].TrimEnd()}\n\n…\n[Read all of the rules]({link})";
    }

    /// <summary>Staff publish a season's rules (<paramref name="publish"/>), or take them back to a draft; the reply is theirs alone.</summary>
    public async Task Publish(IDiscordInteractionContext context, string? season, bool publish)
    {
        await context.Defer(ephemeral: true);
        if (await caller.Require(context, DiscordCaller.Roles.Staff) is null
            || await lookups.SeasonFor(context, season, SeasonPurpose.Upcoming, SeasonViewer.Staff) is not int id)
            return;
        await rules.PublishAsync(id, publish);
        var name = (await seasons.GetSeasonName(id))!;
        await context.Reply(publish
            ? $"{name}'s rules are published: {urls.SeasonRules(id)}"
            : $"{name}'s rules are a draft again: only staff see them.");
    }
}
