using GrifballWebApp.Application.Discord;
using GrifballWebApp.Application.Extensions;
using GrifballWebApp.Application.Matchmaking;
using GrifballWebApp.Application.Queries;
using GrifballWebApp.Domain.LateLeague;
using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace GrifballWebApp.Infrastructure.Matchmaking;

/// <summary>
/// Late League's staff controls over its matches and its queue: ending an active match with a winner (counted as a vote-decided
/// one is), calling one off (its players back at the front of the queue or not), swapping two players between its sides, and
/// adding players to the queue, removing them, or clearing it. The rules are the aggregates' (<see cref="MatchedMatch"/>,
/// <see cref="QueuedPlayer"/>); the Discord commands and the site both come here.
/// </summary>
/// <remarks>
/// Every change holds the queue's lock (<see cref="QueueService.LockName"/>), as <see cref="LowPriorityService"/> does: the queue's
/// tick reads the queue and the active matches, makes matches and records results on the same rows, so the two never race.
/// </remarks>
public class LateLeagueStaffService
{
    private readonly GrifballContext _context;
    private readonly IQueueRepository _queue;
    private readonly IOptions<DiscordOptions> _options;
    private readonly TimeProvider _time;

    public LateLeagueStaffService(GrifballContext context, IQueueRepository queue, IOptions<DiscordOptions> options, TimeProvider? time = null)
    {
        _context = context;
        _queue = queue;
        _options = options;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>The matches being played, oldest first, with their players by side.</summary>
    public async Task<List<StaffMatchDto>> ActiveMatchesAsync(CancellationToken ct = default)
    {
        var matches = await _context.MatchedMatches.AsNoTracking().WithPlayerNames()
            .Where(m => m.Status == MatchedMatchStatus.Active)
            .OrderBy(m => m.Id)
            .ToListAsync(ct);
        return matches.Select(StaffMatchDto.From).ToList();
    }

    /// <summary>The players in the queue, longest queued first.</summary>
    public async Task<List<StaffQueuedPlayerDto>> QueuedAsync(CancellationToken ct = default)
    {
        var queued = await _queue.GetQueuePlayersWithInfo(ct);
        return queued.OrderBy(q => q.JoinedAt)
            .Select(q => new StaffQueuedPlayerDto { UserID = q.UserID, Name = q.ToDisplayName(), JoinedAt = q.JoinedAt, Mmr = q.User.MMR })
            .ToList();
    }

    /// <summary>
    /// Ends the active match with <paramref name="winner"/> the winner: its players' MMR, wins and losses change as a vote-decided
    /// match's do, with no box score, and its result is posted (<see cref="MatchedMatch.DecideByStaff"/>).
    /// </summary>
    public async Task<MatchEnd> DecideAsync(int matchID, MatchedSide winner, CancellationToken ct = default)
    {
        await using (await _context.Database.AcquireLockAsync(QueueService.LockName, _time, ct))
        {
            var match = await Active(matchID, ct);
            if (match is null)
                return await Missing(matchID, ct);
            match.DecideByStaff(winner);
            await QueueService.RecordDecidedAsync(_options, _context, match, ct);
            return new(MatchEndResult.Ended, 0);
        }
    }

    /// <summary>
    /// Calls the active match off. With <paramref name="requeue"/>, its players still in it go back at the front of the queue, in
    /// the order they had (<see cref="MatchRequeue"/>), except those banned from it.
    /// </summary>
    public async Task<MatchEnd> CancelAsync(int matchID, bool requeue, CancellationToken ct = default)
    {
        await using (await _context.Database.AcquireLockAsync(QueueService.LockName, _time, ct))
        {
            var match = await Active(matchID, ct);
            if (match is null)
                return await Missing(matchID, ct);
            var requeued = 0;
            if (requeue)
            {
                var now = _time.GetUtcNow().UtcDateTime;
                var userIDs = match.PlayersStillIn().Select(p => p.UserID).ToList();
                var banned = (await _context.PlayerStrikes.AsNoTracking()
                    .Where(s => userIDs.Contains(s.UserID)).Where(PlayerStrike.InForceAt(now))
                    .Select(s => s.UserID).ToListAsync(ct)).ToHashSet();
                requeued = await MatchRequeue.CancelAndRequeueAsync(_context, match, ct, unannounced: false, excluded: banned);
            }
            else
            {
                match.Cancel();
            }
            await _context.SaveChangesAsync(ct);
            return new(MatchEndResult.Ended, requeued);
        }
    }

    /// <summary>The two users change sides in the match, which must be active (<see cref="MatchedMatch.SwapPlayers"/>); null for no such match.</summary>
    public async Task<SwapResult?> SwapAsync(int matchID, int userID, int otherUserID, CancellationToken ct = default)
    {
        await using (await _context.Database.AcquireLockAsync(QueueService.LockName, _time, ct))
        {
            var match = await _context.MatchedMatches.WithPlayerNames().FirstOrDefaultAsync(m => m.Id == matchID, ct);
            if (match is null)
                return null;
            var result = match.SwapPlayers(userID, otherUserID);
            if (result is SwapResult.Swapped)
                await _context.SaveChangesAsync(ct);
            return result;
        }
    }

    /// <summary>
    /// The user joins the queue on staff's say, by the rules of joining (<see cref="QueuedPlayer.Join"/>: a gamertag, not in a match,
    /// not queued, not banned). Null for no such user.
    /// </summary>
    public async Task<QueueJoinResult?> AddToQueueAsync(int userID, CancellationToken ct = default)
    {
        await using (await _context.Database.AcquireLockAsync(QueueService.LockName, _time, ct))
        {
            if (await _queue.PlayerState(userID, ct) is not { } player)
                return null;
            var join = QueuedPlayer.Join(player.UserId, player.HasGamertag, player.InMatch, player.InQueue, _time.GetUtcNow().UtcDateTime, banned: player.Ban is not null);
            if (join.Spot is null)
                return join.Result;
            return await _queue.AddPlayerToQueue(join.Spot, ct) ? QueueJoinResult.Joined : QueueJoinResult.AlreadyInQueue;
        }
    }

    /// <summary>The user's spot is taken off the queue; false when they were not in it.</summary>
    public async Task<bool> RemoveFromQueueAsync(int userID, CancellationToken ct = default)
    {
        await using (await _context.Database.AcquireLockAsync(QueueService.LockName, _time, ct))
            return await _queue.RemovePlayerToQueue(userID, ct);
    }

    /// <summary>Every spot is taken off the queue; how many there were.</summary>
    public async Task<int> ClearQueueAsync(CancellationToken ct = default)
    {
        await using (await _context.Database.AcquireLockAsync(QueueService.LockName, _time, ct))
        {
            var spots = await _context.QueuedPlayer.ToListAsync(ct);
            foreach (var spot in spots)
                spot.Leave();
            _context.QueuedPlayer.RemoveRange(spots);
            await _context.SaveChangesAsync(ct);
            return spots.Count;
        }
    }

    /// <summary>The queue's match being played with this ID, its players loaded with their names; null for none.</summary>
    private Task<MatchedMatch?> Active(int matchID, CancellationToken ct)
        => _context.MatchedMatches.WithPlayerNames().FirstOrDefaultAsync(m => m.Id == matchID && m.Status == MatchedMatchStatus.Active, ct);

    private async Task<MatchEnd> Missing(int matchID, CancellationToken ct)
        => new(await _context.MatchedMatches.AnyAsync(m => m.Id == matchID, ct) ? MatchEndResult.NotActive : MatchEndResult.NoSuchMatch, 0);
}

/// <summary>How ending a match went (<see cref="LateLeagueStaffService.DecideAsync"/>, <see cref="LateLeagueStaffService.CancelAsync"/>);
/// <c>Requeued</c> is how many players went back in the queue.</summary>
public sealed record MatchEnd(MatchEndResult Result, int Requeued);

/// <summary>Whether a match was ended, or why not.</summary>
public enum MatchEndResult
{
    Ended,
    NoSuchMatch,
    /// <summary>It is over already.</summary>
    NotActive,
}

/// <summary>A match being played, for staff: its sides.</summary>
public sealed class StaffMatchDto
{
    public required int MatchID { get; init; }
    public required DateTime StartedAt { get; init; }
    public required List<StaffMatchPlayerDto> Home { get; init; }
    public required List<StaffMatchPlayerDto> Away { get; init; }

