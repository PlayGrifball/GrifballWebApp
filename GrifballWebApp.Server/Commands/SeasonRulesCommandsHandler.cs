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

    /// <summary>
    /// The rules' Markdown within <see cref="ShownLimit"/>, with the link to the rest when it is longer: cut at the last paragraph
    /// or line (else word) boundary where no link, bold or italic is open, so no half a link or mark is shown.
    /// </summary>
    public static string Shown(string markdown, string link)
    {
        if (markdown.Length <= ShownLimit)
            return markdown;
        var cut = CutAt(markdown, ShownLimit);
        return $"{markdown[..cut].TrimEnd()}\n\n…\n[Read all of the rules]({link})";
    }

    /// <summary>Where to cut <paramref name="markdown"/> at or before <paramref name="limit"/>: a boundary outside any link or mark.</summary>
    private static int CutAt(string markdown, int limit)
    {
        var boundaries = new Boundaries();
        var marks = new OpenMarks();
        for (var i = 0; i < limit; i++)
        {
            if (markdown[i] == '\\')
            {
                i++;
                continue;
            }

            var c = markdown[i];
            marks.Advance(markdown, ref i);
            if (marks.NoneOpen)
                boundaries.Note(markdown, i, c);
        }

        var found = boundaries.Best(limit / 2);
        return found > 0 ? found : (char.IsHighSurrogate(markdown[limit - 1]) ? limit - 1 : limit);
    }

    /// <summary>The last paragraph, line and word boundary seen, outside any link or mark.</summary>
    private sealed class Boundaries
    {
        private int _paragraph = -1, _line = -1, _word = -1;

        public void Note(string text, int i, char c)
        {
            if (c == ' ')
                _word = i;
            else if (c == '\n' && i + 1 < text.Length && text[i + 1] == '\n')
                _paragraph = i;
            else if (c == '\n')
                _line = i;
        }

        /// <summary>A paragraph, if one is at or after <paramref name="half"/>; else a line, else a word: never the middle of one. Else the last of any.</summary>
        public int Best(int half)
        {
            foreach (var boundary in new[] { _paragraph, _line, _word })
            {
                if (boundary >= half)
                    return boundary;
            }
            return Math.Max(_paragraph, Math.Max(_line, _word));
        }
    }

    /// <summary>What is open where the text is read to: a link's text or address, bold, italic. A cut inside any would show half of it.</summary>
    private sealed class OpenMarks
    {
        private bool _linkText, _linkTarget, _bold, _italic;

        public bool NoneOpen => !(_linkText || _linkTarget || _bold || _italic);

        /// <summary>Takes the character at <paramref name="i"/> in (a mark of two characters takes the second too).</summary>
        public void Advance(string text, ref int i)
        {
            var c = text[i];
            var next = i + 1 < text.Length ? text[i + 1] : '\0';
            if (_linkTarget)
                _linkTarget = c != ')';
            else if (c == '[')
                _linkText = true;
            else if (c == ']' && _linkText)
            {
                _linkText = false;
                _linkTarget = next == '(';
                i += _linkTarget ? 1 : 0;
            }
            else if (c == '*' && next == '*')
            {
                _bold = !_bold;
                i++;
            }
            else if (c == '*')
                _italic = !_italic;
        }
    }

    /// <summary>Staff publish a season's rules (<paramref name="publish"/>), or take them back to a draft; the reply is theirs alone.</summary>
    public async Task Publish(IDiscordInteractionContext context, string? season, bool publish)
    {
        await context.Defer(ephemeral: true);
        if (await caller.Require(context, DiscordCaller.Roles.Staff) is null
            || await lookups.SeasonFor(context, season, SeasonPurpose.Upcoming, SeasonViewer.Staff) is not int id)
            return;
        await rules.PublishCurrentAsync(id, publish);
        var name = (await seasons.GetSeasonName(id))!;
        await context.Reply(publish
            ? $"{name}'s rules are published: {urls.SeasonRules(id)}"
            : $"{name}'s rules are a draft again: only staff see them.");
    }
}
