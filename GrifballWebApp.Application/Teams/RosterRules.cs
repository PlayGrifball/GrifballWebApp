using GrifballWebApp.Application.Database;
using GrifballWebApp.Domain.League;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.Teams;

/// <summary>
/// Where a season's teams are changed, by one rule, so that one place always works. The draft board (<see cref="TeamService"/>, which keeps no
/// history) works until the draft is over (<see cref="DraftIsOverAsync"/>). Staff's Change roster (<see cref="RosterService"/>, which does: the
/// team page, /admin roster, the agents' tools) and trades work once the draft is over or the season has started
/// (<see cref="StaffMayChangeAsync"/>). From the start until the first roster change both work, while players are still unpicked; that first change
/// closes the board for good.
/// </summary>
public static class RosterRules
{
    /// <summary>
    /// How the season's draft stands at <paramref name="now"/>, worked out once. A season from the archive has no draft to run: its rosters
    /// are its sheets' (<see cref="DraftEnd.Archive"/>). Over for good once a game is reported or a roster was changed (staff added a player, a trade,
    /// someone left a team): those aren't the draft board's to take back, so it stays over whoever signs up or leaves later
    /// (<see cref="DraftEnd.ForGood"/>). Over by <see cref="Season.DraftOverAt"/> alone, staff unlock the captains to reopen it
    /// (<see cref="DraftEnd.Reopenable"/>), and a late signup turns it back on. The season's start doesn't end it.
    /// </summary>
    public static async Task<DraftEnd> DraftEndAsync(IApplicationDbContext context, int seasonID, DateTime now, CancellationToken ct = default)
    {
        if (await context.Seasons.AnyAsync(s => s.SeasonID == seasonID && s.HistoricalSourceID != null, ct))
            return DraftEnd.Archive;
        if (await context.Seasons.AnyAsync(s => s.SeasonID == seasonID && s.SeasonMatches.Any(m => m.SeriesGames.Count > 0), ct) || await ChangedAsync(context, seasonID, ct))
            return DraftEnd.ForGood;
        return await context.Seasons.Where(s => s.SeasonID == seasonID).Where(Season.DraftOverAt(now)).AnyAsync(ct) ? DraftEnd.Reopenable : DraftEnd.Running;
    }

    /// <summary>Whether the season's draft is over at <paramref name="now"/> (<see cref="DraftEndAsync"/>): the draft board changes no team.</summary>
    public static async Task<bool> DraftIsOverAsync(IApplicationDbContext context, int seasonID, DateTime now, CancellationToken ct = default)
        => await DraftEndAsync(context, seasonID, now, ct) is not DraftEnd.Running;

    /// <summary>
    /// Whether staff may change the season's rosters (and players be traded) at <paramref name="now"/>: the draft is over, or the season has
    /// started. Never those of the archive, its sheets'.
    /// </summary>
    public static async Task<bool> StaffMayChangeAsync(IApplicationDbContext context, int seasonID, DateTime now, CancellationToken ct = default)
        => await context.Seasons.AnyAsync(s => s.SeasonID == seasonID && s.HistoricalSourceID == null, ct)
            && (await context.Seasons.Where(s => s.SeasonID == seasonID).Where(Season.StartedAt(now)).AnyAsync(ct) || await DraftIsOverAsync(context, seasonID, now, ct));

    /// <summary>A player of the season was added by staff, traded, or has left a team.</summary>
    private static Task<bool> ChangedAsync(IApplicationDbContext context, int seasonID, CancellationToken ct)
        => context.Teams.AnyAsync(t => t.SeasonID == seasonID
            && (t.FormerPlayers.Any() || t.TeamPlayers.Any(p => p.JoinedBy == RosterJoin.AddedByStaff || p.JoinedBy == RosterJoin.Traded)), ct);
}
