#nullable disable
namespace GrifballWebApp.Domain.League;

// The season's award voting (#885): staff set up awards the season's players vote on, open voting with a closing time, and close it
// early or let the time close it. Whoever has the most votes wins; the winners become drafts, which staff publish as any award they gave.

public partial class Season
{
    /// <summary>The awards the season's players vote on: <see cref="SetUpVoting"/>. Read them through SeasonAwardQueries unless the season is loaded with them.</summary>
    public IReadOnlyCollection<SeasonAwardBallot> Ballots => _ballots;
    private readonly HashSet<SeasonAwardBallot> _ballots = [];

    /// <summary>When staff opened voting; null before.</summary>
    public DateTime? AwardVotingOpenedAt { get; private set; }
    /// <summary>When voting closes by itself; staff may change it while it is open.</summary>
    public DateTime? AwardVotingClosesAt { get; private set; }
    /// <summary>When voting closed, early or at its closing time; null while it is open or before.</summary>
    public DateTime? AwardVotingClosedAt { get; private set; }

    /// <summary>How far away, at least, a reopened vote's closing time is set: it ends then and not before, so nobody times a count to one voter.</summary>
    public static readonly TimeSpan ReopenedVoteRunsAtLeast = TimeSpan.FromDays(1);

    /// <summary>When staff last opened closed voting again; null when they never did.</summary>
    public DateTime? AwardVotingReopenedAt { get; private set; }

    /// <summary>Where the season's award voting is at <paramref name="now"/>: past its closing time is closed, counted yet or not.</summary>
    public AwardVotingStage VotingStageAt(DateTime now)
        => AwardVotingOpenedAt is null ? AwardVotingStage.NotOpened
            : AwardVotingClosedAt is not null || now >= AwardVotingClosesAt ? AwardVotingStage.Closed
            : AwardVotingStage.Open;

    /// <summary>Voting is open and its closing time has passed, so it is to be counted (<see cref="CloseVotingIfDue"/>).</summary>
    public bool VotingIsDue(DateTime now) => AwardVotingOpenedAt is not null && AwardVotingClosedAt is null && now >= AwardVotingClosesAt;

    /// <summary>Staff set up an award the players vote on, whether a player or a team can win it. Before voting opens, and while reopened voting
    /// is open (a missed award); refused, nothing changed, for no name, a name the season has already (given, the archive's or set up) and
    /// voting that has started.</summary>
    public AwardVotingResult SetUpVoting(string name, AwardCandidates candidates)
    {
        if (IsImported)
            return AwardVotingResult.Imported;
        if (AwardVotingOpenedAt is not null && (AwardVotingReopenedAt is null || AwardVotingClosedAt is not null))
            return AwardVotingResult.VotingStarted;
        if (string.IsNullOrWhiteSpace(name))
            return AwardVotingResult.NameNeeded;
        if (_awards.Any(a => a.IsNamed(name)) || _ballots.Any(b => b.IsNamed(name)))
            return AwardVotingResult.NameTaken;
        _ballots.Add(SeasonAwardBallot.For(this, name, candidates, _ballots.Count + 1));
        Raise(new AwardVotingChanged(this, AwardVotingChange.SetUp));
        return AwardVotingResult.Done;
    }

    /// <summary>Staff take an award off the ballot, before voting opens.</summary>
    public AwardVotingResult RemoveFromVoting(string name)
    {
        if (AwardVotingOpenedAt is not null)
            return AwardVotingResult.VotingStarted;
        var ballot = _ballots.FirstOrDefault(b => b.IsNamed(name ?? ""));
        if (ballot is null)
            return AwardVotingResult.NoSuchAward;
        _ballots.Remove(ballot);
        var position = 0;
        foreach (var rest in _ballots.OrderBy(b => b.Position))
            rest.MoveTo(++position);
        Raise(new AwardVotingChanged(this, AwardVotingChange.SetUp));
        return AwardVotingResult.Done;
    }

