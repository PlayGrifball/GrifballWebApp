using GrifballWebApp.Application.Database;
using Microsoft.EntityFrameworkCore;
using GrifballWebApp.Application.Queries;

namespace GrifballWebApp.Application.SeasonMatchPage;

/// <summary>
/// The Xbox accounts of everyone who was or is on a season match's two teams (players with one), and when: the one way they
/// are read, for the possible matches, a pull, scoring the series, the box score and the match details page. A game's
/// sides are decided by the rosters when it was played (<see cref="At"/>), so a player moved off a team since still counts for it.
/// </summary>
public sealed class SeriesPlayers
{
    private sealed record Time(int TeamID, long XboxUserID, DateTime? From, DateTime? Until)
    {
        public bool Holds(DateTime at) => (From is null || From <= at) && (Until is null || Until > at);
    }

    private readonly int? _homeTeamID;
    private readonly int? _awayTeamID;
    private readonly List<Time> _times;

    private SeriesPlayers(int? homeTeamID, int? awayTeamID, List<Time> times)
    {
        _homeTeamID = homeTeamID;
        _awayTeamID = awayTeamID;
        _times = times;
    }

    /// <summary>No players: a season match whose teams are not decided yet.</summary>
    public static readonly SeriesPlayers None = new(null, null, []);

    /// <summary>The two teams' rosters at <paramref name="time"/> (UTC), a game's start; today's when it isn't known.</summary>
    public SeriesRosters At(DateTime? time) => Rosters(_times.Where(t => time is DateTime at ? t.Holds(at) : t.Until is null));

    /// <summary>Everyone who was on either team at any time of the season.</summary>
    public SeriesRosters Ever => Rosters(_times);

    private SeriesRosters Rosters(IEnumerable<Time> times)
    {
        var byTeam = times.ToLookup(t => t.TeamID, t => t.XboxUserID);
        return new SeriesRosters(On(byTeam, _homeTeamID), On(byTeam, _awayTeamID));
    }

    private static HashSet<long> On(ILookup<int, long> byTeam, int? teamID) => teamID is int id ? byTeam[id].ToHashSet() : [];

    /// <summary>Both teams' players, in one query.</summary>
    public static async Task<SeriesPlayers> LoadAsync(IApplicationDbContext context, int? homeTeamID, int? awayTeamID, CancellationToken ct = default)
    {
        if (homeTeamID is null && awayTeamID is null)
            return None;
        var players = await context.Teams.Memberships()
            .Where(m => m.TeamID == homeTeamID || m.TeamID == awayTeamID)
            .Join(context.Users.Where(u => u.XboxUserID != null), m => m.UserID, u => u.Id,
                (m, u) => new { m.TeamID, XboxUserID = u.XboxUserID!.Value, m.From, m.Until })
            .ToListAsync(ct);
        return new SeriesPlayers(homeTeamID, awayTeamID, players.Select(p => new Time(p.TeamID, p.XboxUserID, p.From, p.Until)).ToList());
    }

    /// <summary>The season match's players; <see cref="None"/> for a match that isn't there.</summary>
    public static async Task<SeriesPlayers> LoadAsync(IApplicationDbContext context, int seasonMatchID, CancellationToken ct = default)
    {
        var teams = await context.SeasonMatches.Where(sm => sm.SeasonMatchID == seasonMatchID)
            .Select(sm => new { sm.HomeTeamID, sm.AwayTeamID })
            .FirstOrDefaultAsync(ct);
        return teams is null ? None : await LoadAsync(context, teams.HomeTeamID, teams.AwayTeamID, ct);
    }
}

/// <summary>The Xbox accounts on a season match's two rosters at one time (<see cref="SeriesPlayers.At"/>).</summary>
public sealed record SeriesRosters(IReadOnlySet<long> Home, IReadOnlySet<long> Away)
{
    /// <summary>How far a team of a game leans to the home roster: its players on the home roster less those on the away one.</summary>
    public int Lean(IEnumerable<long> xboxUserIDs) => xboxUserIDs.Sum(id => (Home.Contains(id) ? 1 : 0) - (Away.Contains(id) ? 1 : 0));
}

/// <summary>
/// Which team of a Waypoint game was the season match's home side and which its away side: the one rule the box score,
/// the match details page and scoring the series decide it by.
/// </summary>
public static class SeriesSides
{
    /// <summary>
    /// A game of two teams: home is the one leaning more to the home roster (<see cref="SeriesRosters.Lean"/>), away the
    /// other. The rosters are those when the game was played, so a player traded since counts for the side they left, and a
    /// ringer on neither roster for neither. Null when that can't decide: not two teams, or both lean alike (nobody rostered, or an even split). What
    /// then is up to the caller: scoring refuses the game, the match page leaves the sides unnamed.
    /// </summary>
    public static (T Home, T Away)? Of<T>(IReadOnlyList<T> teams, Func<T, int> lean)
    {
        if (teams.Count != 2)
            return null;
        var (first, second) = (lean(teams[0]), lean(teams[1]));
        if (first == second)
            return null;
        return first > second ? (teams[0], teams[1]) : (teams[1], teams[0]);
    }
}
