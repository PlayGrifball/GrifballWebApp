using GrifballWebApp.Application.Database;
using GrifballWebApp.Domain.LateLeague;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.Matchmaking;

/// <summary>Cancels a match nobody could see, and puts its players back in the queue.</summary>
public static class MatchRequeue
{
    /// <summary>
    /// The match canceled, and its players put back at the front of the queue, in the order they had in it. Their join
    /// times went with their queue rows, but they were the longest queued (CreateMatches takes those, dealing them out
    /// home, away, home...), so they go back just ahead of everyone queued now. Not saved; returns how many went back.
    /// <paramref name="unannounced"/>: the match could not be announced (staff cancel an announced one). Players with a ban in force
    /// (at <paramref name="time"/>'s now) may not queue, so every caller leaves them out.
    /// </summary>
    public static async Task<int> CancelAndRequeueAsync(IApplicationDbContext context, MatchedMatch match, CancellationToken ct,
        bool unannounced = true, TimeProvider? time = null)
    {
        // Its cancellation (LateLeagueMatchCanceled's post, queued as it saves) says when it was never announced
        match.Cancel(unannounced);

        var home = match.HomeTeam.Players.OrderBy(x => x.Id).ToList();
        var away = match.AwayTeam.Players.OrderBy(x => x.Id).ToList();
        var stillIn = match.PlayersStillIn().ToHashSet();
        var now = (time ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        var stillInIDs = stillIn.Select(p => p.UserID).ToList();
        var banned = (await context.PlayerStrikes.AsNoTracking()
            .Where(s => stillInIDs.Contains(s.UserID)).Where(PlayerStrike.InForceAt(now))
            .Select(s => s.UserID).ToListAsync(ct)).ToHashSet();
        var inQueueOrder = Enumerable.Range(0, Math.Max(home.Count, away.Count))
            .SelectMany(i => new[] { home.ElementAtOrDefault(i), away.ElementAtOrDefault(i) })
            .Where(x => x is not null && stillIn.Contains(x) && banned.Contains(x.UserID) is false)
            .Select(x => x!.UserID)
            .Distinct()
            .ToList();

        var requeue = QueuedPlayer.PutBackAtFront(inQueueOrder, match.StartedAt, await context.QueuedPlayer.ToListAsync(ct));
        context.QueuedPlayer.AddRange(requeue);
        return requeue.Count;
    }
}
