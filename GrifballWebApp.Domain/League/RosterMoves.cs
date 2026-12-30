namespace GrifballWebApp.Domain.League;

/// <summary>How a player joined a team's roster (<see cref="TeamPlayer.JoinedBy"/>). Saved as its number.</summary>
public enum RosterJoin
{
    /// <summary>By the season's draft: a pick, or a captain the draft made the team for.</summary>
    Drafted = 1,
    /// <summary>Traded from another team of the season.</summary>
    Traded = 2,
    /// <summary>Put on it by a commissioner or sysadmin, after the draft.</summary>
    AddedByStaff = 3,
    /// <summary>Picked on the draft board after leaving a team of the season: on this one since the pick, not from the season's
    /// start as <see cref="Drafted"/> is, for their games until then were another team's.</summary>
    DraftedAfterLeaving = 4,
}

/// <summary>Why a player left a team's roster (<see cref="FormerTeamPlayer.LeftBecause"/>). Saved as its number.</summary>
public enum RosterLeave
{
    /// <summary>Traded to another team of the season.</summary>
    Traded = 1,
    /// <summary>The player quit before the season ended.</summary>
    QuitSeasonEarly = 2,
    Banned = 3,
    /// <summary>Taken off by a commissioner or sysadmin, for any other reason.</summary>
    RemovedByStaff = 4,
}
