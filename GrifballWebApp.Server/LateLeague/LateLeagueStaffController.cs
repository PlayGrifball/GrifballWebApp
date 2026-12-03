using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using GrifballWebApp.Domain.LateLeague;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Infrastructure.Jobs;
using GrifballWebApp.Application.Matchmaking;
using GrifballWebApp.Server.Mcp;
using System.ComponentModel.DataAnnotations;

namespace GrifballWebApp.Server.LateLeague;

/// <summary>
/// Late League's staff controls (Commissioner or Sysadmin): the matches being played and the queue, strikes with queue bans, and
/// MMR adjustments. Reads may be called with an access token; what ends or changes a match, the queue, a ban or a rating is the
/// browser's only. The Discord commands under /admin do the same (<see cref="LateLeagueStaffService"/>).
/// </summary>
[ApiController]
[Authorize(Roles = "Commissioner,Sysadmin")]
public class LateLeagueStaffController : ControllerBase
{
    private const string NoSuchMatch = "There is no such Late League match";
    private const string MatchOver = "That match is over already";
    private const string NoSuchUser = "There is no such user";

    private readonly LateLeagueStaffService _staff;
    private readonly PlayerStrikeService _strikes;
    private readonly MmrAdjustmentService _ratings;

    public LateLeagueStaffController(LateLeagueStaffService staff, PlayerStrikeService strikes, MmrAdjustmentService ratings)
    {
        _staff = staff;
        _strikes = strikes;
        _ratings = ratings;
    }

    /// <summary>The matches being played, oldest first, with their players by side (staff).</summary>
    [AllowAccessToken]
    [HttpGet("late-league/staff/matches", Name = "GetStaffLateLeagueMatches")]
    [ProducesResponseType<List<StaffMatchDto>>(StatusCodes.Status200OK)]
    public Task<List<StaffMatchDto>> GetMatches(CancellationToken ct) => _staff.ActiveMatchesAsync(ct);

    /// <summary>The players in the queue, longest queued first (staff).</summary>
    [AllowAccessToken]
    [HttpGet("late-league/staff/queue", Name = "GetStaffLateLeagueQueue")]
    [ProducesResponseType<List<StaffQueuedPlayerDto>>(StatusCodes.Status200OK)]
    public Task<List<StaffQueuedPlayerDto>> GetQueue(CancellationToken ct) => _staff.QueuedAsync(ct);

