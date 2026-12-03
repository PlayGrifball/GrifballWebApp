using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using GrifballWebApp.Application.LateLeague;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Application.Matchmaking;
using GrifballWebApp.Server.Mcp;
using System.ComponentModel.DataAnnotations;

namespace GrifballWebApp.Server.LateLeague;

/// <summary>Late League: the Discord queue's matchmaking (random, skill-matched sides), as it is played now and the archive's
/// seasons of it.</summary>
[ApiController]
public class LateLeagueController : ControllerBase
{
    private readonly MatchmakingStatsService _stats;
    private readonly LowPriorityService _lowPriority;

    public LateLeagueController(MatchmakingStatsService stats, LowPriorityService lowPriority)
    {
        _stats = stats;
        _lowPriority = lowPriority;
    }

    /// <summary>Late League's current Discord matchmaking queue.</summary>
    [AllowAnonymous]
    [HttpGet("late-league/queue", Name = "GetLateLeagueQueue")]
    [ProducesResponseType<MatchmakingQueueDto>(StatusCodes.Status200OK)]
    public Task<MatchmakingQueueDto> GetQueue(CancellationToken ct) => _stats.GetQueueAsync(ct);

    /// <summary>Late League's matchmaking seasons, archived and current.</summary>
    [AllowAnonymous]
    [HttpGet("late-league/seasons", Name = "GetLateLeagueSeasons")]
    [ProducesResponseType<List<MatchmakingSeasonDto>>(StatusCodes.Status200OK)]
    public Task<List<MatchmakingSeasonDto>> GetSeasons(CancellationToken ct) => _stats.GetSeasonsAsync(ct);

    /// <summary>A Late League matchmaking season's detail.</summary>
    [AllowAnonymous]
    [HttpGet("late-league/seasons/{matchmakingSeasonID:int}", Name = "GetLateLeagueSeason")]
    [ProducesResponseType<MatchmakingSeasonDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<MatchmakingSeasonDetailDto>> GetSeason([FromRoute] int matchmakingSeasonID, CancellationToken ct)
        => await _stats.GetSeasonAsync(matchmakingSeasonID, ct) is { } season ? season : this.NotFoundProblem("There is no such Late League season");

    /// <summary>The players on low priority, most games left first (staff). A read: a token may call it.</summary>
    [Authorize(Roles = "Commissioner,Sysadmin")]
    [AllowAccessToken]
    [HttpGet("late-league/low-priority", Name = "GetLowPriorityPlayers")]
    [ProducesResponseType<List<LowPriorityPlayerDto>>(StatusCodes.Status200OK)]
    public Task<List<LowPriorityPlayerDto>> GetLowPriority(CancellationToken ct) => _lowPriority.ListAsync(ct);

    /// <summary>
    /// Puts a player on low priority for some games (going on it from none forfeits a game, a loss), changes how many are
    /// left, or takes them off it (0). Staff. It changes a player's MMR and record (the forfeit): browser only.
    /// </summary>
    [Authorize(Roles = "Commissioner,Sysadmin")]
    [DenyAccessToken]
    [HttpPost("late-league/low-priority/{userID:int}", Name = "SetLowPriority")]
    [ProducesResponseType<LowPriorityResultDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<ActionResult<LowPriorityResultDto>> SetLowPriority([FromRoute] int userID, [FromBody] SetLowPriorityRequest request, CancellationToken ct)
        => await _lowPriority.SetAsync(userID, request.Games, ct) is { } change
            ? new LowPriorityResultDto { GamesLeft = request.Games, MmrForfeited = change.MmrForfeited }
            : this.NotFoundProblem("There is no such user");
}

/// <summary>The games a player is to play on low priority: 0 takes them off it.</summary>
public sealed class SetLowPriorityRequest
{
    [Range(0, User.MaxLowPriorityGames)]
    public required int Games { get; init; }
}

/// <summary>A low priority set: the games left on it, and the MMR the forfeit going on it took (0 for none).</summary>
public sealed class LowPriorityResultDto
{
    public required int GamesLeft { get; init; }
    public required int MmrForfeited { get; init; }
}
