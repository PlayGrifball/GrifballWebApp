using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
#nullable disable

namespace GrifballWebApp.Domain.League;

/// <summary>Who an award voted on may go to: the season's players, or its teams.</summary>
public enum AwardCandidates
{
    Player = 0,
    Team = 1,
}

/// <summary>Where a season's award voting is: not opened, open until staff or the closing time end it, or closed (its results are drafts).</summary>
public enum AwardVotingStage
{
    NotOpened,
    Open,
    Closed,
}

/// <summary>
/// An award the season's players vote on (#885): its name and whether a player or a team can win it. Part of its
/// <see cref="Season"/>, which sets it up before voting opens (<see cref="Season.SetUpVoting"/>) and counts its votes when voting closes.
/// Unique per (SeasonID, Name).
/// </summary>
[AggregatePart(typeof(Season))]
public class SeasonAwardBallot : AuditableEntity
{
    /// <summary>For EF. A ballot is set up through its season.</summary>
    private SeasonAwardBallot() { }

    internal static SeasonAwardBallot For(Season season, string name, AwardCandidates candidates, int position) => new()
    {
        Season = season,
        SeasonID = season.SeasonID,
        Name = SeasonAward.Cut(name, SeasonAward.NameMaxLength),
        Candidates = candidates,
        Position = position,
    };

    public int SeasonAwardBallotID { get; internal set; }
    public int SeasonID { get; private set; }
    /// <summary>The award's name, as it will be given.</summary>
    public string Name { get; private set; }
    public AwardCandidates Candidates { get; private set; }
    /// <summary>Where it comes among the season's ballots (from 1).</summary>
    public int Position { get; private set; }

    public Season Season { get; private set; }

    /// <summary>The votes cast, one a voter. Never shown to anyone: only the winners are (<see cref="Season.CloseVoting"/>).</summary>
    public IReadOnlyCollection<SeasonAwardVote> Votes => _votes;
    private readonly HashSet<SeasonAwardVote> _votes = [];

    public bool IsNamed(string name) => string.Equals(Name, SeasonAward.Cut(name, SeasonAward.NameMaxLength), StringComparison.OrdinalIgnoreCase);

    /// <summary>Staff renamed the award it gave (<see cref="Season.ChangeAward"/>).</summary>
    internal void Rename(string name) => Name = SeasonAward.Cut(name, SeasonAward.NameMaxLength);

    internal void MoveTo(int position) => Position = position;

    /// <summary>The voter's vote, if they cast one.</summary>
    internal SeasonAwardVote VoteOf(int voterUserID) => _votes.FirstOrDefault(v => v.VoterUserID == voterUserID);

    /// <summary>Records the voter's choice, or changes it: one vote a voter.</summary>
    internal void Cast(int voterUserID, int? candidateUserID, int? candidateTeamID)
    {
        if (VoteOf(voterUserID) is { } vote)
            vote.Choose(candidateUserID, candidateTeamID);
        else
            _votes.Add(SeasonAwardVote.By(this, voterUserID, candidateUserID, candidateTeamID));
    }

    internal int RemoveVotesForTeams(IReadOnlyCollection<int> teamIDs)
    {
        var gone = _votes.Where(v => v.CandidateTeamID is int team && teamIDs.Contains(team)).ToList();
        foreach (var vote in gone)
            _votes.Remove(vote);
        return gone.Count;
    }

    /// <summary>A user merge: <paramref name="fromUserID"/>'s vote becomes <paramref name="toUserID"/>'s (theirs stays when they voted too),
    /// and votes for them are for <paramref name="toUserID"/>. Returns how many votes changed.</summary>
    internal int Merge(int fromUserID, int toUserID)
    {
        var changed = 0;
        var own = VoteOf(fromUserID);
        if (own is not null)
        {
            changed++;
            if (VoteOf(toUserID) is not null)
                _votes.Remove(own);
            else
                own.VotedBy(toUserID);
        }
        foreach (var vote in _votes.Where(v => v.CandidateUserID == fromUserID))
        {
            vote.Choose(toUserID, null);
            changed++;
        }
        return changed;
    }
}

/// <summary>One voter's vote on an award: a player or a team. Part of its <see cref="Season"/>. Unique per (ballot, voter).</summary>
[AggregatePart(typeof(Season))]
public class SeasonAwardVote : AuditableEntity
{
    private SeasonAwardVote() { }

    internal static SeasonAwardVote By(SeasonAwardBallot ballot, int voterUserID, int? candidateUserID, int? candidateTeamID) => new()
    {
        Ballot = ballot,
        SeasonAwardBallotID = ballot.SeasonAwardBallotID,
        VoterUserID = voterUserID,
        CandidateUserID = candidateUserID,
        CandidateTeamID = candidateTeamID,
    };

    public int SeasonAwardVoteID { get; internal set; }
    public int SeasonAwardBallotID { get; private set; }
    public int VoterUserID { get; private set; }
    public int? CandidateUserID { get; private set; }
    public int? CandidateTeamID { get; private set; }

    public SeasonAwardBallot Ballot { get; private set; }
    public User Voter { get; private set; }
    public User CandidateUser { get; private set; }
    public Team CandidateTeam { get; private set; }

    internal void Choose(int? candidateUserID, int? candidateTeamID)
    {
        CandidateUserID = candidateUserID;
        CandidateTeamID = candidateTeamID;
    }

    internal void VotedBy(int voterUserID) => VoterUserID = voterUserID;
}

/// <summary>A player of the season's rosters: the name to list them by, and their team.</summary>
public sealed record VotingPlayer(string Name, Team Team);

/// <summary>
/// Who may vote and be voted for: the season's players (on a team's roster, captains included) and its teams, as the service reads them.
/// The season checks every vote and counts against it.
/// </summary>
public sealed record VotingRoll(IReadOnlyDictionary<int, VotingPlayer> Players, IReadOnlyDictionary<int, Team> Teams);

/// <summary>What casting a vote did.</summary>
public enum AwardVoteResult
{
    Done,
    /// <summary>Voting has not opened.</summary>
    NotOpen,
    /// <summary>Voting is closed (staff closed it, or its closing time passed).</summary>
    Closed,
    NoSuchAward,
    /// <summary>The voter is not one of the season's players.</summary>
    NotAVoter,
    /// <summary>The choice is not a player of the season (or a team of it) of the kind the award takes.</summary>
    UnknownCandidate,
    /// <summary>Staff gave or changed the award by hand: a reopened vote leaves it off.</summary>
    LeftOff,
}

/// <summary>What setting up, opening, changing or closing a season's award voting did.</summary>
public enum AwardVotingResult
{
    Done,
    NameNeeded,
    NameTaken,
    NoSuchAward,
    /// <summary>Voting has opened: awards can't be set up or taken off any more.</summary>
    VotingStarted,
    AlreadyOpened,
    NothingToVoteOn,
    ClosingInThePast,
    NotOpen,
    /// <summary>The season is the historical archive's: its awards are the import's, and it has no season to vote on.</summary>
    Imported,
    /// <summary>Awards come after the season: its final isn't decided and its end date hasn't passed.</summary>
    SeasonNotOver,
    /// <summary>Only voting that has closed is reopened.</summary>
    NotClosed,
    /// <summary>Winners of the vote are announced: reopening must be confirmed.</summary>
    AlreadyAnnounced,
    /// <summary>A reopened vote ends only at its closing time: staff can't close it by hand.</summary>
    ReopenedRunsItsTime,
    /// <summary>A reopened vote's closing time must be at least a day away.</summary>
    ClosingTooSoon,
}
