using System.ComponentModel;
using GrifballWebApp.Application.Rules;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Application.Tools;

/// <summary>A season's rules for a model to read: the league's own text as Markdown, and where it is on the site.</summary>
/// <param name="SeasonID">The season.</param>
/// <param name="SeasonName">Its name.</param>
/// <param name="IsPublished">Whether everyone can read these rules (staff also get a draft).</param>
/// <param name="Link">The rules page on the site.</param>
/// <param name="Text">The rules as Markdown; null when the caller sees none (see <paramref name="Note"/>).</param>
/// <param name="Note">Why there is no text, or that it is a draft; null otherwise.</param>
public sealed record SeasonRulesText(int SeasonID, string SeasonName, bool IsPublished, string? Text, string? Note, string Link);

/// <summary>
/// A season's rules, open to everyone once published: the same as the site's rules page, which a season not announced yet doesn't
/// have for anyone but staff (<see cref="SeasonVisibility"/>), nor does a draft.
/// </summary>
public class SeasonRulesTools(ToolCaller caller, SeasonService seasons, SeasonVisibility visibility, SeasonRulesService rules, UrlService urls)
{
    /// <summary>What a season with no rules the caller may read is told.</summary>
    public const string NoRulesYet = "This season has no published rules yet.";

    /// <summary>What staff are told of rules not published yet.</summary>
    public const string DraftNote = "These rules are a draft only staff see: they are not published.";

    [Description("A season's rules, as the league wrote them (the site's rules page): the text as Markdown, and the link to the page. "
        + "Staff also get rules not published yet, marked as a draft. A season with none says so: never make rules up.")]
    public async Task<SeasonRulesText> GetSeasonRules(
        [Description("The season's ID; left out, the running season, else the one that ended last.")] int? seasonID = null,
        CancellationToken ct = default)
    {
        var id = await SeasonOrDefault(seasonID, ct);
        var name = (await seasons.GetSeasonName(id, ct))!;
        var found = await rules.GetAsync(id, caller.Viewer is SeasonViewer.Staff, ct);
        var link = (caller.RelativeLinks ? UrlService.Relative : urls).SeasonRules(id);
        return found.Content is null
            ? new SeasonRulesText(id, name, false, null, NoRulesYet, link)
            : new SeasonRulesText(id, name, found.IsPublished, RichTextMarkdown.From(found.Content, caller.RelativeLinks ? null : urls.Page("")), found.IsPublished ? null : DraftNote, link);
    }

    private async Task<int> SeasonOrDefault(int? seasonID, CancellationToken ct)
    {
        if (seasonID is int id)
            return await visibility.CanSeeSeason(id, caller.Viewer, ct) ? id : throw new ToolException($"There is no season {id}: list_seasons has their IDs.");
        var season = await seasons.GetDefaultSeasonID(SeasonPurpose.Current, caller.Viewer, ct);
        return season != 0 ? season : throw new ToolException(SeasonTools.NoSeasonYet);
    }
}