    internal static StaffMatchDto From(MatchedMatch match) => new()
    {
        MatchID = match.Id,
        StartedAt = match.StartedAt,
        Home = match.HomeTeam.Players.OrderBy(p => p.Id).Select(StaffMatchPlayerDto.From).ToList(),
        Away = match.AwayTeam.Players.OrderBy(p => p.Id).Select(StaffMatchPlayerDto.From).ToList(),
    };

    /// <summary>The match as one line: "#12: A, B vs C, D" (its players still in it), for a command's choices.</summary>
    public string Summarize() => $"#{MatchID}: {string.Join(", ", Home.Where(p => !p.Kicked).Select(p => p.Name ?? $"User {p.UserID}"))} vs {string.Join(", ", Away.Where(p => !p.Kicked).Select(p => p.Name ?? $"User {p.UserID}"))}";
}

/// <summary>A player of a match being played.</summary>
public sealed class StaffMatchPlayerDto
{
    public required int UserID { get; init; }
    /// <summary>The name the site shows for them; null when they have none.</summary>
    public required string? Name { get; init; }
    public required int Mmr { get; init; }
    /// <summary>Voted out of the match.</summary>
    public required bool Kicked { get; init; }

    internal static StaffMatchPlayerDto From(MatchedPlayer player) => new() { UserID = player.UserID, Name = player.ToDisplayName(), Mmr = player.User.MMR, Kicked = player.Kicked };
}

/// <summary>A player in the queue, for staff.</summary>
public sealed class StaffQueuedPlayerDto
{
    public required int UserID { get; init; }
    public required string? Name { get; init; }
    public required DateTime JoinedAt { get; init; }
    public required int Mmr { get; init; }
}
