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

    /// <summary>
    /// Which version of the rules this is, for staff to send back with a save: it changes with every change, so a save of an older
    /// version is refused (409). Null when the reader sees none.
    /// </summary>
    public Guid? Version { get; init; }
}

/// <summary>What staff save of a season's rules.</summary>
public sealed class SaveSeasonRulesRequest
{
    /// <summary>The rich text, a JSON document as <see cref="SeasonRulesDto.Content"/>.</summary>
    public string? Content { get; init; }

    /// <summary>The version the text was written from (<see cref="SeasonRulesDto.Version"/>); null when there were no rules yet.</summary>
    public Guid? Version { get; init; }
}

/// <summary>What staff publish or unpublish a season's rules at.</summary>
public sealed class SeasonRulesVersionRequest
{
    /// <summary>The version the page showed (<see cref="SeasonRulesDto.Version"/>).</summary>
    public Guid? Version { get; init; }
}

/// <summary>Where staff start a season's rules from.</summary>
public sealed class CopySeasonRulesRequest
{
    /// <summary>The season whose rules are copied.</summary>
    public int FromSeasonID { get; init; }

    /// <summary>The version of this season's own rules that the copy replaces; null when it has none.</summary>
    public Guid? Version { get; init; }
}

/// <summary>Someone else changed a season's rules since the writer read them (a 409): nothing was saved.</summary>
public sealed class SeasonRulesConflictException() : Exception(SeasonRulesService.Conflict);

/// <summary>
/// A season's rules (<see cref="SeasonRules"/>): everyone reads them once published; staff write, publish, unpublish and copy
/// them from another season. A refusal is a <see cref="SeasonRefusedException"/> (a rich text one a
/// <see cref="GrifballWebApp.Domain.Shared.RichTextRuleException"/>), shown to the writer. Staff change them against the version
/// they read (<see cref="SeasonRulesDto.Version"/>): another's change since is a <see cref="SeasonRulesConflictException"/>, so
/// the last save never silently wins.
/// </summary>
public sealed class SeasonRulesService(IApplicationDbContext context, TimeProvider? time = null)
{
    public const string NoSuchSeason = "There is no such season.";
    public const string NoRulesToCopy = "That season has no rules to copy.";
    public const string CopyFromItself = "A season's rules can't be copied from the season itself.";
    public const string NoRulesYet = "This season has no rules yet: write them first.";
    public const string Conflict = "Someone else changed these rules. Nothing was saved.";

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
    /// Saves the text: the first time as an unpublished draft, after that over the rules there (published or not). Written from
    /// <paramref name="version"/> (null: none were there); anything else is a <see cref="SeasonRulesConflictException"/>, two first
    /// drafts at once included.
    /// </summary>
    public async Task<SeasonRulesDto> WriteAsync(int seasonID, string? content, Guid? version, CancellationToken ct = default)
    {
        await RequireSeasonAsync(seasonID, ct);
        var rules = await context.SeasonRules.SingleOrDefaultAsync(r => r.SeasonID == seasonID, ct);
        RequireVersion(rules, version);
        if (rules is null)
        {
            rules = SeasonRules.Draft(seasonID, content);
            context.SeasonRules.Add(rules);
        }
        else
            rules.Edit(content);
        await SaveAsync(seasonID, ct);
        return ToDto(rules);
    }

    /// <summary>Shows the rules to everyone (<paramref name="published"/>), or takes them back to staff's alone; at <paramref name="version"/>.</summary>
    public async Task<SeasonRulesDto> PublishAsync(int seasonID, bool published, Guid? version, CancellationToken ct = default)
    {
        var rules = await ChangingAsync(seasonID, version, ct);
        Change(rules, published);
        await SaveAsync(seasonID, ct);
        return ToDto(rules);
    }

    /// <summary>
    /// <see cref="PublishAsync"/> of the rules as they are: for a Discord command and the agents' tools, which show no version to
    /// write from. A change made at the same moment is still a <see cref="SeasonRulesConflictException"/>.
    /// </summary>
    public async Task<SeasonRulesDto> PublishCurrentAsync(int seasonID, bool published, CancellationToken ct = default)
    {
        await RequireSeasonAsync(seasonID, ct);
        var rules = await context.SeasonRules.SingleOrDefaultAsync(r => r.SeasonID == seasonID, ct) ?? throw new SeasonRefusedException(NoRulesYet);
        Change(rules, published);
        await SaveAsync(seasonID, ct);
        return ToDto(rules);
    }

