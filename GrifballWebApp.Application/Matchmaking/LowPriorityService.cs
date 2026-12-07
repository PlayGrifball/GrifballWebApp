using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Discord;
using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace GrifballWebApp.Application.Matchmaking;

/// <summary>
/// Late League low priority, the staff's: putting a player on it for a number of games (a game forfeited going on it),
/// changing how many are left, taking them off it, and who is on it. The rules are the user's
/// (<see cref="User.SetLowPriority"/>); the Discord command and the site both come here.
/// </summary>
/// <remarks>
/// A change holds the queue's lock (<see cref="IDatabaseLocks.AcquireQueueLockAsync"/>): the queue's tick records match results on the
/// same users, and the forfeit changes their MMR and record too, so the two never save over each other.
/// </remarks>
public class LowPriorityService
{
    private readonly IApplicationDbContext _context;
    private readonly IDatabaseLocks _locks;
    private readonly IOptions<DiscordOptions> _options;

    public LowPriorityService(IApplicationDbContext context, IDatabaseLocks locks, IOptions<DiscordOptions> options)
    {
        _context = context;
        _locks = locks;
        _options = options;
    }

    /// <summary>
    /// The user <paramref name="userID"/> on low priority for <paramref name="games"/> games (0 takes them off it): what
    /// changed, or null for no such player: a user with no Xbox account can't queue (an archive placeholder), so is none.
    /// Games out of 0 to <see cref="User.MaxLowPriorityGames"/> are refused.
    /// </summary>
    public async Task<LowPriorityChange?> SetAsync(int userID, int games, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(games);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(games, User.MaxLowPriorityGames);
        await using (await _locks.AcquireQueueLockAsync(QueueBusyException.StaffWait, ct))
        {
            var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == userID && u.XboxUserID != null, ct);
            if (user is null)
                return null;
            var change = user.SetLowPriority(games, _options.Value.LateLeagueRules());
            // The MMR the forfeit took, kept for the MMR's history
            if (change.MmrChange is { } record)
                _context.MmrChanges.Add(record);
            if (change.Result is not LowPriorityResult.Unchanged)
                await _context.SaveChangesAsync(ct);
            return change;
        }
    }

    /// <summary>The players on low priority, most games left first, then by name.</summary>
    public async Task<List<LowPriorityPlayerDto>> ListAsync(CancellationToken ct = default)
    {
        var onIt = await _context.Users.AsNoTracking()
            .Where(u => u.LowPriorityGames > 0)
            .Select(u => new { u.Id, u.LowPriorityGames })
            .ToListAsync(ct);
        var ids = onIt.Select(u => u.Id).ToList();
        var names = await _context.Users.AsNoTracking()
            .Where(u => ids.Contains(u.Id))
            .Select(User.Named)
            .ToDictionaryAsync(n => n.UserID, n => n.Name, ct);
        return onIt
            .Select(u => new LowPriorityPlayerDto { UserID = u.Id, Name = names.GetValueOrDefault(u.Id), GamesLeft = u.LowPriorityGames })
            .OrderByDescending(p => p.GamesLeft)
            .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}

/// <summary>A player on Late League low priority, and the games they have left to play on it.</summary>
public sealed class LowPriorityPlayerDto
{
    public required int UserID { get; init; }
    /// <summary>The name the site shows for them (<see cref="User.Named"/>); null when they have none.</summary>
    public required string? Name { get; init; }
    public required int GamesLeft { get; init; }
}