    /// <summary>Staff open voting on the awards set up, until <paramref name="closesAt"/> (after <paramref name="now"/>).</summary>
    public AwardVotingResult OpenVoting(DateTime closesAt, DateTime now)
    {
        if (AwardVotingOpenedAt is not null)
            return AwardVotingResult.AlreadyOpened;
        if (_ballots.Count == 0)
            return AwardVotingResult.NothingToVoteOn;
        if (!IsOverAt(now))
            return AwardVotingResult.SeasonNotOver;
        if (closesAt <= now)
            return AwardVotingResult.ClosingInThePast;
        AwardVotingOpenedAt = now;
        AwardVotingClosesAt = closesAt;
        Raise(new AwardVotingChanged(this, AwardVotingChange.Opened));
        return AwardVotingResult.Done;
    }

    /// <summary>Staff change when open voting closes (after <paramref name="now"/>; a reopened vote's, at least <see cref="ReopenedVoteRunsAtLeast"/> after it).</summary>
    public AwardVotingResult ChangeVotingClose(DateTime closesAt, DateTime now)
    {
        if (VotingStageAt(now) is not AwardVotingStage.Open)
            return AwardVotingResult.NotOpen;
        if (closesAt <= now)
            return AwardVotingResult.ClosingInThePast;
        if (AwardVotingReopenedAt is not null && closesAt < now + ReopenedVoteRunsAtLeast)
            return AwardVotingResult.ClosingTooSoon;
        AwardVotingClosesAt = closesAt;
        Raise(new AwardVotingChanged(this, AwardVotingChange.ClosingChanged));
        return AwardVotingResult.Done;
    }

    /// <summary>Staff close open voting now, and its votes are counted (<see cref="Count"/>). Voting past its closing time that the job has not counted is
    /// counted too. A reopened vote can't be closed before its closing time.</summary>
    public AwardVotingResult CloseVoting(DateTime now, VotingRoll roll)
    {
        // Past its closing time and not counted yet (the job is paused, or failed): staff count it, closed at its closing time as the job does
        if (CloseVotingIfDue(now, roll))
            return AwardVotingResult.Done;
        if (VotingStageAt(now) is not AwardVotingStage.Open)
            return AwardVotingResult.NotOpen;
        if (AwardVotingReopenedAt is not null)
            return AwardVotingResult.ReopenedRunsItsTime;
        AwardVotingClosedAt = now;
        Count(roll);
        return AwardVotingResult.Done;
    }

    /// <summary>Voting whose closing time has passed is closed at that time and counted; false when none is due.</summary>
    public bool CloseVotingIfDue(DateTime now, VotingRoll roll)
    {
        if (!VotingIsDue(now))
            return false;
        AwardVotingClosedAt = AwardVotingClosesAt;
        Count(roll);
        return true;
    }

    /// <summary>The awards a reopened vote leaves off its ballot (<see cref="IsLeftOff"/>), in the ballot's order.</summary>
    public IReadOnlyList<string> AwardsLeftOffBallot() => [.. _ballots.Where(IsLeftOff).OrderBy(b => b.Position).Select(b => b.Name)];

    /// <summary>In a reopened vote, an award staff gave or changed by hand is no longer voted on: their choice stands. Removing it puts it back.</summary>
    private bool IsLeftOff(SeasonAwardBallot ballot) => AwardVotingReopenedAt is not null && _awards.Any(a => a.IsNamed(ballot.Name) && !a.FromVote);

    /// <summary>The awards the vote gave whose winners are published (announced), in the order they are listed.</summary>
    public IReadOnlyList<string> AnnouncedVoteWinners() => [.. HandBlocks().Where(b => !b[0].IsDraft && FromTheVote(b)).Select(b => b[0].Name)];

