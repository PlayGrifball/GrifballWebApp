using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Dtos;
using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;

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

        // The names of the staff on this page, as the site shows them
        var actors = page.Select(a => a.ActorUserID).Distinct().ToList();
        var names = await context.Users.AsNoTracking().Where(u => actors.Contains(u.Id)).Select(User.Named).ToListAsync(ct);
        foreach (var entry in page)
            entry.ActorName = names.FirstOrDefault(n => n.UserID == entry.ActorUserID)?.Name;

        return new PaginationResult<StaffActionDto> { TotalCount = total, Results = page };
    }
}
