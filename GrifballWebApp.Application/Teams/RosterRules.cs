using GrifballWebApp.Application.Database;
using GrifballWebApp.Domain.League;
using Microsoft.EntityFrameworkCore;
using System.Linq.Expressions;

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
    /// captains to reopen it, until a game is reported. The season's start doesn't end it.
    /// </summary>
    public static async Task<bool> DraftIsOverAsync(IApplicationDbContext context, int seasonID, DateTime now, CancellationToken ct = default)
        => await context.Seasons.Where(s => s.SeasonID == seasonID).Where(Season.DraftOverAt(now)).AnyAsync(ct)
            || await context.Teams.Where(t => t.SeasonID == seasonID).AnyAsync(Changed, ct);

    /// <summary>The seasons of <paramref name="seasons"/> whose draft is over (<see cref="DraftIsOverAsync"/>), in one query.</summary>
    public static Task<List<int>> OfThoseOverAsync(IApplicationDbContext context, IQueryable<int> seasons, DateTime now, CancellationToken ct = default)
    {
        var over = context.Seasons.Where(Season.DraftOverAt(now)).Select(s => s.SeasonID);
        var changed = context.Teams.Where(Changed).Select(t => t.SeasonID);
        return seasons.Where(s => over.Contains(s) || changed.Contains(s)).ToListAsync(ct);
    }

    /// <summary>
    /// Whether staff may change the season's rosters (and players be traded) at <paramref name="now"/>: the draft is over, or the season has
    /// started. Never those of the archive, its sheets'.
    /// </summary>
    public static async Task<bool> StaffMayChangeAsync(IApplicationDbContext context, int seasonID, DateTime now, CancellationToken ct = default)
        => await context.Seasons.AnyAsync(s => s.SeasonID == seasonID && s.HistoricalSourceID == null, ct)
            && (await context.Seasons.Where(s => s.SeasonID == seasonID).Where(Season.StartedAt(now)).AnyAsync(ct) || await DraftIsOverAsync(context, seasonID, now, ct));

    /// <summary>A player of the team was added by staff or traded, or has left it.</summary>
    private static readonly Expression<Func<Team, bool>> Changed =
        t => t.FormerPlayers.Any() || t.TeamPlayers.Any(p => p.JoinedBy == RosterJoin.AddedByStaff || p.JoinedBy == RosterJoin.Traded);
}
