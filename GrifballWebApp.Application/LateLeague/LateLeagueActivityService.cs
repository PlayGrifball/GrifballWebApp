using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Scheduler;
using GrifballWebApp.Domain.LateLeague;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.LateLeague;

/// <summary>A night of Late League (<see cref="ScheduleService.NightOf"/>): how many matches it played and how many players played them.</summary>
public class LateLeagueNightDto
{
    public DateOnly Date { get; set; }
    public int Matches { get; set; }
    public int Players { get; set; }
}

/// <summary>How busy Late League has been, night by night.</summary>
public class LateLeagueActivityService
{
    /// <summary>The most nights back asked for.</summary>
    public const int MaxDays = 366;

    private readonly IApplicationDbContext _context;
    private readonly TimeProvider _time;

    public LateLeagueActivityService(IApplicationDbContext context, TimeProvider? time = null)
    {
        _context = context;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>
    /// The nights of the last <paramref name="days"/> (1 to <see cref="MaxDays"/>) Late League played a match on (one not
    /// canceled), oldest first: how many matches, and how many players were in them (not voted out).
    /// </summary>
    public async Task<List<LateLeagueNightDto>> GetAsync(int days, CancellationToken ct = default)
    {
        var since = _time.GetUtcNow().UtcDateTime.AddDays(-Math.Clamp(days, 1, MaxDays));
        var played = _context.MatchedMatches.AsNoTracking().Where(m => m.StartedAt >= since && m.Status != MatchedMatchStatus.Canceled);
        var matches = await played.Select(m => new { m.Id, m.StartedAt }).ToListAsync(ct);
        // Each side's players still in the match, a query a side
        var home = await played.SelectMany(m => m.HomeTeam.Players.Where(p => !p.Kicked), (m, p) => new { m.Id, p.UserID }).ToListAsync(ct);
        var away = await played.SelectMany(m => m.AwayTeam.Players.Where(p => !p.Kicked), (m, p) => new { m.Id, p.UserID }).ToListAsync(ct);
        var players = home.Concat(away).ToLookup(p => p.Id, p => p.UserID);
        return matches
            .GroupBy(m => ScheduleService.NightOf(m.StartedAt))
            .OrderBy(g => g.Key)
            .Select(g => new LateLeagueNightDto { Date = g.Key, Matches = g.Count(), Players = g.SelectMany(m => players[m.Id]).Distinct().Count() })
            .ToList();
    }
}
