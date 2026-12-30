using GrifballWebApp.Application.Database;
using GrifballWebApp.Domain.League;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.Teams;

/// <summary>
/// When a season's draft is over (<see cref="DraftIsOverAsync"/>, the one rule): until then its teams are changed on the draft board
/// (<see cref="TeamService"/>, which keeps no history), from then on by staff on the team's page, in Discord and by the agents' tools
/// (<see cref="RosterService"/>, which does), and by trades. The board closes the moment the others open, so one of them can always
/// change a roster.
/// </summary>
public static class RosterRules
{
    /// <summary>
    /// Whether the season's draft is over at <paramref name="now"/> (<see cref="Season.DraftOverAt"/>), or a roster change has been made:
    /// a player staff added, a trade, or one who has left a team. Those aren't the draft board's to take back, so the draft stays over
    /// whoever signs up or leaves later, and when the season's start is moved or its only game undone. Staff unlock the captains to
    /// reopen it, before any of that, and only while the season hasn't started and no game is reported.
    /// </summary>
    public static async Task<bool> DraftIsOverAsync(IApplicationDbContext context, int seasonID, DateTime now, CancellationToken ct = default)
        => await context.Seasons.Where(s => s.SeasonID == seasonID).Where(Season.DraftOverAt(now)).AnyAsync(ct) || await ChangedAsync(context, seasonID, ct);

    /// <summary>Whether staff may change the season's rosters at <paramref name="now"/>: when its draft is over; never those of the archive, its sheets'.</summary>
    public static async Task<bool> StaffMayChangeAsync(IApplicationDbContext context, int seasonID, DateTime now, CancellationToken ct = default)
        => await context.Seasons.AnyAsync(s => s.SeasonID == seasonID && s.HistoricalSourceID == null, ct) && await DraftIsOverAsync(context, seasonID, now, ct);

    /// <summary>A player of the season was added by staff, traded, or has left a team.</summary>
    private static Task<bool> ChangedAsync(IApplicationDbContext context, int seasonID, CancellationToken ct)
        => context.Teams.AnyAsync(t => t.SeasonID == seasonID
            && (t.FormerPlayers.Any() || t.TeamPlayers.Any(p => p.JoinedBy == RosterJoin.AddedByStaff || p.JoinedBy == RosterJoin.Traded)), ct);
}
