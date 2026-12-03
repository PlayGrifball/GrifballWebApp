using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Dtos;
using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Text.RegularExpressions;

namespace GrifballWebApp.Application.Audit;

/// <summary>One entry of the staff audit log, as the page shows it.</summary>
public class StaffActionDto
{
    public int StaffActionID { get; set; }
    // When it was made (UTC)
    public DateTime OccurredAt { get; set; }
    public int ActorUserID { get; set; }
    // The name the site shows for the staff member (never their login name); null when they have none
    public string? ActorName { get; set; }
    // What was done: "Season edited", "Match decided"
    public required string Action { get; set; }
    // What it was done to, in a line
    public required string Summary { get; set; }
    // A path of the site to what changed ("/season/12"); null when it has no page
    public string? Link { get; set; }
}

/// <summary>Reads the staff audit log (<see cref="StaffAction"/>): commissioners and sysadmins only (the controller's role check).</summary>
public class StaffActionService(IApplicationDbContext context)
{
    /// <summary>"User 12" in a summary: entries wrote the user's ID, as they had no name to hand; the page shows the name.</summary>
    private static readonly Regex UserReference = new(@"\bUser #(\d+)\b", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>Rows before the page, as a long so a huge page number is past the end (an empty page), not an overflow.</summary>
    private static int Offset(PaginationFilter filter) => (int)Math.Min((long)(filter.PageNumber - 1) * filter.PageSize, int.MaxValue);

    /// <summary>A page of the log, newest first.</summary>
    public async Task<PaginationResult<StaffActionDto>> List(PaginationFilter filter, CancellationToken ct = default)
    {
        var query = context.StaffActions.AsNoTracking();
        var total = await query.CountAsync(ct);
        var page = await query.OrderByDescending(a => a.OccurredAt).ThenByDescending(a => a.StaffActionID)
            .Skip(Offset(filter)).Take(filter.PageSize)
            .Select(a => new StaffActionDto
            {
                StaffActionID = a.StaffActionID,
                OccurredAt = a.OccurredAt,
                ActorUserID = a.ActorUserID,
                Action = a.Action,
                Summary = a.Summary,
                Link = a.Link,
            })
            .ToArrayAsync(ct);

        // The names of the staff on this page, and of the users its summaries name ("User 12"), as the site shows them: one query
        var ids = page.Select(a => a.ActorUserID).Concat(page.SelectMany(a => MentionedUserIDs(a.Summary))).Distinct().ToList();
        var names = (await context.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).Select(User.Named).ToListAsync(ct))
            .Where(n => n.Name is not null)
            .ToDictionary(n => n.UserID, n => n.Name!);
        foreach (var entry in page)
        {
            entry.ActorName = names.GetValueOrDefault(entry.ActorUserID);
            // A user with no name, or none any more, stays "User 12"
            entry.Summary = UserReference.Replace(entry.Summary, m => UserID(m) is int id && names.TryGetValue(id, out var name) ? name : m.Value);
        }

        return new PaginationResult<StaffActionDto> { TotalCount = total, Results = page };
    }

    private static IEnumerable<int> MentionedUserIDs(string summary)
        => UserReference.Matches(summary).Select(UserID).OfType<int>();

    /// <summary>The ID a "User 12" names; null when it is too big to be one.</summary>
    private static int? UserID(Match reference)
        => int.TryParse(reference.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;
}
