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
    /// Whether the season's draft is over at <paramref name="now"/> (<see cref="Season.DraftOverAt"/>), or a roster change has been made:
    /// a player staff added, a trade, or one who has left a team. Those aren't the draft board's to take back, so the draft stays over
    /// whoever signs up or leaves later. Before any of that, a late signup turns it back on (the board drafts them), and staff unlock the
    /// captains to reopen it, until a game is reported. The season's start doesn't end it. A season from the archive has no draft to run:
    /// its rosters are its sheets', so its draft is over.
    /// </summary>
    public static async Task<bool> DraftIsOverAsync(IApplicationDbContext context, int seasonID, DateTime now, CancellationToken ct = default)
        => await context.Seasons.Where(s => s.SeasonID == seasonID).Where(Season.DraftOverAt(now)).AnyAsync(ct) || await DraftStaysOverAsync(context, seasonID, ct);

    /// <summary>
    /// Whether the season's draft is over whatever the captains' lock says: it is from the archive, a game is reported, or a roster was
    /// changed (<see cref="ChangedAsync"/>). Unlocking the captains reopens a draft that is over and isn't this (<see cref="UnlockingReopensAsync"/>).
    /// </summary>
    public static async Task<bool> DraftStaysOverAsync(IApplicationDbContext context, int seasonID, CancellationToken ct = default)
        => await context.Seasons.AnyAsync(s => s.SeasonID == seasonID && (s.HistoricalSourceID != null || s.SeasonMatches.Any(m => m.SeriesGames.Count > 0)), ct)
            || await ChangedAsync(context, seasonID, ct);

    /// <summary>Whether the season's draft is over, and unlocking its captains would reopen it (no game reported, no roster changed, not from the archive).</summary>
    public static async Task<bool> UnlockingReopensAsync(IApplicationDbContext context, int seasonID, DateTime now, CancellationToken ct = default)
        => await DraftIsOverAsync(context, seasonID, now, ct) && !await DraftStaysOverAsync(context, seasonID, ct);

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
