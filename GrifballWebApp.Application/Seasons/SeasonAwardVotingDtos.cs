using GrifballWebApp.Domain.League;

namespace GrifballWebApp.Application.Seasons;

/// <summary>An award the players vote on.</summary>
public class AwardBallotDto
{
    public required string Name { get; set; }
    /// <summary>Whether a player or a team can win it.</summary>
    public AwardCandidates Candidates { get; set; }
}

/// <summary>A season's award voting as staff set it up: its awards, where it is and when it closes. Never a count: nobody sees one while voting is open.</summary>
public class AwardVotingDto
{
    public AwardVotingStage Stage { get; set; }
    public DateTime? OpenedAt { get; set; }
    /// <summary>When voting closes by itself (open voting: staff may change it); null before it opens.</summary>
    public DateTime? ClosesAt { get; set; }
    /// <summary>When voting closed: its closing time, or the moment staff closed it early; null while it is open or before it opens.</summary>
    public DateTime? ClosedAt { get; set; }
    /// <summary>Voting is closed and its votes are counted: the winners are drafts. False while the closing time has passed but nobody has counted yet (staff may).</summary>
    public bool IsCounted { get; set; }
    public List<AwardBallotDto> Awards { get; set; } = [];
    /// <summary>The season's final is decided or its end date has passed: voting can be opened and awards published.</summary>
    public bool IsSeasonOver { get; set; }
    /// <summary>The season's end date: voting and publishing unlock then, if the final isn't decided before.</summary>
    public DateTime SeasonEndsAt { get; set; }
    /// <summary>Staff opened closed voting again: a missed award may be added while it is open.</summary>
    public bool IsReopened { get; set; }
    /// <summary>The awards of the vote whose winners are published: reopening asks staff to confirm.</summary>
    public List<string> AnnouncedWinners { get; set; } = [];
    /// <summary>The awards a reopened vote leaves off its ballot: staff gave or changed them by hand, and their choice stands.</summary>
    public List<string> LeftOff { get; set; } = [];
}

/// <summary>Reopening closed voting.</summary>
public class ReopenAwardVotingRequestDto
{
    public DateTime ClosesAt { get; set; }
    /// <summary>Staff know the winners are announced already.</summary>
    public bool ConfirmAnnounced { get; set; }
}

/// <summary>An award to put to the vote.</summary>
public class SetUpAwardVoteRequestDto
{
    public required string Name { get; set; }
    public AwardCandidates Candidates { get; set; }
}

/// <summary>When voting closes, in UTC.</summary>
public class AwardVotingCloseRequestDto
{
    public DateTime ClosesAt { get; set; }
}

/// <summary>A player or a team a voter may choose.</summary>
public class AwardCandidateDto
{
    /// <summary>The player; null for a team.</summary>
    public int? UserID { get; set; }
    /// <summary>The team: a team candidate itself, or a player's.</summary>
    public int? TeamID { get; set; }
    public required string Name { get; set; }
    public string? TeamName { get; set; }
}

/// <summary>An open award as its voter sees it: who they may choose, and who they chose (theirs alone, never anyone else's).</summary>
public class MyAwardBallotDto
{
    public required string Name { get; set; }
    public AwardCandidates Candidates { get; set; }
    public List<AwardCandidateDto> Options { get; set; } = [];
    public int? MyUserID { get; set; }
    public int? MyTeamID { get; set; }
}

/// <summary>A season's voting as one of its viewers sees it: whether it is open, when it closes, whether they may vote, and the awards with their own choices.</summary>
public class MyAwardVotingDto
{
    public AwardVotingStage Stage { get; set; }
    public DateTime? ClosesAt { get; set; }
    /// <summary>They are on a team's roster of the season (captains too): free agents, substitutes and those who only signed up are not.</summary>
    public bool CanVote { get; set; }
    /// <summary>Empty unless voting is open.</summary>
    public List<MyAwardBallotDto> Awards { get; set; } = [];
    /// <summary>The awards a reopened vote leaves off the ballot, as staff gave or changed them by hand.</summary>
    public List<string> LeftOff { get; set; } = [];
}

/// <summary>A vote: the award, and the player or the team chosen.</summary>
public class CastAwardVoteRequestDto
{
    public required string Award { get; set; }
    public int? UserID { get; set; }
    public int? TeamID { get; set; }
}