    /// <summary>
    /// Staff open closed voting again until <paramref name="closesAt"/>, at least <see cref="ReopenedVoteRunsAtLeast"/> away: it ends only then. The votes are kept, players add and change them, staff may add a missed
    /// award (<see cref="SetUpVoting"/>), and closing counts again. The earlier count's unpublished winners go. Announced winners stay shown until
    /// staff publish the new result, which replaces them (<see cref="PublishAwards"/>), and reopening then must be confirmed
    /// (<paramref name="announcedConfirmed"/>).
    /// </summary>
    public AwardVotingResult ReopenVoting(DateTime closesAt, DateTime now, bool announcedConfirmed = false)
    {
        if (IsImported)
            return AwardVotingResult.Imported;
        if (VotingStageAt(now) is not AwardVotingStage.Closed)
            return AwardVotingResult.NotClosed;
        if (!IsOverAt(now))
            return AwardVotingResult.SeasonNotOver;
        if (closesAt <= now)
            return AwardVotingResult.ClosingInThePast;
        if (closesAt < now + ReopenedVoteRunsAtLeast)
            return AwardVotingResult.ClosingTooSoon;
        // The one rule for a vote whose winners are announced: staff may reopen it, having been told
        if (!announcedConfirmed && AnnouncedVoteWinners().Count > 0)
            return AwardVotingResult.AlreadyAnnounced;
        var waiting = HandBlocks().Where(b => b[0].IsDraft && FromTheVote(b) && _ballots.Any(x => x.IsNamed(b[0].Name))).ToList();
        if (waiting.Count > 0)
        {
            foreach (var row in waiting.SelectMany(b => b))
                _awards.Remove(row);
            Renumber(HandBlocks());
            Raise(new SeasonAwardsChanged(this));
        }
        AwardVotingClosedAt = null;
        AwardVotingClosesAt = closesAt;
        AwardVotingReopenedAt = now;
        Raise(new AwardVotingChanged(this, AwardVotingChange.Reopened));
        return AwardVotingResult.Done;
    }

    private static bool FromTheVote(List<SeasonAward> block) => block.TrueForAll(a => a.FromVote);

    /// <summary>The same players, or teams for a team's award, whatever team a player is on now.</summary>
    private static bool SameWinners(List<SeasonAward> block, List<SeasonAwardWinner> winners)
        => block.Select(a => (a.UserID, TeamID: a.UserID is null ? a.TeamID : null)).ToHashSet()
            .SetEquals(winners.Select(w => (w.UserID, TeamID: w.UserID is null ? w.Team?.TeamID : null)));

    /// <summary>
    /// A season's player votes, or changes their vote, on an award. Refused, nothing changed, when voting is not open, the award is not
    /// on the ballot, the voter is not on a team's roster of the season (<paramref name="roll"/>: captains are; free agents, substitutes and
    /// those who only signed up are not), or the choice is not a player or team of the season of the kind the award takes. Voting for
    /// yourself or a teammate is allowed. No event is raised: who voted for whom is never told to anyone.
    /// </summary>
    public AwardVoteResult CastVote(int voterUserID, string award, int? candidateUserID, int? candidateTeamID, VotingRoll roll, DateTime now)
    {
        switch (VotingStageAt(now))
        {
            case AwardVotingStage.NotOpened:
                return AwardVoteResult.NotOpen;
            case AwardVotingStage.Closed:
                return AwardVoteResult.Closed;
        }
        var ballot = _ballots.FirstOrDefault(b => b.IsNamed(award ?? ""));
        if (ballot is null)
            return AwardVoteResult.NoSuchAward;
        if (IsLeftOff(ballot))
            return AwardVoteResult.LeftOff;
        if (!roll.Players.ContainsKey(voterUserID))
            return AwardVoteResult.NotAVoter;
        var validCandidate = ballot.Candidates is AwardCandidates.Player
            ? candidateTeamID is null && candidateUserID is int user && roll.Players.ContainsKey(user)
            : candidateUserID is null && candidateTeamID is int team && roll.Teams.ContainsKey(team);
        if (!validCandidate)
            return AwardVoteResult.UnknownCandidate;
        ballot.Cast(voterUserID, candidateUserID, candidateTeamID);
        return AwardVoteResult.Done;
    }

    /// <summary>The award's ballot, a player's choice on it (null: none cast), for the voter's own page. Never anyone else's.</summary>
    public (int? UserID, int? TeamID)? VoteOf(int voterUserID, string award)
        => _ballots.FirstOrDefault(b => b.IsNamed(award ?? ""))?.VoteOf(voterUserID) is { } vote ? (vote.CandidateUserID, vote.CandidateTeamID) : null;

