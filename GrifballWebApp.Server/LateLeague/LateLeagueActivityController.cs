using GrifballWebApp.Application.LateLeague;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GrifballWebApp.Server.LateLeague;

/// <summary>How busy Late League has been, night by night, for its chart.</summary>
[ApiController]
public class LateLeagueActivityController : ControllerBase
{
    private readonly LateLeagueActivityService _activity;

    public LateLeagueActivityController(LateLeagueActivityService activity)
    {
        _activity = activity;
    }

    /// <summary>The nights of the last <paramref name="days"/> (at most a year) Late League played on: matches and players a night.</summary>
    [AllowAnonymous]
    [HttpGet("late-league/activity", Name = "GetLateLeagueActivity")]
    [ProducesResponseType<List<LateLeagueNightDto>>(StatusCodes.Status200OK)]
    public Task<List<LateLeagueNightDto>> GetLateLeagueActivity([FromQuery] int days = 60, CancellationToken ct = default)
        => _activity.GetAsync(days, ct);
}
