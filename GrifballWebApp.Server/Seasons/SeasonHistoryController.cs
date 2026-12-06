using GrifballWebApp.Application.Seasons;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GrifballWebApp.Server.Seasons;

/// <summary>Seasons as the charts compare them: the league through the years, and the season before a season.</summary>
[ApiController]
public class SeasonHistoryController : ControllerBase
{
    private readonly SeasonHistoryService _history;

    public SeasonHistoryController(SeasonHistoryService history)
    {
        _history = history;
    }

    /// <summary>Every season the caller may see, oldest first, with how many teams and players it had.</summary>
    [AllowAnonymous]
    [HttpGet("seasons/history", Name = "GetSeasonHistory")]
    [ProducesResponseType<List<SeasonSizeDto>>(StatusCodes.Status200OK)]
    public Task<List<SeasonSizeDto>> GetSeasonHistory(CancellationToken ct)
        => _history.GetAsync(SeasonVisibility.For(User), ct);

    /// <summary>The season of the same league before this one that had signups, with when they were made; 204 when there is none.</summary>
    [AllowAnonymous]
    [HttpGet("seasons/{seasonID:int}/signups/previous", Name = "GetPreviousSignups")]
    [ProducesResponseType<SeasonSignupTimesDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<ActionResult<SeasonSignupTimesDto>> GetPreviousSignups([FromRoute] int seasonID, CancellationToken ct)
        => await _history.GetPreviousSignupsAsync(seasonID, SeasonVisibility.For(User), ct) is { } previous ? previous : NoContent();
}
