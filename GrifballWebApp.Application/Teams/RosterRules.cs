using System.Linq.Expressions;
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
    /// How the season's draft stands at <paramref name="now"/>, worked out once. A season from the archive has no draft to run: its rosters
    /// are its sheets' (<see cref="DraftEnd.Archive"/>). Over for good once a game is reported or a roster was changed (staff added a player, a trade,
    /// someone left a team): those aren't the draft board's to take back, so it stays over whoever signs up or leaves later
    /// (<see cref="DraftEnd.ForGood"/>). Over by <see cref="Season.DraftOverAt"/> alone, staff unlock the captains to reopen it
    /// (<see cref="DraftEnd.Reopenable"/>); a late signup doesn't turn it back on (<see cref="Season.DraftEndedAt"/>). The season's start doesn't end it.
    /// </summary>
    public static async Task<DraftEnd> DraftEndAsync(IApplicationDbContext context, int seasonID, DateTime now, CancellationToken ct = default)
    {
        var season = context.Seasons.Where(s => s.SeasonID == seasonID);
        if (await season.AnyAsync(s => s.HistoricalSourceID != null, ct))
            return DraftEnd.Archive;
        if (await season.AnyAsync(s => s.SeasonMatches.Any(m => m.SeriesGames.Count > 0), ct) || await season.Where(Changed).AnyAsync(ct))
            return DraftEnd.ForGood;
        return await season.Where(Season.DraftOverAt(now)).AnyAsync(ct) ? DraftEnd.Reopenable : DraftEnd.Running;
    }

    /// <summary>Whether the season's draft is over at <paramref name="now"/> (<see cref="DraftEndAsync"/>): the draft board changes no team.</summary>
    public static async Task<bool> DraftIsOverAsync(IApplicationDbContext context, int seasonID, DateTime now, CancellationToken ct = default)
        => await DraftEndAsync(context, seasonID, now, ct) is not DraftEnd.Running;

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

    /// <summary>
    /// Those of <paramref name="seasonIDs"/> whose draft is over (<see cref="DraftIsOverAsync"/>), those of the archive too, in one query:
    /// what a bid draft asks before and between its bids.
    /// </summary>
    public static Task<List<int>> OfThoseOverAsync(IApplicationDbContext context, IQueryable<int> seasonIDs, DateTime now, CancellationToken ct = default)
    {
        var seasons = context.Seasons.Where(s => seasonIDs.Contains(s.SeasonID));
        return DraftIsOver(seasons, now).Union(seasons.Where(s => s.HistoricalSourceID != null).Select(s => s.SeasonID)).ToListAsync(ct);
    }

    /// <summary>
    /// Those of <paramref name="seasons"/> whose draft is over, in one query: <see cref="DraftEndAsync"/>'s answer for several at once. None
    /// of them from the archive, whose draft is over too: the callers leave those out, or add them.
    /// </summary>
    private static IQueryable<int> DraftIsOver(IQueryable<Season> seasons, DateTime now)
        => seasons.Where(Season.DraftOverAt(now)).Select(s => s.SeasonID).Union(seasons.Where(Changed).Select(s => s.SeasonID));

    /// <summary>A player of the season was added by staff, traded, or has left a team.</summary>
    private static readonly Expression<Func<Season, bool>> Changed = s => s.Teams.Any(t =>
        t.FormerPlayers.Count > 0 || t.TeamPlayers.Any(p => p.JoinedBy == RosterJoin.AddedByStaff || p.JoinedBy == RosterJoin.Traded));
}
