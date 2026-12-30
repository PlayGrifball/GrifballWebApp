using System.Linq.Expressions;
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
    /// captains to reopen it, until a game is reported. The season's start doesn't end it.
    /// </summary>
    public static Task<bool> DraftIsOverAsync(IApplicationDbContext context, int seasonID, DateTime now, CancellationToken ct = default)
        => DraftIsOver(context.Seasons.Where(s => s.SeasonID == seasonID), now).AnyAsync(ct);

    /// <summary>
    /// Whether staff may change the season's rosters (and players be traded) at <paramref name="now"/>: the draft is over, or the season has
    /// started. Never those of the archive, its sheets'.
    /// </summary>
    public static Task<bool> StaffMayChangeAsync(IApplicationDbContext context, int seasonID, DateTime now, CancellationToken ct = default)
        => OpenToStaff(context.Seasons.Where(s => s.SeasonID == seasonID), now).AnyAsync(ct);

    /// <summary>Those of <paramref name="seasonIDs"/> whose rosters staff may change (<see cref="StaffMayChangeAsync"/>).</summary>
    public static Task<List<int>> OpenToStaffAsync(IApplicationDbContext context, IReadOnlyCollection<int> seasonIDs, DateTime now, CancellationToken ct = default)
        => OpenToStaff(context.Seasons.Where(s => seasonIDs.Contains(s.SeasonID)), now).ToListAsync(ct);

    private static IQueryable<int> OpenToStaff(IQueryable<Season> seasons, DateTime now)
    {
        var ours = seasons.Where(s => s.HistoricalSourceID == null);
        return ours.Where(Season.StartedAt(now)).Select(s => s.SeasonID).Union(DraftIsOver(ours, now));
    }

    private static IQueryable<int> DraftIsOver(IQueryable<Season> seasons, DateTime now)
        => seasons.Where(Season.DraftOverAt(now)).Select(s => s.SeasonID).Union(seasons.Where(Changed).Select(s => s.SeasonID));

    /// <summary>A player of the season was added by staff, traded, or has left a team.</summary>
    private static readonly Expression<Func<Season, bool>> Changed = s => s.Teams.Any(t =>
        t.FormerPlayers.Count > 0 || t.TeamPlayers.Any(p => p.JoinedBy == RosterJoin.AddedByStaff || p.JoinedBy == RosterJoin.Traded));
}
