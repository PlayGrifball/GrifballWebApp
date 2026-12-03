using GrifballWebApp.Application.Database;
using GrifballWebApp.Domain.LateLeague;
using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.Matchmaking;

/// <summary>
/// Late League strikes, the staff's: giving a player one (with a ban from the queue or without), lifting a ban early, and a
/// player's strike history. The rules are the strike's (<see cref="PlayerStrike"/>); the Discord commands and the site both
/// come here, and joining the queue reads the bans through <c>IQueueRepository.BanOf</c>.
/// </summary>
/// <remarks>
/// A change holds the queue's lock (<see cref="IDatabaseLocks.AcquireQueueLockAsync"/>): a ban begins by taking the player's spot off the queue, which
/// the tick reads and matches players out of.
/// </remarks>
public class PlayerStrikeService
{
    private readonly IApplicationDbContext _context;
    private readonly IDatabaseLocks _locks;
    private readonly TimeProvider _time;

    public PlayerStrikeService(IApplicationDbContext context, IDatabaseLocks locks, TimeProvider? time = null)
    {
        _context = context;
        _locks = locks;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>
    /// The user <paramref name="userID"/> given a strike by the staff member <paramref name="byUserID"/>. A ban begins at once: a
    /// spot they hold in the queue is taken off it. Null for no such user.
    /// </summary>
    public async Task<StrikeGiven?> GiveAsync(int userID, string reason, StrikeBan ban, int byUserID, CancellationToken ct = default)
    {
        var cleaned = PlayerStrike.CleanReason(reason);
        await using (await _locks.AcquireQueueLockAsync(QueueBusyException.StaffWait, ct))
        {
            if (!await _context.Users.AnyAsync(u => u.Id == userID, ct))
                return null;
            var strike = PlayerStrike.Give(userID, cleaned, _time.GetUtcNow().UtcDateTime, byUserID, ban);
            _context.PlayerStrikes.Add(strike);
            var removed = false;
            if (ban.Kind is not StrikeBanKind.None && await _context.QueuedPlayer.FirstOrDefaultAsync(QueuedPlayer.Of(userID), ct) is { } spot)
            {
                spot.Leave();
                _context.QueuedPlayer.Remove(spot);
                removed = true;
            }
            await _context.SaveChangesAsync(ct);
            return new(await ToDto(strike, ct), removed);
        }
    }

    /// <summary>Lifts the ban of this strike now (<see cref="PlayerStrike.Lift"/>).</summary>
    public async Task<LiftResult> LiftAsync(int strikeID, int byUserID, CancellationToken ct = default)
    {
        var strike = await _context.PlayerStrikes.FirstOrDefaultAsync(s => s.PlayerStrikeID == strikeID, ct);
        if (strike is null)
            return LiftResult.NoSuchStrike;
        return strike.Lift(_time.GetUtcNow().UtcDateTime, byUserID) && await SaveAsync(ct) ? LiftResult.Lifted : LiftResult.NoBanInForce;
    }

    /// <summary>Lifts every ban in force on the user; how many were. Null for no such user.</summary>
    public async Task<int?> LiftBansAsync(int userID, int byUserID, CancellationToken ct = default)
    {
        if (!await _context.Users.AnyAsync(u => u.Id == userID, ct))
            return null;
        var now = _time.GetUtcNow().UtcDateTime;
        var inForce = await _context.PlayerStrikes.Where(PlayerStrike.Of(userID)).Where(PlayerStrike.InForceAt(now)).ToListAsync(ct);
        var lifted = inForce.Count(s => s.Lift(now, byUserID));
        if (lifted > 0)
            await _context.SaveChangesAsync(ct);
        return lifted;
    }

    /// <summary>The user's strikes, newest first.</summary>
    public async Task<List<PlayerStrikeDto>> ListAsync(int userID, CancellationToken ct = default)
    {
        var strikes = await _context.PlayerStrikes.AsNoTracking().Where(PlayerStrike.Of(userID))
            .OrderByDescending(s => s.GivenAt).ThenByDescending(s => s.PlayerStrikeID)
            .ToListAsync(ct);
        var names = await NamesOf(strikes.SelectMany(s => new[] { s.GivenByUserID, s.LiftedByUserID ?? 0 }).Where(id => id != 0).Distinct().ToList(), ct);
        var now = _time.GetUtcNow().UtcDateTime;
        return strikes.Select(s => PlayerStrikeDto.From(s, now, names)).ToList();
    }

    private async Task<bool> SaveAsync(CancellationToken ct)
    {
        await _context.SaveChangesAsync(ct);
        return true;
    }

    private async Task<PlayerStrikeDto> ToDto(PlayerStrike strike, CancellationToken ct)
        => PlayerStrikeDto.From(strike, _time.GetUtcNow().UtcDateTime, await NamesOf([strike.GivenByUserID], ct));

    private async Task<Dictionary<int, string?>> NamesOf(List<int> userIDs, CancellationToken ct)
        => await _context.Users.AsNoTracking().Where(u => userIDs.Contains(u.Id)).Select(User.Named).ToDictionaryAsync(n => n.UserID, n => n.Name, ct);
}

/// <summary>A strike given, and whether a spot in the queue went with the ban.</summary>
public sealed record StrikeGiven(PlayerStrikeDto Strike, bool RemovedFromQueue);

/// <summary>What lifting a ban did.</summary>
public enum LiftResult
{
    Lifted,
    NoSuchStrike,
    /// <summary>It has none in force: none was given, it ended, or it was lifted already.</summary>
    NoBanInForce,
}

/// <summary>A strike of a player, with who gave and lifted it.</summary>
public sealed class PlayerStrikeDto
{
    public required int StrikeID { get; init; }
    public required int UserID { get; init; }
    public required string Reason { get; init; }
    public required DateTime GivenAt { get; init; }
    public required int GivenByUserID { get; init; }
    public required string? GivenByName { get; init; }
    public required StrikeBanKind BanKind { get; init; }
    /// <summary>When a ban for a time ends (UTC); null for no ban and for one until lifted.</summary>
    public required DateTime? BanEndsAt { get; init; }
    /// <summary>The ban keeps the player out of the queue now.</summary>
    public required bool BanInForce { get; init; }
    public required DateTime? LiftedAt { get; init; }
    public required string? LiftedByName { get; init; }

    internal static PlayerStrikeDto From(PlayerStrike strike, DateTime now, IReadOnlyDictionary<int, string?> names) => new()
    {
        StrikeID = strike.PlayerStrikeID,
        UserID = strike.UserID,
        Reason = strike.Reason,
        GivenAt = strike.GivenAt,
        GivenByUserID = strike.GivenByUserID,
        GivenByName = names.GetValueOrDefault(strike.GivenByUserID),
        BanKind = strike.BanKind,
        BanEndsAt = strike.BanEndsAt,
        BanInForce = strike.BansAt(now),
        LiftedAt = strike.LiftedAt,
        LiftedByName = strike.LiftedByUserID is int by ? names.GetValueOrDefault(by) : null,
    };
}
