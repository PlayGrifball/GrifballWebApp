using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Teams;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Server.Mcp;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GrifballWebApp.Server.Teams;

/// <summary>A player to add to a team's roster.</summary>
public class AddRosterPlayerRequestDto
{
    public required int UserID { get; set; }
    /// <summary>When they joined (UTC), for a player who has played for the team already; null: now.</summary>
    public DateTime? JoinedAt { get; set; }
}

/// <summary>A player of a team to make its captain.</summary>
public class RosterPlayerRequestDto
{
    public required int UserID { get; set; }
}

/// <summary>A player to take off a team's roster.</summary>
public class RemoveRosterPlayerRequestDto
{
    public required int UserID { get; set; }
    /// <summary>Why they leave: QuitSeasonEarly, Banned or RemovedByStaff (a trade has its own way).</summary>
    public required RosterLeave Reason { get; set; }
    /// <summary>When they left (UTC), for a player who has played for another team since; null: now.</summary>
    public DateTime? LeftAt { get; set; }
}

/// <summary>
/// A team's roster once its season has started or a game of it is reported, for commissioners and sysadmins: adding a player, taking one off with a
/// reason, changing the captain, and the changes made so far. Before then, the draft board (<see cref="TeamsController"/>).
/// </summary>
[ApiController]
[Authorize(Roles = "Commissioner,Sysadmin")]
[AllowAccessToken]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
public class RosterController(RosterService rosters, IApplicationDbContext context) : ControllerBase
{
    /// <summary>The team's roster changes after the draft, the latest first: who joined and how, who left and why.</summary>
    [HttpGet("teams/{teamID:int}/roster/changes", Name = "GetRosterChanges")]
    [ProducesResponseType<List<RosterChangeDto>>(StatusCodes.Status200OK)]
    public Task<List<RosterChangeDto>> GetRosterChanges([FromRoute] int teamID, CancellationToken ct)
        => RosterChanges.OfTeamAsync(context, teamID, ct);

    /// <summary>Puts a player on the team, now or since an earlier time of the season. Refused for one on a team of the season already, or then.</summary>
    [HttpPost("teams/{teamID:int}/roster", Name = "AddRosterPlayer")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> AddRosterPlayer([FromRoute] int teamID, [FromBody] AddRosterPlayerRequestDto dto, CancellationToken ct)
    {
        await rosters.AddAsync(teamID, dto.UserID, dto.JoinedAt, ct);
        return NoContent();
    }

    /// <summary>Takes a player off the team, now or since an earlier time, keeping when and why; their games for it stay its. Refused for the captain.</summary>
    [HttpPost("teams/{teamID:int}/roster/remove", Name = "RemoveRosterPlayer")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> RemoveRosterPlayer([FromRoute] int teamID, [FromBody] RemoveRosterPlayerRequestDto dto, CancellationToken ct)
    {
        await rosters.RemoveAsync(teamID, dto.UserID, dto.Reason, dto.LeftAt, ct);
        return NoContent();
    }

    /// <summary>Makes another of the team's players its captain; the captain before stays on the team.</summary>
    [HttpPost("teams/{teamID:int}/roster/captain", Name = "ChangeTeamCaptain")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> ChangeTeamCaptain([FromRoute] int teamID, [FromBody] RosterPlayerRequestDto dto, CancellationToken ct)
    {
        await rosters.ChangeCaptainAsync(teamID, dto.UserID, ct);
        return NoContent();
    }
}