    /// <summary>Ends the active match with a winner, decided by staff: counted as a game played, won and lost, with no box score.</summary>
    [DenyAccessToken]
    [HttpPost("late-league/staff/matches/{matchID:int}/end", Name = "EndStaffLateLeagueMatch")]
    [ProducesResponseType<MatchEndedDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<ActionResult<MatchEndedDto>> EndMatch([FromRoute] int matchID, [FromBody] EndMatchRequest request, CancellationToken ct)
        => Ended(await _staff.DecideAsync(matchID, request.Winner, ct));

    /// <summary>Calls the active match off, its players back at the front of the queue when asked.</summary>
    [DenyAccessToken]
    [HttpPost("late-league/staff/matches/{matchID:int}/cancel", Name = "CancelStaffLateLeagueMatch")]
    [ProducesResponseType<MatchEndedDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<ActionResult<MatchEndedDto>> CancelMatch([FromRoute] int matchID, [FromBody] CancelMatchRequest request, CancellationToken ct)
        => Ended(await _staff.CancelAsync(matchID, request.Requeue, ct));

    /// <summary>Swaps two players of the active match between its sides.</summary>
    [DenyAccessToken]
    [HttpPost("late-league/staff/matches/{matchID:int}/swap", Name = "SwapStaffLateLeagueMatchPlayers")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> SwapPlayers([FromRoute] int matchID, [FromBody] SwapPlayersRequest request, CancellationToken ct)
        => await _staff.SwapAsync(matchID, request.UserID, request.OtherUserID, ct) switch
        {
            null => this.NotFoundProblem(NoSuchMatch),
            SwapResult.Swapped => NoContent(),
            SwapResult.MatchOver => this.ConflictProblem(MatchOver),
            SwapResult.SamePlayer => this.ConflictProblem("Pick two different players"),
            SwapResult.NotAPlayer => this.ConflictProblem("Both must be players of that match"),
            SwapResult.Kicked => this.ConflictProblem("A player who was kicked out of the match can't be swapped"),
            _ => this.ConflictProblem("They are on the same side"),
        };

    /// <summary>Adds the player to the queue, by the rules of joining it: a gamertag, not in a match, not queued, not banned.</summary>
    [DenyAccessToken]
    [HttpPost("late-league/staff/queue/{userID:int}/add", Name = "AddStaffLateLeagueQueuePlayer")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> AddToQueue([FromRoute] int userID, CancellationToken ct)
        => await _staff.AddToQueueAsync(userID, ct) switch
        {
            null => this.NotFoundProblem(NoSuchUser),
            QueueJoinResult.Joined => NoContent(),
            QueueJoinResult.NoGamertag => this.ConflictProblem("They have no gamertag linked"),
            QueueJoinResult.InMatch => this.ConflictProblem("They are in a match"),
            QueueJoinResult.AlreadyInQueue => this.ConflictProblem("They are in the queue already"),
            _ => this.ConflictProblem("They are banned from the queue"),
        };

    /// <summary>Takes the player off the queue.</summary>
    [DenyAccessToken]
    [HttpPost("late-league/staff/queue/{userID:int}/remove", Name = "RemoveStaffLateLeagueQueuePlayer")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> RemoveFromQueue([FromRoute] int userID, CancellationToken ct)
        => await _staff.RemoveFromQueueAsync(userID, ct) ? NoContent() : this.NotFoundProblem("They are not in the queue");

    /// <summary>Takes everyone off the queue.</summary>
    [DenyAccessToken]
    [HttpPost("late-league/staff/queue/clear", Name = "ClearStaffLateLeagueQueue")]
    [ProducesResponseType<QueueClearedDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<QueueClearedDto> ClearQueue(CancellationToken ct) => new() { Removed = await _staff.ClearQueueAsync(ct) };

    /// <summary>A player's strikes, newest first.</summary>
    [AllowAccessToken]
    [HttpGet("late-league/staff/players/{userID:int}/strikes", Name = "GetStaffLateLeaguePlayerStrikes")]
    [ProducesResponseType<List<PlayerStrikeDto>>(StatusCodes.Status200OK)]
    public Task<List<PlayerStrikeDto>> GetStrikes([FromRoute] int userID, CancellationToken ct) => _strikes.ListAsync(userID, ct);

    /// <summary>Gives a player a strike, with a ban from the queue (for some hours, or until lifted) or without; a ban takes them off the queue.</summary>
    [DenyAccessToken]
    [HttpPost("late-league/staff/players/{userID:int}/strikes", Name = "GiveStaffLateLeaguePlayerStrike")]
    [ProducesResponseType<PlayerStrikeDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<ActionResult<PlayerStrikeDto>> GiveStrike([FromRoute] int userID, [FromBody] GiveStrikeRequest request, CancellationToken ct)
    {
        if (JobUser.IdOf(User) is not int staffID)
            return this.UnauthorizedProblem("You must be signed in");
        var ban = request.Ban switch
        {
            StrikeBanKind.None => StrikeBan.None,
            StrikeBanKind.UntilLifted => StrikeBan.UntilLifted,
            _ when request.BanHours is > 0 and <= PlayerStrike.MaxBanHours and var hours => StrikeBan.For(TimeSpan.FromHours(hours)),
            _ => null,
        };
        if (ban is null)
            return this.BadRequestProblem($"Give a ban of 1 to {PlayerStrike.MaxBanHours} hours");
        return await _strikes.GiveAsync(userID, request.Reason, ban, staffID, ct) is { } given ? given.Strike : this.NotFoundProblem(NoSuchUser);
    }

    /// <summary>Lifts a strike's ban now.</summary>
    [DenyAccessToken]
    [HttpPost("late-league/staff/strikes/{strikeID:int}/lift", Name = "LiftStaffLateLeagueStrikeBan")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> LiftBan([FromRoute] int strikeID, CancellationToken ct)
    {
        if (JobUser.IdOf(User) is not int staffID)
            return this.UnauthorizedProblem("You must be signed in");
        return await _strikes.LiftAsync(strikeID, staffID, ct) switch
        {
            LiftResult.Lifted => NoContent(),
            LiftResult.NoSuchStrike => this.NotFoundProblem("There is no such strike"),
            _ => this.ConflictProblem("That strike has no ban in force"),
        };
    }

    /// <summary>A player's MMR adjustments, newest first.</summary>
    [AllowAccessToken]
    [HttpGet("late-league/staff/players/{userID:int}/mmr-adjustments", Name = "GetStaffLateLeaguePlayerMmrAdjustments")]
    [ProducesResponseType<List<MmrAdjustmentDto>>(StatusCodes.Status200OK)]
    public Task<List<MmrAdjustmentDto>> GetAdjustments([FromRoute] int userID, CancellationToken ct) => _ratings.ListAsync(userID, ct);

    /// <summary>Moves a player's MMR up or down for a reason, never below 0; their wins, losses and streaks stay.</summary>
    [DenyAccessToken]
    [HttpPost("late-league/staff/players/{userID:int}/mmr-adjustments", Name = "AdjustStaffLateLeaguePlayerMmr")]
    [ProducesResponseType<MmrAdjustmentDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<ActionResult<MmrAdjustmentDto>> AdjustMmr([FromRoute] int userID, [FromBody] AdjustMmrRequest request, CancellationToken ct)
    {
        if (JobUser.IdOf(User) is not int staffID)
            return this.UnauthorizedProblem("You must be signed in");
        if (request.Change == 0)
            return this.BadRequestProblem("Give a change that is not 0");
        return await _ratings.AdjustAsync(userID, request.Change, request.Reason, staffID, ct) is { } adjustment ? adjustment : this.NotFoundProblem(NoSuchUser);
    }

    private ActionResult<MatchEndedDto> Ended(MatchEnd end) => end.Result switch
    {
        MatchEndResult.Ended => new MatchEndedDto { Requeued = end.Requeued },
        MatchEndResult.NotActive => this.ConflictProblem(MatchOver),
        _ => this.NotFoundProblem(NoSuchMatch),
    };
}

/// <summary>The side that won.</summary>
public sealed class EndMatchRequest
{
    [EnumDataType(typeof(MatchedSide))]
    public required MatchedSide Winner { get; init; }
}

/// <summary>Calling a match off: whether its players go back at the front of the queue.</summary>
public sealed class CancelMatchRequest
{
    public required bool Requeue { get; init; }
}

/// <summary>Two players to swap between a match's sides.</summary>
public sealed class SwapPlayersRequest
{
    public required int UserID { get; init; }
    public required int OtherUserID { get; init; }
}

/// <summary>A match ended: how many of its players went back in the queue.</summary>
public sealed class MatchEndedDto
{
    public required int Requeued { get; init; }
}

/// <summary>The queue cleared: how many spots were taken off it.</summary>
public sealed class QueueClearedDto
{
    public required int Removed { get; init; }
}

/// <summary>A strike to give: why, and the ban with it. <c>BanHours</c> is for a ban of <c>ForATime</c> only.</summary>
public sealed class GiveStrikeRequest
{
    [Required]
    [StringLength(PlayerStrike.ReasonMaxLength, MinimumLength = 1)]
    public required string Reason { get; init; }

    [EnumDataType(typeof(StrikeBanKind))]
    public required StrikeBanKind Ban { get; init; }

    /// <summary>How long a ban of <see cref="StrikeBanKind.ForATime"/> lasts, in hours.</summary>
    [Range(1, PlayerStrike.MaxBanHours)]
    public int? BanHours { get; init; }
}

/// <summary>An MMR adjustment: how much (negative takes away) and why.</summary>
public sealed class AdjustMmrRequest
{
    [Range(-User.MaxMmrAdjustment, User.MaxMmrAdjustment)]
    public required int Change { get; init; }

    [Required]
    [StringLength(MmrAdjustment.ReasonMaxLength, MinimumLength = 1)]
    public required string Reason { get; init; }
}
