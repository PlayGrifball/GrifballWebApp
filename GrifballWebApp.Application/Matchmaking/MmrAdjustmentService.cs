using GrifballWebApp.Application.Database;
using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.Matchmaking;

/// <summary>
/// Late League MMR adjustments, the staff's: moving a player's rating up or down for a reason, and the history of them. The rules are the
/// user's (<see cref="User.AdjustMmr"/>); wins, losses and streaks are not touched. The Discord command and the site both come here.
/// </summary>
/// <remarks>A change holds the queue's lock (<see cref="IDatabaseLocks.AcquireQueueLockAsync"/>): the tick records match results on the same users.</remarks>
public class MmrAdjustmentService
{
    private readonly IApplicationDbContext _context;
    private readonly IDatabaseLocks _locks;
    private readonly TimeProvider _time;

    public MmrAdjustmentService(IApplicationDbContext context, IDatabaseLocks locks, TimeProvider? time = null)
    {
        _context = context;
        _locks = locks;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>The user's MMR moved by <paramref name="change"/> for <paramref name="reason"/>, by the staff member <paramref name="byUserID"/>; null for no such user.</summary>
    public async Task<MmrAdjustmentDto?> AdjustAsync(int userID, int change, string reason, int byUserID, CancellationToken ct = default)
    {
        await using (await _locks.AcquireQueueLockAsync(QueueBusyException.StaffWait, ct))
        {
            var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == userID, ct);
            if (user is null)
                return null;
            var adjustment = user.AdjustMmr(change, reason, byUserID, _time.GetUtcNow().UtcDateTime);
            _context.MmrAdjustments.Add(adjustment);
            await _context.SaveChangesAsync(ct);
            return MmrAdjustmentDto.From(adjustment, await NamesOf([byUserID], ct));
        }
    }

    /// <summary>The user's adjustments, newest first.</summary>
    public async Task<List<MmrAdjustmentDto>> ListAsync(int userID, CancellationToken ct = default)
    {
        var adjustments = await _context.MmrAdjustments.AsNoTracking().Where(a => a.UserID == userID)
            .OrderByDescending(a => a.At).ThenByDescending(a => a.MmrAdjustmentID)
            .ToListAsync(ct);
        var names = await NamesOf(adjustments.Select(a => a.ByUserID).Distinct().ToList(), ct);
        return adjustments.Select(a => MmrAdjustmentDto.From(a, names)).ToList();
    }

    private async Task<Dictionary<int, string?>> NamesOf(List<int> userIDs, CancellationToken ct)
        => await _context.Users.AsNoTracking().Where(u => userIDs.Contains(u.Id)).Select(User.Named).ToDictionaryAsync(n => n.UserID, n => n.Name, ct);
}

/// <summary>A staff adjustment of a player's MMR.</summary>
public sealed class MmrAdjustmentDto
{
    public required int AdjustmentID { get; init; }
    public required int UserID { get; init; }
    public required int Change { get; init; }
    public required int MmrBefore { get; init; }
    public required int MmrAfter { get; init; }
    public required string Reason { get; init; }
    public required int ByUserID { get; init; }
    public required string? ByName { get; init; }
    public required DateTime At { get; init; }

    internal static MmrAdjustmentDto From(MmrAdjustment a, IReadOnlyDictionary<int, string?> names) => new()
    {
        AdjustmentID = a.MmrAdjustmentID,
        UserID = a.UserID,
        Change = a.Change,
        MmrBefore = a.MmrBefore,
        MmrAfter = a.MmrAfter,
        Reason = a.Reason,
        ByUserID = a.ByUserID,
        ByName = names.GetValueOrDefault(a.ByUserID),
        At = a.At,
    };
}