    /// <summary>
    /// Counts the votes: for each award, whoever has the most (those tied all win) becomes its draft winners, as staff would give them. A vote
    /// counts while its voter and its candidate are still on the roll (a player who left a team, or a team the season no longer has,
    /// has none). An award with no vote counted gets none, and one whose name was given meanwhile is left as it is.
    /// </summary>
    private void Count(VotingRoll roll)
    {
        foreach (var ballot in _ballots.OrderBy(b => b.Position))
        {
            // One staff gave by hand, or the archive's, stays as it is
            if (_awards.Any(a => a.IsNamed(ballot.Name) && !a.FromVote))
                continue;
            // A draft of an earlier count (an announced award taken back during a reopened vote) is counted again
            foreach (var row in _awards.Where(a => a.IsNamed(ballot.Name) && a.IsDraft).ToList())
                _awards.Remove(row);
            var winners = ballot.Candidates is AwardCandidates.Player ? PlayerWinners(ballot, roll) : TeamWinners(ballot, roll);
            var announced = _awards.Where(a => a.IsNamed(ballot.Name)).ToList();
            if (winners.Count > 0 && !(announced.Count > 0 && SameWinners(announced, winners)))
                GiveAwardAsDraft(ballot.Name, winners, fromVote: true);
        }
        Raise(new AwardVotingChanged(this, AwardVotingChange.Closed));
    }

    private static List<SeasonAwardWinner> PlayerWinners(SeasonAwardBallot ballot, VotingRoll roll)
    {
        var tallies = ballot.Votes
            .Where(v => roll.Players.ContainsKey(v.VoterUserID) && v.CandidateUserID is int candidate && roll.Players.ContainsKey(candidate))
            .GroupBy(v => v.CandidateUserID.Value).Select(g => (Candidate: g.Key, Count: g.Count())).ToList();
        return WithDistinctNames([.. MostVoted(tallies).Select(user => new SeasonAwardWinner(ballot.Name, roll.Players[user].Name, user, roll.Players[user].Team))
            .OrderBy(w => w.WinnerName, StringComparer.OrdinalIgnoreCase)]);
    }

    private static List<SeasonAwardWinner> TeamWinners(SeasonAwardBallot ballot, VotingRoll roll)
    {
        var tallies = ballot.Votes
            .Where(v => roll.Players.ContainsKey(v.VoterUserID) && v.CandidateTeamID is int candidate && roll.Teams.ContainsKey(candidate))
            .GroupBy(v => v.CandidateTeamID.Value).Select(g => (Candidate: g.Key, Count: g.Count())).ToList();
        return WithDistinctNames([.. MostVoted(tallies).Select(team => new SeasonAwardWinner(ballot.Name, roll.Teams[team].TeamName, null, roll.Teams[team]))
            .OrderBy(w => w.WinnerName, StringComparer.OrdinalIgnoreCase)]);
    }

    /// <summary>Tied winners listed by the same name (gamertags are not unique) get their team's name, and then their number, after it: an award lists each winner once.</summary>
    private static List<SeasonAwardWinner> WithDistinctNames(List<SeasonAwardWinner> winners)
    {
        var named = winners.GroupBy(w => w.WinnerName, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (named.Count == 0)
            return winners;
        var withTeam = winners.Select(w => named.Contains(w.WinnerName) && w.Team is not null ? w with { WinnerName = $"{w.WinnerName} ({w.Team.TeamName})" } : w).ToList();
        var still = withTeam.GroupBy(w => w.WinnerName, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. withTeam.Select(w => still.Contains(w.WinnerName) && w.UserID is int id ? w with { WinnerName = $"{w.WinnerName} #{id}" } : w)];
    }

    /// <summary>The candidates with the most votes: all of those tied.</summary>
    private static IEnumerable<int> MostVoted(List<(int Candidate, int Count)> tallies)
    {
        var most = tallies.Count == 0 ? 0 : tallies.Max(t => t.Count);
        return tallies.Where(t => t.Count == most).Select(t => t.Candidate);
    }

    /// <summary>A team goes (its captain removed, its season's teams copied over): the votes for it go with it, once the count is done. Returns how many.</summary>
    public int RemoveVotesForTeams(IReadOnlyCollection<int> teamIDs)
        => _ballots.Sum(b => b.RemoveVotesForTeams(teamIDs));

    /// <summary>A user merge: a voter's votes and the votes for them become the user kept's. Returns how many changed; nothing is raised (who
    /// voted for whom is never told).</summary>
    public int MergeVotes(int fromUserID, int toUserID) => _ballots.Sum(b => b.Merge(fromUserID, toUserID));
}

/// <summary>What changed in a season's award voting (<see cref="AwardVotingChanged"/>).</summary>
public enum AwardVotingChange
{
    SetUp,
    Opened,
    ClosingChanged,
    Closed,
    Reopened,
}
