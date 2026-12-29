using GrifballWebApp.Application.Audit;
using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Dtos;
using GrifballWebApp.Application.EventOrganizer;
using GrifballWebApp.Application.Reschedule;
using GrifballWebApp.Application.StatFlags;
using GrifballWebApp.Domain.Archive;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.Commissioner;

/// <summary>
/// The commissioner dashboard (#880): one season's stage and checklist, what waits for staff in every season (reschedules,
/// overdue matches, seasons that won't be public by their signups, stat flags, and gamertag claims for a sysadmin), and
/// staff's latest changes. The site's dashboard, /admin dashboard and the agents' get_commissioner_dashboard all read it.
/// </summary>
public class CommissionerDashboardService
{
    /// <summary>Hours overdue past which a match is critical: three days.</summary>
    public const int CriticalHoursOverdue = 72;

    /// <summary>How many of staff's latest changes it shows; the audit log has them all.</summary>
    public const int RecentActionCount = 8;

    private readonly RescheduleService _reschedules;
    private readonly EventOrganizerService _seasons;
    private readonly StaffStatFlagService _statFlags;
    private readonly SeasonDashboardService _season;
    private readonly StaffActionService _actions;
    private readonly IApplicationDbContext _context;

    public CommissionerDashboardService(RescheduleService reschedules, EventOrganizerService seasons, StaffStatFlagService statFlags,
        SeasonDashboardService season, StaffActionService actions, IApplicationDbContext context)
    {
        _reschedules = reschedules;
        _seasons = seasons;
        _statFlags = statFlags;
        _season = season;
        _actions = actions;
        _context = context;
    }

    /// <summary>
    /// The dashboard, on <paramref name="seasonID"/> (<see cref="SeasonDashboardService.GetAsync"/> has the default).
    /// <paramref name="isSysadmin"/>: with what only a sysadmin can deal with.
    /// </summary>
    public async Task<CommissionerDashboardDto> GetAsync(int? seasonID = null, bool isSysadmin = false, CancellationToken ct = default)
    {
        var pendingReschedules = await _reschedules.GetPendingReschedulesAsync(ct);
        var overdueMatches = await _reschedules.GetOverdueMatchesAsync(ct);
        var notPublic = await _seasons.GetSeasonsNotPublicBySignups(ct);
        var openStatFlags = await _statFlags.OpenFlagCountAsync(ct);
        var pendingClaims = isSysadmin
            ? await _context.GamertagClaims.CountAsync(c => c.Status == GamertagClaimStatus.Pending, ct)
            : 0;
        var summary = new DashboardSummaryDto
        {
            PendingRescheduleCount = pendingReschedules.Count,
            OverdueMatchCount = overdueMatches.Count,
            CriticalOverdueCount = overdueMatches.Count(m => m.HoursOverdue > CriticalHoursOverdue),
            SeasonsNotPublicBySignupsCount = notPublic.Count,
            OpenStatFlagCount = openStatFlags,
        };
        var season = await _season.GetAsync(seasonID, ct);
        return new CommissionerDashboardDto
        {
            Seasons = await _season.ListAsync(ct),
            Season = season,
            Attention = Attention(summary, notPublic, pendingClaims, season?.SeasonID),
            PendingReschedules = pendingReschedules,
            OverdueMatches = overdueMatches,
            SeasonsNotPublicBySignups = notPublic,
            RecentActions = [.. (await _actions.List(new PaginationFilter(1, RecentActionCount), ct)).Results],
            Summary = summary,
        };
    }

    /// <summary>What waits for staff, the most urgent first.</summary>
    private static List<AttentionItemDto> Attention(DashboardSummaryDto summary, List<SeasonNotPublicBySignupsDto> notPublic, int pendingClaims, int? seasonID)
    {
        // The dashboard's own lists, on the season shown
        string OnDashboard(string list) => seasonID is int id ? $"/commissioner-dashboard?seasonID={id}&list={list}" : $"/commissioner-dashboard?list={list}";
        var items = new List<AttentionItemDto>();
        void Add(int count, AttentionSeverity severity, string one, string many, string link)
        {
            if (count > 0)
                items.Add(new AttentionItemDto { Severity = severity, Title = $"{count} {(count == 1 ? one : many)}", Link = link });
        }

        Add(summary.CriticalOverdueCount, AttentionSeverity.Urgent, "match over 3 days overdue", "matches over 3 days overdue", OnDashboard("overdue"));
        items.AddRange(notPublic.Select(s => new AttentionItemDto
        {
            Severity = AttentionSeverity.Urgent,
            Title = $"{s.SeasonName} won't be public by its signups",
            Link = $"/seasonEdit/{s.SeasonID}",
        }));
        Add(summary.PendingRescheduleCount, AttentionSeverity.Normal, "reschedule to decide", "reschedules to decide", OnDashboard("reschedules"));
        Add(summary.OverdueMatchCount - summary.CriticalOverdueCount, AttentionSeverity.Normal, "match overdue", "matches overdue", OnDashboard("overdue"));
        Add(summary.OpenStatFlagCount, AttentionSeverity.Normal, "stat flag to check", "stat flags to check", "/stat-flags");
        Add(pendingClaims, AttentionSeverity.Normal, "gamertag claim to decide", "gamertag claims to decide", "/usermanagement/claims");
        return items;
    }
}
