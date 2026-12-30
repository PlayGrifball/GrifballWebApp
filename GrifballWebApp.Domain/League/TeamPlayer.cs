using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
#nullable disable

namespace GrifballWebApp.Domain.League;

/// <summary>A player on a team's roster: part of its <see cref="Team"/>, which makes and changes it (the draft,
/// the import's roster, a merge). Read through TeamQueries.Rosters.</summary>
[AggregatePart(typeof(Team))]
public class TeamPlayer : AuditableEntity
{
    /// <summary>For EF. A player is put on a roster through its team.</summary>
    private TeamPlayer() { }

    /// <summary><paramref name="userID"/> on <paramref name="team"/>'s roster, which may be new (not saved yet).</summary>
    internal static TeamPlayer On(Team team, int userID, int? draftRound = null, int? draftCaptainOrder = null, int? winningBid = null) => new()
    {
        Team = team,
        TeamID = team.TeamID,
        UserID = userID,
        DraftRound = draftRound,
        DraftCaptainOrder = draftCaptainOrder,
        WinningBid = winningBid,
    };

    /// <summary>A roster row of saved rows by their keys, or of entities not saved yet (the navigations): for tests, which
    /// seed rosters as the draft or the archive left them.</summary>
    internal static TeamPlayer Seed(int teamID = 0, int userID = 0, Team team = null, User user = null, int? draftCaptainOrder = null,
        int? draftRound = null, int? draftPick = null) => new()
    {
        TeamID = team is { TeamID: not 0 } ? team.TeamID : teamID,
        Team = team,
        UserID = user is { Id: not 0 } ? user.Id : userID,
        User = user,
        DraftCaptainOrder = draftCaptainOrder,
        DraftRound = draftRound,
        DraftPick = draftPick,
    };

    // The key is internal: the database makes it
    public int TeamPlayerID { get; internal set; }
    public int TeamID { get; private set; }
    public Team Team { get; private set; }
    public int UserID { get; private set; }
    public User User { get; private set; }
    /// <summary>The team this player captains (its own, <see cref="Team.SetCaptain"/>); null: not a captain.</summary>
    public Team CaptainTeam { get; private set; }
    /// <summary>Where the player's team is among the season's captains (<see cref="Team.OrderCaptain"/>), for a captain.</summary>
    public int? DraftCaptainOrder { get; private set; }
    /// <summary>The draft round the player was picked in (<see cref="Team.Draft(int, DateTime?)"/>); null: not drafted (a captain, an import).</summary>
    public int? DraftRound { get; private set; }
    /// <summary>The pick's number in the whole draft, as an archived draft's board gives it (<see cref="Team.RecordArchivedDraft"/>);
    /// null: none given.</summary>
    public int? DraftPick { get; private set; }
    /// <summary>What the team paid for the player in a bid draft (<see cref="BidDraft.Sell"/>); null: not bought.</summary>
    public int? WinningBid { get; private set; }

    /// <summary>When the player joined the team (UTC); null: not known (the archive's rosters, and those from before it was kept).</summary>
    public DateTime? JoinedAt { get; private set; }
    /// <summary>How the player joined the team; null: not known, as <see cref="JoinedAt"/>.</summary>
    public RosterJoin? JoinedBy { get; private set; }

    /// <summary>How the player joined, and when.</summary>
    internal TeamPlayer Joined(RosterJoin? how, DateTime? at)
    {
        JoinedBy = how;
        JoinedAt = at;
        return this;
    }

    /// <summary>The time their games for the team start to count: null, always, unless they joined after the draft.</summary>
    private DateTime? CountsFrom => JoinedBy is RosterJoin.Drafted ? null : JoinedAt;

    /// <summary>The player's games for the team count from before <paramref name="other"/>'s.</summary>
    internal bool JoinedBefore(TeamPlayer other) => other.CountsFrom is { } theirs && (CountsFrom is not { } mine || mine < theirs);

    /// <summary>An archived draft's pick of the player (<see cref="Team.RecordArchivedDraft"/>); nulls: not picked.</summary>
    internal void Picked(int? round, int? pick)
    {
        DraftRound = round;
        DraftPick = pick;
    }

    internal void InRound(int round) => DraftRound = round;

    internal void OrderedAsCaptain(int? order) => DraftCaptainOrder = order;

    /// <summary>The player moves to <paramref name="team"/> (saved), keeping the row (a trade).</summary>
    internal void MoveTo(Team team)
    {
        Team = team;
        TeamID = team.TeamID;
    }

    /// <summary>A user merge: the row is <paramref name="userID"/>'s now.</summary>
    internal void ReassignUser(int userID) => UserID = userID;

    /// <summary>A copy of the row for <paramref name="newTeam"/> (<see cref="Team.Copy"/>): not its captain until the copy says so,
    /// and when they joined the original is not kept.</summary>
    internal TeamPlayer Copy(Team newTeam) => new()
    {
        Team = newTeam,
        User = User,
        UserID = UserID,
        DraftCaptainOrder = DraftCaptainOrder,
        DraftRound = DraftRound,
        DraftPick = DraftPick,
        // Not what was paid: that was another season's money
    };
}