    /// <summary>
    /// Starts <paramref name="seasonID"/>'s rules from <paramref name="fromSeasonID"/>'s: a copy of the text as an unpublished
    /// draft, in place of any it has (those at <paramref name="version"/>). The two are apart from then on.
    /// </summary>
    public async Task<SeasonRulesDto> CopyAsync(int seasonID, int fromSeasonID, Guid? version, CancellationToken ct = default)
    {
        await RequireSeasonAsync(seasonID, ct);
        // The row the version is checked against is the row that is changed: one read, so a save landing between two can't be replaced
        var rules = await CopyIntoAsync(seasonID, fromSeasonID, own => RequireVersion(own, version), ct);
        await SaveAsync(seasonID, ct);
        return ToDto(rules);
    }

    /// <summary>
    /// The copy, made and tracked but not saved: for a save that makes more (a season's, with its copied teams). The season is
    /// the caller's to have saved. The season's own rules are read once, tracked; <paramref name="mayReplace"/> sees that row
    /// (null: none yet) and refuses by throwing, before anything is changed.
    /// </summary>
    public async Task<SeasonRules> CopyIntoAsync(int seasonID, int fromSeasonID, Action<SeasonRules?> mayReplace, CancellationToken ct = default)
    {
        if (seasonID == fromSeasonID)
            throw new SeasonRefusedException(CopyFromItself);
        var rules = await context.SeasonRules.SingleOrDefaultAsync(r => r.SeasonID == seasonID, ct);
        mayReplace(rules);
        var source = await context.SeasonRules.AsNoTracking().SingleOrDefaultAsync(r => r.SeasonID == fromSeasonID, ct)
            ?? throw new SeasonRefusedException(NoRulesToCopy);
        if (rules is null)
        {
            rules = SeasonRules.CopyOf(seasonID, source);
            context.SeasonRules.Add(rules);
        }
        else
            rules.CopyFrom(source);
        return rules;
    }

    /// <summary>Whether the season has rules of its own, published or not: what a copy into it would replace.</summary>
    public Task<bool> HasAsync(int seasonID, CancellationToken ct = default)
        => context.SeasonRules.AsNoTracking().AnyAsync(r => r.SeasonID == seasonID, ct);

    private async Task<SeasonRules> ChangingAsync(int seasonID, Guid? version, CancellationToken ct)
    {
        await RequireSeasonAsync(seasonID, ct);
        var rules = await context.SeasonRules.SingleOrDefaultAsync(r => r.SeasonID == seasonID, ct) ?? throw new SeasonRefusedException(NoRulesYet);
        RequireVersion(rules, version);
        return rules;
    }

    private void Change(SeasonRules rules, bool published)
    {
        if (published)
            rules.Publish(_time.GetUtcNow().UtcDateTime);
        else
            rules.Unpublish();
    }

    /// <summary>Refuses (<see cref="SeasonRulesConflictException"/>) a change from any version but the rules' own now; null: none there.</summary>
    private static void RequireVersion(SeasonRules? rules, Guid? version)
    {
        if (rules?.Version != version)
            throw new SeasonRulesConflictException();
    }

    /// <summary>
    /// Saves (also the changes of a copy made with <see cref="CopyIntoAsync"/>). A lost race is a conflict: the row was changed meanwhile (its version is no longer the one the save is made against),
    /// or a first draft was made at the same time (the season's key is taken, and the row is there now). Any other failed save, a
    /// database that timed out or deadlocked, stays the failure it is.
    /// </summary>
    public async Task SaveAsync(int seasonID, CancellationToken ct = default)
    {
        try
        {
            await context.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new SeasonRulesConflictException();
        }
        catch (DbUpdateException failed)
        {
            var wasFirstDraft = failed.Entries.Any(e => e.Entity is SeasonRules && e.State == EntityState.Added);
            if (wasFirstDraft && await context.SeasonRules.AsNoTracking().AnyAsync(r => r.SeasonID == seasonID, ct))
                throw new SeasonRulesConflictException();
            throw;
        }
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
        Version = rules.Version,
    };
}
