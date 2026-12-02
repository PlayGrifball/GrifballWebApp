using GrifballWebApp.Application.Database;
using GrifballWebApp.Domain.LateLeague;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.Matchmaking;

/// <summary>
/// Joining and leaving the matchmaking queue, by its rules (<see cref="QueuedPlayer.Join"/>). The Discord buttons (<c>MatchmakingButtonHandler</c>) and the site (<c>QueueController</c>)
/// both go through here; each says the outcome its own way.
/// A change is the spot's to tell (<see cref="PlayerQueued"/>, <see cref="PlayerLeftQueue"/>): once saved, the pages showing
/// the queue load its size again, and the player's own, open elsewhere, their place (LiveUpdatesHandler).
/// </summary>
public class QueueMembership
{
    private readonly IQueueRepository _queue;
    private readonly IApplicationDbContext _context;

    public QueueMembership(IQueueRepository queue, IApplicationDbContext context)
    {
        _queue = queue;
        _context = context;
    }

    /// <summary>Joins the queue. <c>Count</c> is the queue's size once joined, 0 when refused.</summary>
    public async Task<QueueJoinOutcome> Join(int userId, CancellationToken ct = default)
        => await Join(await _queue.PlayerState(userId, ct), ct);

    /// <summary>Joins the queue as the user with this Discord account: the user, gamertag and match are one query.</summary>
    public async Task<QueueJoinOutcome> JoinByDiscord(long discordUserId, CancellationToken ct = default)
        => await Join(await _queue.PlayerStateByDiscord(discordUserId, ct), ct);

    private async Task<QueueJoinOutcome> Join(QueuePlayerState? player, CancellationToken ct)
    {
        if (player is null)
            return new(QueueJoinResult.NoGamertag, 0);
        var join = QueuedPlayer.Join(player.UserId, player.HasGamertag, player.InMatch, player.InQueue, DateTime.UtcNow);
        if (join.Spot is null)
            return new(join.Result, 0);
        // Joined by another request since the check (the Discord button and the site at once)
        if (await _queue.AddPlayerToQueue(join.Spot, ct) is false)
            return new(QueueJoinResult.AlreadyInQueue, 0);

        return new(QueueJoinResult.Joined, await _queue.Count(ct), player.LowPriorityGames);
    }

    /// <summary>Leaves the queue. <c>Count</c> is the queue's size once left, 0 when refused.</summary>
    public async Task<(QueueLeaveResult Result, int Count)> Leave(int userId, CancellationToken ct = default)
    {
        if (await _queue.RemovePlayerToQueue(userId, ct) is false)
            return (QueueLeaveResult.NotInQueue, 0);

        return (QueueLeaveResult.Left, await _queue.Count(ct));
    }

    /// <summary>Leaves the queue as the user with this Discord account.</summary>
    public async Task<(QueueLeaveResult Result, int Count)> LeaveByDiscord(long discordUserId, CancellationToken ct = default)
    {
        var userId = await _context.Users
            .Where(x => x.DiscordUserID == discordUserId)
            .Select(x => (int?)x.Id)
            .FirstOrDefaultAsync(ct);
        return userId is int id ? await Leave(id, ct) : (QueueLeaveResult.NotInQueue, 0);
    }
}

/// <summary>
/// A join's outcome (<see cref="QueueMembership"/>): <c>Count</c> is the queue's size once joined (0 when refused), and
/// <c>LowPriorityGames</c> the games the player still has to play on low priority (0 when refused or not on it).
/// </summary>
public sealed record QueueJoinOutcome(QueueJoinResult Result, int Count, int LowPriorityGames = 0)
{
    /// <summary>The result and the queue's size, as a join gave them before low priority.</summary>
    public void Deconstruct(out QueueJoinResult result, out int count)
    {
        result = Result;
        count = Count;
    }
}

/// <summary>What a player is told about joining or leaving, on Discord and on the site alike.</summary>
public static class QueueMessages
{
    public const string NoGamertag = "You must set your gamertag first";

    /// <summary>The site's Join where matchmaking does not run (a preview without Discord): nobody would be matched.</summary>
    public const string LateLeagueOff = "Late League is off here";

    public static string For(QueueJoinResult result) => result switch
    {
        QueueJoinResult.NoGamertag => NoGamertag,
        QueueJoinResult.AlreadyInQueue => "You are already in the Late League queue!",
        QueueJoinResult.InMatch => "You are already in a Late League match!",
        _ => "You have joined the Late League queue! 🎉",
    };

    /// <summary>A join's message, with the player's low priority when they joined on it.</summary>
    public static string For(QueueJoinOutcome outcome)
        => outcome is { Result: QueueJoinResult.Joined, LowPriorityGames: > 0 and var games }
            ? $"{For(outcome.Result)}\n{LowPriority(games)}"
            : For(outcome.Result);

    /// <summary>What a player on low priority is told: why they may wait, and for how long it lasts.</summary>
    public static string LowPriority(int games)
        => $"You are on low priority for {(games == 1 ? "1 more game" : $"{games} more games")}: players who aren't are matched first.";

    public static string For(QueueLeaveResult result) => result switch
    {
        QueueLeaveResult.NotInQueue => "You are not in the Late League queue.",
        _ => "You have left the Late League queue",
    };
}
