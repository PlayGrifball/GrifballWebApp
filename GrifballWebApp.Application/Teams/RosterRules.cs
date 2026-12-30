using GrifballWebApp.Application.Database;
using GrifballWebApp.Domain.League;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.Teams;

/// <summary>
/// Where a season's rosters are changed: on the draft board until its first game is reported (<see cref="TeamService"/>, which
/// keeps no history), and by staff on the team's page, in Discord and by the agents' tools (<see cref="RosterService"/>, which
/// does) from the season's start or that first game, whichever is first. So one of them can always change a roster.
/// </summary>
public static class RosterRules
{
    /// <summary>A game of the season is reported: its draft is over.</summary>
    public static Task<bool> GamesHaveBegunAsync(IApplicationDbContext context, int seasonID, CancellationToken ct = default)
        => context.SeasonMatches.AnyAsync(m => m.SeasonID == seasonID && m.SeriesGames.Any(), ct);

    /// <summary>Whether staff may change the season's rosters at <paramref name="now"/>: never those of the archive, its sheets'.</summary>
    public static async Task<bool> StaffMayChangeAsync(IApplicationDbContext context, int seasonID, DateTime now, CancellationToken ct = default)
    {
        var start = await context.Seasons.Where(s => s.SeasonID == seasonID && s.HistoricalSourceID == null).Select(s => (DateTime?)s.SeasonStart).FirstOrDefaultAsync(ct);
        return start is DateTime starts && (starts <= now || await GamesHaveBegunAsync(context, seasonID, ct));
    }
}
