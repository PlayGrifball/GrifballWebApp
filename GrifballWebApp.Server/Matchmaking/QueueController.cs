using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using GrifballWebApp.Domain.LateLeague;
using GrifballWebApp.Application.Matchmaking;
using GrifballWebApp.Infrastructure.Jobs;
using GrifballWebApp.Infrastructure.Preview;

namespace GrifballWebApp.Server.Matchmaking;

/// <summary>The matchmaking queue as the signed-in user (if any) sees it.</summary>
public class QueueStatusDto
{
    /// <summary>How many players are in the queue.</summary>
    public required int Count { get; set; }
    /// <summary>
    /// Matchmaking runs here, so joining is allowed: not in a preview without Discord, where the matchmaking tick is off
    /// and nobody who joined would ever be matched.
    /// </summary>
    public required bool Open { get; set; }
    public required bool SignedIn { get; set; }
    /// <summary>The user has a gamertag linked, which joining needs.</summary>
    public required bool HasGamertag { get; set; }
    public required bool InQueue { get; set; }
    public required bool InMatch { get; set; }
    /// <summary>Late League games the signed-in player still has to play on low priority (matched after everyone else); 0 when not on it.</summary>
    public required int LowPriorityGames { get; set; }
    /// <summary>Staff banned the signed-in player from the queue (a strike): they can't join until it ends or is lifted.</summary>
    public required bool Banned { get; set; }
    /// <summary>When the ban ends (UTC); null for a ban until staff lift it, and when not banned.</summary>
    public DateTime? BanEndsAt { get; set; }
    /// <summary>Why they are banned (the strike's reason); null when not banned.</summary>
    public string? BanReason { get; set; }
}

/// <summary>
/// The matchmaking queue from the site: its size for everyone, and joining and leaving for signed-in players, on the
/// Discord buttons' rules (<see cref="QueueMembership"/>). Matches are made by the worker's matchmaking tick, which
/// also updates the queue's Discord message, within 10 seconds of a change made here.
/// </summary>
[ApiController]
public class QueueController : ControllerBase
{
    private readonly QueueMembership _membership;
    private readonly IQueueRepository _queue;
    private readonly bool _open;

    public QueueController(QueueMembership membership, IQueueRepository queue, IConfiguration configuration)
    {
        _membership = membership;
        _queue = queue;
        // The matchmaking tick (MatchmakingQueueJob) runs unless Discord is off
        _open = !PreviewMode.DisablesDiscord(configuration);
    }

    /// <summary>The matchmaking queue's size and whether it's open, plus the signed-in user's own membership in it.</summary>
    [AllowAnonymous]
    [HttpGet("queue", Name = "GetQueueStatus")]
    [ProducesResponseType<QueueStatusDto>(StatusCodes.Status200OK)]
    public Task<QueueStatusDto> Status(CancellationToken ct) => StatusOf(JobUser.IdOf(User), ct);

    /// <summary>Joins the signed-in user to the matchmaking queue.</summary>
    [Authorize]
    [HttpPost("queue/join", Name = "JoinQueue")]
    [ProducesResponseType<QueueStatusDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<ActionResult<QueueStatusDto>> Join(CancellationToken ct)
    {
        if (JobUser.IdOf(User) is not int userId)
            return this.UnauthorizedProblem("You must be signed in to queue");
        if (!_open)
            return this.ConflictProblem(QueueMessages.LateLeagueOff);
        var joined = await _membership.Join(userId, ct);
        if (joined.Result is not QueueJoinResult.Joined)
            return this.ConflictProblem(joined.Ban is { } ban ? QueueMessages.Banned(ban, discord: false) : QueueMessages.For(joined.Result));
        return Joined(joined.Count, joined.LowPriorityGames);
    }

    /// <summary>Allowed even where matchmaking is off: nobody should be stuck in the queue.</summary>
    [Authorize]
    [HttpPost("queue/leave", Name = "LeaveQueue")]
    [ProducesResponseType<QueueStatusDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<ActionResult<QueueStatusDto>> Leave(CancellationToken ct)
    {
        if (JobUser.IdOf(User) is not int userId)
            return this.UnauthorizedProblem("You must be signed in to queue");
        var (result, _) = await _membership.Leave(userId, ct);
        if (result is not QueueLeaveResult.Left)
            return this.ConflictProblem(QueueMessages.For(result));
        // Read again, not assumed: leaving needs no gamertag, so the player may have none
        return await StatusOf(userId, ct);
    }

    /// <summary>After a join: the player has a gamertag and is not in a match, or it would have been refused.</summary>
    private QueueStatusDto Joined(int count, int lowPriorityGames)
        => new() { Count = count, Open = _open, SignedIn = true, HasGamertag = true, InQueue = true, InMatch = false, LowPriorityGames = lowPriorityGames, Banned = false };

    /// <summary>The signed-in player's part is one query, with the size (<see cref="IQueueRepository.PlayerState"/>).</summary>
    private async Task<QueueStatusDto> StatusOf(int? userId, CancellationToken ct)
    {
        if (userId is int id && await _queue.PlayerState(id, ct) is { } player)
        {
            return new QueueStatusDto
            {
                Count = player.QueueCount,
                Open = _open,
                SignedIn = true,
                HasGamertag = player.HasGamertag,
                InQueue = player.InQueue,
                InMatch = player.InMatch,
                LowPriorityGames = player.LowPriorityGames,
                Banned = player.Ban is not null,
                BanEndsAt = player.Ban?.EndsAt,
                BanReason = player.Ban?.Reason,
            };
        }

        // Signed out, or signed in as a user that is gone
        return new QueueStatusDto { Count = await _queue.Count(ct), Open = _open, SignedIn = userId is not null, HasGamertag = false, InQueue = false, InMatch = false, LowPriorityGames = 0, Banned = false };
    }
}
