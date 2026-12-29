using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using GrifballWebApp.Application.Commissioner;
using GrifballWebApp.Application.Identity;
using GrifballWebApp.Application.Reschedule;
using GrifballWebApp.Server.Mcp;

namespace GrifballWebApp.Server.Commissioner;

[ApiController]
[Authorize(Roles = "Commissioner,Sysadmin")]
[AllowAccessToken]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
public class CommissionerDashboardController : ControllerBase
{
    private readonly CommissionerDashboardService _dashboard;
    private readonly RescheduleService _rescheduleService;

    public CommissionerDashboardController(CommissionerDashboardService dashboard, RescheduleService rescheduleService)
    {
        _dashboard = dashboard;
        _rescheduleService = rescheduleService;
    }

    /// <summary>
    /// The commissioner dashboard: a season's stage and checklist, what waits for staff (pending reschedules, overdue matches,
    /// seasons that won't be public by their signups, stat flags), and staff's latest changes. Commissioners and sysadmins only.
    /// </summary>
    /// <param name="seasonID">The season to show; left out, or for no such season, the running one, else the next to start, else the one that ended last.</param>
    /// <param name="ct">Canceled when the caller goes away.</param>
    [HttpGet("commissioner-dashboard", Name = "GetDashboardData")]
    [ProducesResponseType<CommissionerDashboardDto>(StatusCodes.Status200OK)]
    public Task<CommissionerDashboardDto> GetDashboardData([FromQuery] int? seasonID, CancellationToken ct)
        => _dashboard.GetAsync(seasonID, User.IsInRole(SiteRoles.Sysadmin), ct);

    /// <summary>Matches overdue for rescheduling. Commissioners and sysadmins only.</summary>
    [HttpGet("season-matches/overdue", Name = "GetOverdueMatches")]
    [ProducesResponseType<List<OverdueMatchDto>>(StatusCodes.Status200OK)]
    public Task<List<OverdueMatchDto>> GetOverdueMatches(CancellationToken ct)
    {
        return _rescheduleService.GetOverdueMatchesAsync(ct);
    }
}
