using GrifballWebApp.Domain.League;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.Queries;

/// <summary>
/// How a <see cref="Team"/> and its roster (<see cref="TeamPlayer"/>) are read. The roster is changed only through the
/// team; the readers (the draft board, stats, rosters of a series, the merge's checks) read it untracked through
/// <see cref="Rosters"/>. A team whose roster wasn't loaded finds none of it, so every roster method of the team gets a
/// team loaded through <see cref="WithRoster"/>.
/// </summary>
public static class TeamQueries
{
    /// <summary>The teams with their rosters: all their roster methods need (<see cref="Team.Draft(int, DateTime?)"/>, <see cref="Team.SetCaptain"/>, ...).</summary>
    public static IQueryable<Team> WithRoster(this IQueryable<Team> teams) => teams.Include(t => t.TeamPlayers);

    /// <summary>The teams with their rosters and who left them: for a user merge (<see cref="Team.MergePlayer"/>).</summary>
    public static IQueryable<Team> WithRosterHistory(this IQueryable<Team> teams) => teams.WithRoster().Include(t => t.FormerPlayers).AsSplitQuery();

    /// <summary>Every team's roster rows, to read: <c>context.Teams.Rosters()</c>.</summary>
    public static IQueryable<TeamPlayer> Rosters(this IQueryable<Team> teams) => teams.SelectMany(t => t.TeamPlayers).AsNoTracking();

    /// <summary>
    /// Every time a player was or is on a team, to read: the rosters (<see cref="Rosters"/>) and who left them
    /// (<see cref="Team.FormerPlayers"/>). What a game, a match or a VOD counts for by who was on the team then, not now
    /// (<see cref="TeamMembership.From"/>, <see cref="TeamMembership.Until"/>).
    /// </summary>
    public static IQueryable<TeamMembership> Memberships(this IQueryable<Team> teams) =>
        // The season from the team it starts at, not through each player's team: every game's line asks this, and that would
        // join the teams a second time
        teams.SelectMany(t => t.FormerPlayers, (t, p) => new TeamMembership
        {
            TeamID = t.TeamID,
            SeasonID = t.SeasonID,
            UserID = p.UserID,
            From = p.JoinedBy == RosterJoin.Drafted ? null : p.JoinedAt,
            Until = (DateTime?)p.LeftAt,
        })
        .Concat(teams.SelectMany(t => t.TeamPlayers, (t, p) => new TeamMembership
        {
            TeamID = t.TeamID,
            SeasonID = t.SeasonID,
            UserID = p.UserID,
            From = p.JoinedBy == RosterJoin.Drafted ? null : p.JoinedAt,
            Until = (DateTime?)null,
        }));

    /// <summary>
    /// <paramref name="seasonID"/>'s teams in the order they pick next: the fewest players first, then the captain's draft order. A team
    /// with no captain (removed) has no one to pick for it. The first is on deck.
    /// </summary>
    public static IQueryable<Team> PickOrder(this IQueryable<Team> teams, int seasonID) => teams
        .Where(t => t.SeasonID == seasonID && t.CaptainID != null)
        .OrderBy(t => t.TeamPlayers.Count)
        .ThenBy(t => t.Captain.DraftCaptainOrder);
}

/// <summary>A time a player was, or is, on a team (<see cref="TeamQueries.Memberships"/>).</summary>
public sealed class TeamMembership
{
    public int TeamID { get; init; }
    public int SeasonID { get; init; }
    public int UserID { get; init; }
    /// <summary>What they play from this time on counts for the team. Null: from the start, for a player on it since the
    /// draft, or whose joining isn't known.</summary>
    public DateTime? From { get; init; }
    /// <summary>What they play from this time on no longer does. Null: they are on it now.</summary>
    public DateTime? Until { get; init; }
}
