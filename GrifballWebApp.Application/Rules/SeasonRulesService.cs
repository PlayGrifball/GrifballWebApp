using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.EventOrganizer;
using GrifballWebApp.Domain.League;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.Rules;

/// <summary>A season's rules as a reader sees them.</summary>
public sealed class SeasonRulesDto
{
    public required int SeasonID { get; init; }

    /// <summary>The rules, a rich text JSON document; null when the reader sees none: none were written, or they aren't published and the reader isn't staff.</summary>
    public string? Content { get; init; }

    /// <summary>Whether everyone can read them. A draft is shown to staff alone.</summary>
    public required bool IsPublished { get; init; }

    /// <summary>When they were published (UTC); null for a draft or none.</summary>
    public DateTime? PublishedAt { get; init; }
}

/// <summary>What staff save of a season's rules.</summary>
public sealed class SaveSeasonRulesRequest
{
    /// <summary>The rich text, a JSON document as <see cref="SeasonRulesDto.Content"/>.</summary>
    public string? Content { get; init; }
}

/// <summary>Where staff start a season's rules from.</summary>
public sealed class CopySeasonRulesRequest
{
    /// <summary>The season whose rules are copied.</summary>
    public int FromSeasonID { get; init; }
}

/// <summary>
/// A season's rules (<see cref="SeasonRules"/>): everyone reads them once published; staff write, publish, unpublish and copy
/// them from another season. A refusal is a <see cref="SeasonRefusedException"/> (a rich text one a
/// <see cref="GrifballWebApp.Domain.Shared.RichTextRuleException"/>), shown to the writer.
/// </summary>
public sealed class SeasonRulesService(IApplicationDbContext context, TimeProvider? time = null)
{
    public const string NoSuchSeason = "There is no such season.";
    public const string NoRulesToCopy = "That season has no rules to copy.";
    public const string CopyFromItself = "A season's rules can't be copied from the season itself.";
    public const string NoRulesYet = "This season has no rules yet: write them first.";

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <summary>
    /// <paramref name="seasonID"/>'s rules as the reader sees them: staff get a draft too. The season is the caller's to have checked
    /// (the API's season filter 404s a hidden one).
    /// </summary>
    public async Task<SeasonRulesDto> GetAsync(int seasonID, bool staff, CancellationToken ct = default)
    {
        var rules = await context.SeasonRules.AsNoTracking().SingleOrDefaultAsync(r => r.SeasonID == seasonID, ct);
        return rules is not null && (staff || rules.IsPublished) ? ToDto(rules) : new SeasonRulesDto { SeasonID = seasonID, IsPublished = false };
    }

    /// <summary>Whether the season has rules everyone can read (its tab shows).</summary>
    public Task<bool> HasPublishedAsync(int seasonID, CancellationToken ct = default)
        => context.SeasonRules.AsNoTracking().AnyAsync(r => r.SeasonID == seasonID && r.PublishedAt != null, ct);

    /// <summary>
    /// Saves the text: the first time as an unpublished draft, after that over the rules there (published or not).
    /// </summary>
    public async Task<SeasonRulesDto> WriteAsync(int seasonID, string? content, CancellationToken ct = default)
    {
        await RequireSeasonAsync(seasonID, ct);
        var rules = await context.SeasonRules.SingleOrDefaultAsync(r => r.SeasonID == seasonID, ct);
        if (rules is null)
        {
            rules = SeasonRules.Draft(seasonID, content);
            context.SeasonRules.Add(rules);
        }
        else
            rules.Edit(content);
        await context.SaveChangesAsync(ct);
        return ToDto(rules);
    }

    /// <summary>Shows the rules to everyone (<paramref name="published"/>), or takes them back to staff's alone.</summary>
    public async Task<SeasonRulesDto> PublishAsync(int seasonID, bool published, CancellationToken ct = default)
    {
        await RequireSeasonAsync(seasonID, ct);
        var rules = await context.SeasonRules.SingleOrDefaultAsync(r => r.SeasonID == seasonID, ct)
            ?? throw new SeasonRefusedException(NoRulesYet);
        if (published)
            rules.Publish(_time.GetUtcNow().UtcDateTime);
        else
            rules.Unpublish();
        await context.SaveChangesAsync(ct);
        return ToDto(rules);
    }

    /// <summary>
    /// Starts <paramref name="seasonID"/>'s rules from <paramref name="fromSeasonID"/>'s: a copy of the text as an unpublished
    /// draft, in place of any it has. The two are apart from then on.
    /// </summary>
    public async Task<SeasonRulesDto> CopyAsync(int seasonID, int fromSeasonID, CancellationToken ct = default)
    {
        await RequireSeasonAsync(seasonID, ct);
        var rules = await CopyIntoAsync(seasonID, fromSeasonID, ct);
        await context.SaveChangesAsync(ct);
        return ToDto(rules);
    }

    /// <summary>
    /// The copy, made and tracked but not saved: for a save that makes more (a season's, with its copied teams). The season is
    /// the caller's to have saved.
    /// </summary>
    public async Task<SeasonRules> CopyIntoAsync(int seasonID, int fromSeasonID, CancellationToken ct = default)
    {
        if (seasonID == fromSeasonID)
            throw new SeasonRefusedException(CopyFromItself);
        var source = await context.SeasonRules.AsNoTracking().SingleOrDefaultAsync(r => r.SeasonID == fromSeasonID, ct)
            ?? throw new SeasonRefusedException(NoRulesToCopy);
        var rules = await context.SeasonRules.SingleOrDefaultAsync(r => r.SeasonID == seasonID, ct);
        if (rules is null)
        {
            rules = SeasonRules.CopyOf(seasonID, source);
            context.SeasonRules.Add(rules);
        }
        else
            rules.CopyFrom(source);
        return rules;
    }

    private async Task RequireSeasonAsync(int seasonID, CancellationToken ct)
    {
        if (!await context.Seasons.AnyAsync(s => s.SeasonID == seasonID, ct))
            throw new SeasonRefusedException(NoSuchSeason, StatusCodes.Status404NotFound);
    }

    private static SeasonRulesDto ToDto(SeasonRules rules) => new()
    {
        SeasonID = rules.SeasonID,
        Content = rules.Content,
        IsPublished = rules.IsPublished,
        PublishedAt = rules.PublishedAt,
    };
}
