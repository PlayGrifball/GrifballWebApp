using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using GrifballWebApp.Application.Audit;
using GrifballWebApp.Application.Dtos;
using GrifballWebApp.Server.Mcp;

namespace GrifballWebApp.Server.Audit;

/// <summary>The staff audit log: what commissioners and sysadmins changed, and when. Commissioners and sysadmins only.</summary>
[ApiController]
[Authorize(Roles = "Commissioner,Sysadmin")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
public class StaffActionsController(StaffActionService staffActions) : ControllerBase
{
    /// <summary>The log, newest first, a page at a time.</summary>
    [AllowAccessToken]
    [HttpGet("staff-actions", Name = "GetStaffActions")]
    [ProducesResponseType<PaginationResult<StaffActionDto>>(StatusCodes.Status200OK)]
    public Task<PaginationResult<StaffActionDto>> List([FromQuery] PaginationFilter filter, CancellationToken ct)
        => staffActions.List(filter, ct);
}
