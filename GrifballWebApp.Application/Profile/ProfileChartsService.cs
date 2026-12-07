using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Scheduler;
using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.Profile;

/// <summary>A night a player played Halo matches on (<see cref="ScheduleService.NightOf"/>), and how many.</summary>
public class ActivityDayDto
{
    public DateOnly Date { get; set; }
    public int Games { get; set; }
}

/// <summary>What moved a player's Late League MMR.</summary>
public enum MmrChangeKind
{
    /// <summary>A Late League game, won or lost.</summary>
    Game = 1,
    /// <summary>A staff adjustment.</summary>
    Adjustment = 2,
    /// <summary>The game going on low priority forfeits: a loss.</summary>
    LowPriority = 3,
    /// <summary>A merge of two accounts, which weighs their MMR by their games.</summary>
    Merge = 4,
}

/// <summary>A player's Late League MMR after a game or an adjustment.</summary>
public class MmrPointDto
{
    public DateTime At { get; set; }
    /// <summary>The MMR after the change.</summary>
    public int Mmr { get; set; }
    /// <summary>How much it moved: up positive, down negative.</summary>
    public int Change { get; set; }
    public MmrChangeKind Kind { get; set; }
}

/// <summary>A player's Late League MMR over time: where it started, each change in order, and where it is now.</summary>
public class MmrHistoryDto
{
    /// <summary>The MMR before the first change kept (the current MMR when there is none).</summary>
    public int Start { get; set; }
    public int Current { get; set; }
    public List<MmrPointDto> Points { get; set; } = [];
}

/// <summary>What a profile's charts draw beyond its stats: the nights a player played on, and their MMR over time.</summary>
public class ProfileChartsService
{
    private readonly IApplicationDbContext _context;

    public ProfileChartsService(IApplicationDbContext context)
    {
        _context = context;
    }

    /// <summary>
    /// The nights the user played Halo Infinite matches on (their Xbox account's, kept in the app), oldest first, with how
    /// many. None for a user without an Xbox account; null for no such user.
    /// </summary>
    public async Task<List<ActivityDayDto>?> GetActivityAsync(int userID, CancellationToken ct = default)
    {
        var user = await _context.Users.AsNoTracking()
            .Where(u => u.Id == userID)
            .Select(u => new { u.XboxUserID })
            .FirstOrDefaultAsync(ct);
        if (user is null)
            return null;
        if (user.XboxUserID is not { } xboxUserID)
            return [];

        var starts = await _context.HaloMatchParticipants
            .AsNoTracking()
            .Where(p => p.XboxUserID == xboxUserID && p.MatchTeam.Match.StartTime != null)
            .Select(p => new { p.MatchID, Start = p.MatchTeam.Match.StartTime!.Value })
            .Distinct()
            .ToListAsync(ct);
        return starts
            .GroupBy(s => ScheduleService.NightOf(s.Start))
            .OrderBy(g => g.Key)
            .Select(g => new ActivityDayDto { Date = g.Key, Games = g.Count() })
            .ToList();
    }

    /// <summary>
    /// The user's Late League MMR over time: each decided game's change and each staff adjustment, in order, worked back
    /// from the MMR they have now, and from the before and after kept with each adjustment, low-priority forfeit and merge.
    /// Null for no such user.
    /// </summary>
    /// <remarks>
    /// What isn't kept can't be drawn: a game from before changes were kept, a low-priority forfeit or a merge from before
    /// those were (<see cref="MmrChange"/>). Anchoring at each adjustment, forfeit and merge keeps such a gap to the stretch it
    /// is in. A game is placed when it started (when it was decided isn't kept), so a change made while it was played can come
    /// out after it.
    /// </remarks>
    public async Task<MmrHistoryDto?> GetMmrHistoryAsync(int userID, CancellationToken ct = default)
    {
        var current = await _context.Users.AsNoTracking()
            .Where(u => u.Id == userID)
            .Select(u => (int?)u.MMR)
            .FirstOrDefaultAsync(ct);
        if (current is null)
            return null;

        var home = _context.MatchedMatches.AsNoTracking()
            .SelectMany(m => m.HomeTeam.Players.Where(p => p.UserID == userID && !p.Kicked && p.MmrChange != null),
                (m, p) => new { m.StartedAt, Change = p.MmrChange!.Value });
        var away = _context.MatchedMatches.AsNoTracking()
            .SelectMany(m => m.AwayTeam.Players.Where(p => p.UserID == userID && !p.Kicked && p.MmrChange != null),
                (m, p) => new { m.StartedAt, Change = p.MmrChange!.Value });
        var games = (await home.ToListAsync(ct)).Concat(await away.ToListAsync(ct))
            .Select(g => (At: g.StartedAt, Change: g.Change, Kind: MmrChangeKind.Game, Before: (int?)null, After: (int?)null));
        // An adjustment's change is what it did (MMR never goes below 0), not what was asked for
        var adjustments = (await _context.MmrAdjustments.AsNoTracking()
                .Where(a => a.UserID == userID)
                .Select(a => new { a.At, a.MmrBefore, a.MmrAfter })
                .ToListAsync(ct))
            .Select(a => (a.At, Change: a.MmrAfter - a.MmrBefore, Kind: MmrChangeKind.Adjustment, Before: (int?)a.MmrBefore, After: (int?)a.MmrAfter));

        // Low-priority forfeits and merges, kept since they were (#599): their own before and after too
        var others = (await _context.MmrChanges.AsNoTracking()
                .Where(c => c.UserID == userID)
                .Select(c => new { c.CreatedAt, c.Reason, c.MmrBefore, c.MmrAfter })
                .ToListAsync(ct))
            .Select(c => (At: c.CreatedAt, Change: c.MmrAfter - c.MmrBefore, Kind: c.Reason == MmrChangeReason.Merge ? MmrChangeKind.Merge : MmrChangeKind.LowPriority,
                Before: (int?)c.MmrBefore, After: (int?)c.MmrAfter));

        var changes = games.Concat(adjustments).Concat(others).OrderBy(c => c.At).ThenBy(c => c.Kind).ToList();
        var points = new MmrPointDto[changes.Count];
        var mmr = current.Value;
        for (var i = changes.Count - 1; i >= 0; i--)
        {
            var change = changes[i];
            // An adjustment says what the MMR was on either side of it: the walk back starts again from there
            points[i] = new MmrPointDto { At = change.At, Mmr = change.After ?? mmr, Change = change.Change, Kind = change.Kind };
            mmr = change.Before ?? mmr - change.Change;
        }
        return new MmrHistoryDto { Start = mmr, Current = current.Value, Points = [.. points] };
    }
}
