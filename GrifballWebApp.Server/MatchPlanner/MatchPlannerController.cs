using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using GrifballWebApp.Application.MatchPlanner;
using GrifballWebApp.Server.Mcp;

namespace GrifballWebApp.Server.MatchPlanner;

/// <summary>A season's regular matches: made from its teams, listed scheduled and unscheduled, and given their times.</summary>
[ApiController]
public class MatchPlannerController : ControllerBase
{
    private readonly MatchPlannerService _matchPlannerService;

    public MatchPlannerController(MatchPlannerService matchPlannerService)
    {
        _matchPlannerService = matchPlannerService;
    }

    /// <summary>Makes the season's regular matches: each team plays the others this many times at home, best of this many.</summary>
    [Authorize(Roles = "Commissioner,Sysadmin")]
    [AllowAccessToken]
    [HttpPost("seasons/{seasonID:int}/matches/generate", Name = "CreateSeasonMatches")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    public async Task<IActionResult> CreateSeasonMatches([FromRoute] int seasonID, [FromQuery] int homeMatchesPerTeam, [FromQuery] int bestOf, CancellationToken ct)
    {
        if (homeMatchesPerTeam <= 0)
            return this.BadRequestProblem("homeMatchesPerTeam should be at least 1");
        if (bestOf <= 0)
            return this.BadRequestProblem("bestOf should be at least 1");

        await _matchPlannerService.CreateSeasonMatches(seasonID: seasonID, homeMatchesPerTeam: homeMatchesPerTeam, bestOf: bestOf, ct);
        return NoContent();
    }

    /// <summary>A season's regular matches that have no time yet.</summary>
    [AllowAnonymous]
    [HttpGet("seasons/{seasonID:int}/matches/unscheduled", Name = "GetUnscheduledMatches")]
    [ProducesResponseType<List<UnscheduledMatchDto>>(StatusCodes.Status200OK)]
    public Task<List<UnscheduledMatchDto>> GetUnscheduledMatches([FromRoute] int seasonID, CancellationToken ct)
    {
        return _matchPlannerService.GetUnscheduledMatches(seasonID, ct);
    }

    /// <summary>A season's regular matches that have a time.</summary>
    [AllowAnonymous]
    [HttpGet("seasons/{seasonID:int}/matches/scheduled", Name = "GetScheduledMatches")]
    [ProducesResponseType<List<ScheduledMatchDto>>(StatusCodes.Status200OK)]
    public Task<List<ScheduledMatchDto>> GetScheduledMatches([FromRoute] int seasonID, CancellationToken ct)
    {
        return _matchPlannerService.GetScheduledMatches(seasonID, ct);
    }

    /// <summary>A season's calendar: every match that has a time, the playoffs' too, and the season's own dates.</summary>
    [AllowAnonymous]
    [HttpGet("seasons/{seasonID:int}/matches/calendar", Name = "GetSeasonCalendar")]
    [ProducesResponseType<SeasonCalendarDto>(StatusCodes.Status200OK)]
    public Task<SeasonCalendarDto> GetSeasonCalendar([FromRoute] int seasonID, CancellationToken ct)
    {
        return _matchPlannerService.GetSeasonCalendar(seasonID, ct);
    }

    /// <summary>Sets a match's time (null: unscheduled again).</summary>
    [Authorize(Roles = "Commissioner,Sysadmin")]
    [AllowAccessToken]
    [HttpPost("season-matches/{seasonMatchID:int}/time", Name = "UpdateMatchTime")]
    [ProducesResponseType<List<GrifballWebApp.Application.Scheduling.ScheduleConflict>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    public async Task<IActionResult> UpdateMatchTime([FromRoute] int seasonMatchID, [FromBody] UpdateMatchTimeDto dto, CancellationToken ct)
    {
        dto.SeasonMatchID = seasonMatchID;
        // Set, and what is wrong with the time (the season's rules): warnings for the page to show
        return Ok((await _matchPlannerService.UpdateMatchTime(dto, ct))?.ToList() ?? []);
    }
}
