using GrifballWebApp.Application.Database;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.Seasons;

/// <summary>A season's size, for the chart of the league through the years.</summary>
public class SeasonSizeDto
{
    public int SeasonID { get; set; }
    public required string SeasonName { get; set; }
    public DateTime Start { get; set; }
    public required string LeagueName { get; set; }
    /// <summary>The Halo game it was played on; null when it isn't known.</summary>
    public string? GameVersionName { get; set; }
    public int Teams { get; set; }
    /// <summary>The players it had: on its rosters, or with its stats, whichever counts more (an archive season may have
    /// one and not the other).</summary>
    public int Players { get; set; }
}

/// <summary>When a season's players signed up, to set a season's signups against.</summary>
public class SeasonSignupTimesDto
{
    public int SeasonID { get; set; }
    public required string SeasonName { get; set; }
    /// <summary>When each signup was made, oldest first.</summary>
    public List<DateTime> Timestamps { get; set; } = [];
}

/// <summary>
/// Seasons as the charts compare them: every season the viewer may see with how many teams and players it had (Grifball
/// through the years), and the season before a season, of its league, with when its players signed up.
/// </summary>
public class SeasonHistoryService
{
    private readonly IApplicationDbContext _context;
    private readonly SeasonVisibility _visibility;

    public SeasonHistoryService(IApplicationDbContext context, SeasonVisibility visibility)
    {
        _context = context;
        _visibility = visibility;
    }

    /// <summary>The seasons <paramref name="viewer"/> may see, oldest first, each with its teams and players.</summary>
    public async Task<List<SeasonSizeDto>> GetAsync(SeasonViewer viewer, CancellationToken ct = default)
    {
        var seasons = await _visibility.Visible(viewer)
            .OrderBy(s => s.SeasonStart).ThenBy(s => s.SeasonID)
            .Select(s => new
            {
                s.SeasonID,
                s.SeasonName,
                s.SeasonStart,
                s.League.LeagueName,
                GameVersionName = s.GameVersion != null ? s.GameVersion.GameVersionName : null,
                Teams = s.Teams.Count,
                Rostered = s.Teams.SelectMany(t => t.TeamPlayers).Select(p => p.UserID).Distinct().Count(),
            })
            .ToListAsync(ct);
        // A season's stored stat rows: an archive season may have them for players its rosters don't name
        var withStats = await _context.PlayerSeasonStats.AsNoTracking()
            .GroupBy(p => p.SeasonID)
            .Select(g => new { SeasonID = g.Key, Players = g.Select(p => p.UserID).Distinct().Count() })
            .ToDictionaryAsync(g => g.SeasonID, g => g.Players, ct);
        return seasons.Select(s => new SeasonSizeDto
        {
            SeasonID = s.SeasonID,
            SeasonName = s.SeasonName,
            Start = s.SeasonStart,
            LeagueName = s.LeagueName,
            GameVersionName = s.GameVersionName,
            Teams = s.Teams,
            Players = Math.Max(s.Rostered, withStats.GetValueOrDefault(s.SeasonID)),
        }).ToList();
    }

    /// <summary>
    /// The season of the same league that started last before <paramref name="seasonID"/> and had signups, with when they were
    /// made; null when there is none the viewer may see (or no such season).
    /// </summary>
    public async Task<SeasonSignupTimesDto?> GetPreviousSignupsAsync(int seasonID, SeasonViewer viewer, CancellationToken ct = default)
    {
        var season = await _visibility.Visible(viewer)
            .Where(s => s.SeasonID == seasonID)
            .Select(s => new { s.LeagueID, s.SeasonStart })
            .FirstOrDefaultAsync(ct);
        if (season is null)
            return null;
        var previous = await _visibility.Visible(viewer)
            .Where(s => s.LeagueID == season.LeagueID && s.SeasonStart < season.SeasonStart && s.SeasonSignups.Any())
            .OrderByDescending(s => s.SeasonStart).ThenByDescending(s => s.SeasonID)
            .Select(s => new { s.SeasonID, s.SeasonName })
            .FirstOrDefaultAsync(ct);
        if (previous is null)
            return null;
        var timestamps = await _context.SeasonSignups.AsNoTracking()
            .Where(s => s.SeasonID == previous.SeasonID)
            .OrderBy(s => s.Timestamp)
            .Select(s => s.Timestamp)
            .ToListAsync(ct);
        return new SeasonSignupTimesDto { SeasonID = previous.SeasonID, SeasonName = previous.SeasonName, Timestamps = timestamps };
    }
}
