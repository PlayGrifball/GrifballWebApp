using GrifballWebApp.Application.Database;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.Seasons;

/// <summary>When a season's players signed up, to set a season's signups against.</summary>
public class SeasonSignupTimesDto
{
    public int SeasonID { get; set; }
    public required string SeasonName { get; set; }
    /// <summary>When each signup was made, oldest first.</summary>
    public List<DateTime> Timestamps { get; set; } = [];
}

/// <summary>A season's past as its charts compare it: the season of its league before it, with when its players signed up.</summary>
public class SeasonHistoryService
{
    private readonly IApplicationDbContext _context;
    private readonly SeasonVisibility _visibility;

    public SeasonHistoryService(IApplicationDbContext context, SeasonVisibility visibility)
    {
        _context = context;
        _visibility = visibility;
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
