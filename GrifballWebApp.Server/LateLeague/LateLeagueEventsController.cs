using GrifballWebApp.Application.Identity;
using GrifballWebApp.Application.LateLeague;
using GrifballWebApp.Server.Mcp;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GrifballWebApp.Server.LateLeague;

/// <summary>Late League events: time-boxed leaderboards over the queue's games. Everyone reads them (upcoming ones too); commissioners
/// and sysadmins make, change and delete them.</summary>
[ApiController]
public class LateLeagueEventsController : ControllerBase
{
    private const string Staff = SiteRoles.Commissioner + "," + SiteRoles.Sysadmin;
    private const string NoSuchEvent = "There is no such Late League event";

    private readonly LateLeagueEventService _events;

    public LateLeagueEventsController(LateLeagueEventService events)
    {
        _events = events;
    }

    /// <summary>The events: the current ones, the upcoming ones and the past ones.</summary>
    [AllowAnonymous]
    [HttpGet("late-league/events", Name = "GetLateLeagueEvents")]
    [ProducesResponseType<LateLeagueEventListDto>(StatusCodes.Status200OK)]
    public Task<LateLeagueEventListDto> List(CancellationToken ct) => _events.ListAsync(ct);

    /// <summary>An event with its standings.</summary>
    [AllowAnonymous]
    [HttpGet("late-league/events/{lateLeagueEventID:int}", Name = "GetLateLeagueEvent")]
    [ProducesResponseType<LateLeagueEventDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<LateLeagueEventDetailDto>> Get([FromRoute] int lateLeagueEventID, CancellationToken ct)
        => await _events.GetAsync(lateLeagueEventID, ct) is { } e ? e : this.NotFoundProblem(NoSuchEvent);

    /// <summary>Makes an event. Commissioners and sysadmins.</summary>
    [Authorize(Roles = Staff)]
    [DenyAccessToken]
    [HttpPost("late-league/events", Name = "CreateLateLeagueEvent")]
    [ProducesResponseType<LateLeagueEventDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> Create([FromBody] SaveLateLeagueEventRequest request, CancellationToken ct)
    {
        var e = await _events.CreateAsync(request, ct);
        return CreatedAtRoute("GetLateLeagueEvent", new { lateLeagueEventID = e.LateLeagueEventID }, e);
    }

    /// <summary>Changes an event; once it has started its metric, medal and start stay. Commissioners and sysadmins.</summary>
    [Authorize(Roles = Staff)]
    [DenyAccessToken]
    [HttpPost("late-league/events/{lateLeagueEventID:int}", Name = "EditLateLeagueEvent")]
    [ProducesResponseType<LateLeagueEventDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<LateLeagueEventDto>> Edit([FromRoute] int lateLeagueEventID, [FromBody] SaveLateLeagueEventRequest request, CancellationToken ct)
        => await _events.EditAsync(lateLeagueEventID, request, ct) is { } e ? e : this.NotFoundProblem(NoSuchEvent);

    /// <summary>Deletes an event that has not started. Commissioners and sysadmins.</summary>
    [Authorize(Roles = Staff)]
    [DenyAccessToken]
    [HttpPost("late-league/events/{lateLeagueEventID:int}/delete", Name = "DeleteLateLeagueEvent")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> Delete([FromRoute] int lateLeagueEventID, CancellationToken ct)
        => await _events.DeleteAsync(lateLeagueEventID, ct) ? NoContent() : this.NotFoundProblem(NoSuchEvent);

    /// <summary>The Halo medals a medal event may count. Commissioners and sysadmins.</summary>
    [Authorize(Roles = Staff)]
    [AllowAccessToken]
    [HttpGet("late-league/events/medals", Name = "GetLateLeagueEventMedals")]
    [ProducesResponseType<List<LateLeagueEventMedalDto>>(StatusCodes.Status200OK)]
    public Task<List<LateLeagueEventMedalDto>> Medals(CancellationToken ct) => _events.MedalsAsync(ct);
}
