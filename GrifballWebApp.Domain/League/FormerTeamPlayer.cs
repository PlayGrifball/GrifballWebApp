using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Domain.League;

/// <summary>
/// A time a player was on a team's roster, now over: part of its <see cref="Team"/>, which makes it when the player leaves
/// (<see cref="Team.Leave"/>). The current roster is <see cref="TeamPlayer"/>, so nothing that reads who is on a team now has
/// to leave these out. A player who came back and left again has one for each time.
/// </summary>
[AggregatePart(typeof(Team))]
public class FormerTeamPlayer : AuditableEntity
{
    /// <summary>For EF. A player's time on a team ends through the team.</summary>
    private FormerTeamPlayer() { }

    /// <summary><paramref name="player"/>'s time on <paramref name="team"/>, over at <paramref name="leftAt"/>.</summary>
    internal static FormerTeamPlayer Of(Team team, TeamPlayer player, RosterLeave why, DateTime leftAt) => new()
    {
        Team = team,
        TeamID = team.TeamID,
        UserID = player.UserID,
        JoinedAt = player.JoinedAt,
        JoinedBy = player.JoinedBy,
        DraftRound = player.DraftRound,
        DraftPick = player.DraftPick,
        WinningBid = player.WinningBid,
        LeftAt = leftAt,
        LeftBecause = why,
    };

    // The key is internal: the database makes it
    public int FormerTeamPlayerID { get; internal set; }
    public int TeamID { get; private set; }
    public Team Team { get; private set; } = null!;
    public int UserID { get; private set; }
    public User User { get; private set; } = null!;
    /// <inheritdoc cref="TeamPlayer.JoinedAt"/>
    public DateTime? JoinedAt { get; private set; }
    /// <inheritdoc cref="TeamPlayer.JoinedBy"/>
    public RosterJoin? JoinedBy { get; private set; }
    /// <inheritdoc cref="TeamPlayer.DraftRound"/>
    public int? DraftRound { get; private set; }
    /// <inheritdoc cref="TeamPlayer.DraftPick"/>
    public int? DraftPick { get; private set; }
    /// <inheritdoc cref="TeamPlayer.WinningBid"/>
    public int? WinningBid { get; private set; }
    /// <summary>When the player left the team (UTC).</summary>
    public DateTime LeftAt { get; private set; }
    public RosterLeave LeftBecause { get; private set; }

    /// <summary>A user merge: the time was <paramref name="userID"/>'s.</summary>
    internal void ReassignUser(int userID) => UserID = userID;
}
