using GrifballWebApp.Application.Database;
using GrifballWebApp.Domain.League;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.Teams;

/// <summary>
/// Where a season's rosters are changed: on the draft board until its first game is reported (<see cref="TeamService"/>, which
/// keeps no history), and by staff on the team's page, in Discord and by the agents' tools (<see cref="RosterService"/>, which
/// does) from the season's start, that first game or the first change they made, whichever is first: a player they added, or a trade,
/// isn't the draft board's to take back, so it stays open though the season's start is moved later or its only game undone.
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
        return start is DateTime starts && (starts <= now || await GamesHaveBegunAsync(context, seasonID, ct) || await ChangedAsync(context, seasonID, ct));
    }

    /// <summary>A player of the season was added by staff, traded, or has left a team.</summary>
    private static Task<bool> ChangedAsync(IApplicationDbContext context, int seasonID, CancellationToken ct)
        => context.Teams.AnyAsync(t => t.SeasonID == seasonID
            && (t.FormerPlayers.Any() || t.TeamPlayers.Any(p => p.JoinedBy == RosterJoin.AddedByStaff || p.JoinedBy == RosterJoin.Traded)), ct);
}
