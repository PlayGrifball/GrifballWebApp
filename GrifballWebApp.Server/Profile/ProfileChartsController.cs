using GrifballWebApp.Application.Profile;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GrifballWebApp.Server.Profile;

/// <summary>What a profile's charts draw beyond its stats.</summary>
[ApiController]
public class ProfileChartsController : ControllerBase
{
    private readonly ProfileChartsService _charts;

    public ProfileChartsController(ProfileChartsService charts)
    {
        _charts = charts;
    }

    /// <summary>The nights a player played Halo Infinite matches on, in league time, oldest first; none without an Xbox account.</summary>
    [AllowAnonymous]
    [HttpGet("users/{userID:int}/activity", Name = "GetPlayerActivity")]
    [ProducesResponseType<List<ActivityDayDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<List<ActivityDayDto>>> GetPlayerActivity([FromRoute] int userID, CancellationToken ct)
        => await _charts.GetActivityAsync(userID, ct) is { } days ? days : this.NotFoundProblem(ApiProblems.NoSuchUser);

    /// <summary>A player's Late League MMR over time: each game's and staff adjustment's change, in order.</summary>
    [AllowAnonymous]
    [HttpGet("users/{userID:int}/mmr-history", Name = "GetMmrHistory")]
    [ProducesResponseType<MmrHistoryDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<MmrHistoryDto>> GetMmrHistory([FromRoute] int userID, CancellationToken ct)
        => await _charts.GetMmrHistoryAsync(userID, ct) is { } history ? history : this.NotFoundProblem(ApiProblems.NoSuchUser);
}
