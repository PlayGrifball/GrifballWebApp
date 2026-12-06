using GrifballWebApp.Application.Seasons;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GrifballWebApp.Server.Seasons;

/// <summary>A season's past as its charts compare it: the season of its league before it.</summary>
[ApiController]
public class SeasonHistoryController : ControllerBase
{
    private readonly SeasonHistoryService _history;

    public SeasonHistoryController(SeasonHistoryService history)
    {
        _history = history;
    }

    /// <summary>The season of the same league before this one that had signups, with when they were made; 204 when there is none.</summary>
    [AllowAnonymous]
    [HttpGet("seasons/{seasonID:int}/signups/previous", Name = "GetPreviousSignups")]
    [ProducesResponseType<SeasonSignupTimesDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<ActionResult<SeasonSignupTimesDto>> GetPreviousSignups([FromRoute] int seasonID, CancellationToken ct)
        => await _history.GetPreviousSignupsAsync(seasonID, SeasonVisibility.For(User), ct) is { } previous ? previous : NoContent();
}
