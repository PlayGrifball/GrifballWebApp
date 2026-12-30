using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Domain.Test;

/// <summary>
/// The season's players vote on awards (#885): staff set them up, open voting with a closing time and close it early; one vote an
/// award from each player on a roster, changeable until it closes; the most votes win and become drafts; who voted for whom is never told.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public class SeasonAwardVotingTests
{
    private static readonly DateTime Now = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Closes = Now.AddDays(3);

    private readonly Season _season = Season.Seed("Spring", seasonID: 7);
    private readonly Team _red;
    private readonly Team _blue;
    private readonly VotingRoll _roll;

    public SeasonAwardVotingTests()
    {
        _red = Team.Seed(teamID: 1, seasonID: 7, teamName: "Red");
        _blue = Team.Seed(teamID: 2, seasonID: 7, teamName: "Blue");
        _roll = new VotingRoll(
            new Dictionary<int, VotingPlayer> { [1] = new("Alpha", _red), [2] = new("Bravo", _red), [3] = new("Charlie", _blue), [4] = new("Delta", _blue) },
            new Dictionary<int, Team> { [1] = _red, [2] = _blue });
    }

    private static IReadOnlyList<IDomainEvent> Events(Season season) => ((IHasDomainEvents)season).DomainEvents;

    private void Open(params (string Name, AwardCandidates Candidates)[] ballots)
    {
        foreach (var (name, candidates) in ballots)
            _season.SetUpVoting(name, candidates);
        Assert.That(_season.OpenVoting(Closes, Now), Is.EqualTo(AwardVotingResult.Done));
    }

    private AwardVoteResult Vote(int voter, string award, int? user = null, int? team = null, DateTime? at = null)
        => _season.CastVote(voter, award, user, team, _roll, at ?? Now.AddHours(1));

    [Test]
    public void SetUpVoting_AddsAwardsInOrder_RefusesWhatCantBeOne_AndNothingAfterVotingOpens()
    {
        _season.GiveAward("Rookie", [new SeasonAwardWinner("Rookie", "Alpha", 1, null)]);

        var results = new[]
        {
            _season.SetUpVoting("MVP", AwardCandidates.Player), _season.SetUpVoting("Best Team", AwardCandidates.Team),
            _season.SetUpVoting("mvp", AwardCandidates.Player), _season.SetUpVoting("rookie", AwardCandidates.Player), _season.SetUpVoting(" ", AwardCandidates.Player),
        };
        _season.OpenVoting(Closes, Now);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(results, Is.EqualTo(new List<AwardVotingResult> { AwardVotingResult.Done, AwardVotingResult.Done, AwardVotingResult.NameTaken, AwardVotingResult.NameTaken, AwardVotingResult.NameNeeded }));
            Assert.That(_season.Ballots.OrderBy(b => b.Position).Select(b => (b.Name, b.Candidates, b.Position)), Is.EqualTo(new[] { ("MVP", AwardCandidates.Player, 1), ("Best Team", AwardCandidates.Team, 2) }));
            Assert.That(_season.SetUpVoting("Late", AwardCandidates.Player), Is.EqualTo(AwardVotingResult.VotingStarted));
            Assert.That(_season.RemoveFromVoting("MVP"), Is.EqualTo(AwardVotingResult.VotingStarted));
        }
    }

    [Test]
    public void SetUpVoting_IsRefused_ForASeasonImportedFromTheArchive()
    {
        var imported = Season.Imported("wb:sheet", "Old", Shared.League.DefaultLeagueID, null, null!, null!, SeasonFormat.LeagueSeason);

        Assert.That(imported.SetUpVoting("MVP", AwardCandidates.Player), Is.EqualTo(AwardVotingResult.Imported));
    }

    [Test]
    public void ChangeAward_TakesNoNameOfAnAwardOnTheBallot_UntilVotingIsClosed()
    {
        _season.GiveAward("Rookie", [new SeasonAwardWinner("Rookie", "Alpha", 1, null)]);
        _season.SetUpVoting("MVP", AwardCandidates.Player);

        Assert.That(_season.ChangeAward("Rookie", "mvp", [new SeasonAwardWinner("mvp", "Alpha", 1, null)]), Is.EqualTo(SeasonAwardResult.NameTaken));
    }

    [Test]
    public void RemoveFromVoting_TakesTheAwardOff_AndClosesUp()
    {
        _season.SetUpVoting("A", AwardCandidates.Player);
        _season.SetUpVoting("B", AwardCandidates.Player);
        _season.SetUpVoting("C", AwardCandidates.Team);

        var removed = _season.RemoveFromVoting("b");
        var again = _season.RemoveFromVoting("B");

        using (Assert.EnterMultipleScope())
        {
            Assert.That((removed, again), Is.EqualTo((AwardVotingResult.Done, AwardVotingResult.NoSuchAward)));
            Assert.That(_season.Ballots.OrderBy(b => b.Position).Select(b => (b.Name, b.Position)), Is.EqualTo(new[] { ("A", 1), ("C", 2) }));
        }
    }

    [Test]
    public void OpenVoting_NeedsAwardsAndALaterClosingTime_AndOpensOnce()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(_season.OpenVoting(Closes, Now), Is.EqualTo(AwardVotingResult.NothingToVoteOn));
            _season.SetUpVoting("MVP", AwardCandidates.Player);
            Assert.That(_season.OpenVoting(Now, Now), Is.EqualTo(AwardVotingResult.ClosingInThePast));
            Assert.That(_season.VotingStageAt(Now), Is.EqualTo(AwardVotingStage.NotOpened));
            Assert.That(_season.OpenVoting(Closes, Now), Is.EqualTo(AwardVotingResult.Done));
            Assert.That(_season.OpenVoting(Closes.AddDays(1), Now), Is.EqualTo(AwardVotingResult.AlreadyOpened));
            Assert.That((_season.VotingStageAt(Now), _season.AwardVotingClosesAt), Is.EqualTo((AwardVotingStage.Open, (DateTime?)Closes)));
        }
    }

    [Test]
    public void ChangeVotingClose_MovesTheClosingTime_WhileVotingIsOpen()
    {
        Assert.That(_season.ChangeVotingClose(Closes, Now), Is.EqualTo(AwardVotingResult.NotOpen), "Not opened yet");
        Open(("MVP", AwardCandidates.Player));

        var later = _season.ChangeVotingClose(Closes.AddDays(2), Now.AddHours(1));
        var past = _season.ChangeVotingClose(Now, Now.AddHours(1));
        var afterClose = _season.ChangeVotingClose(Closes.AddDays(9), Closes.AddDays(3));

        using (Assert.EnterMultipleScope())
        {
            Assert.That((later, past, afterClose), Is.EqualTo((AwardVotingResult.Done, AwardVotingResult.ClosingInThePast, AwardVotingResult.NotOpen)));
            Assert.That(_season.AwardVotingClosesAt, Is.EqualTo(Closes.AddDays(2)));
        }
    }

    [Test]
    public void ARosterPlayer_Votes_OnePerAward_AndMayChangeTheirVoteUntilItCloses()
    {
        Open(("MVP", AwardCandidates.Player), ("Best Team", AwardCandidates.Team));

        var first = Vote(1, "MVP", user: 3);
        var changed = Vote(1, "mvp", user: 4);
        var other = Vote(1, "Best Team", team: 2);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((first, changed, other), Is.EqualTo((AwardVoteResult.Done, AwardVoteResult.Done, AwardVoteResult.Done)));
            Assert.That(_season.Ballots.Single(b => b.Name == "MVP").Votes, Has.Count.EqualTo(1), "One vote a voter an award");
            Assert.That(_season.VoteOf(1, "MVP"), Is.EqualTo(((int?)4, (int?)null)), "The last choice");
            Assert.That(_season.VoteOf(1, "Best Team"), Is.EqualTo(((int?)null, (int?)2)));
            Assert.That(_season.VoteOf(2, "MVP"), Is.Null, "Nobody else's is read");
        }
    }

    [Test]
    public void AVoteIsRefused_ForNonVoters_UnknownAwardsAndCandidates_AndBeforeOrAfterVoting()
    {
        Assert.That(Vote(1, "MVP", user: 2), Is.EqualTo(AwardVoteResult.NotOpen), "Not opened");
        Open(("MVP", AwardCandidates.Player), ("Best Team", AwardCandidates.Team));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Vote(99, "MVP", user: 2), Is.EqualTo(AwardVoteResult.NotAVoter), "A free agent, a substitute or one who only signed up is on no roster");
            Assert.That(Vote(1, "Nothing", user: 2), Is.EqualTo(AwardVoteResult.NoSuchAward));
            Assert.That(Vote(1, "MVP", user: 99), Is.EqualTo(AwardVoteResult.UnknownCandidate));
            Assert.That(Vote(1, "MVP", team: 1), Is.EqualTo(AwardVoteResult.UnknownCandidate), "A team for a player's award");
            Assert.That(Vote(1, "MVP"), Is.EqualTo(AwardVoteResult.UnknownCandidate));
            Assert.That(Vote(1, "Best Team", user: 2), Is.EqualTo(AwardVoteResult.UnknownCandidate), "A player for a team's award");
            Assert.That(Vote(1, "Best Team", team: 9), Is.EqualTo(AwardVoteResult.UnknownCandidate));
            Assert.That(Vote(1, "MVP", user: 2, at: Closes), Is.EqualTo(AwardVoteResult.Closed), "At its closing time it is over");
            Assert.That(_season.Ballots.SelectMany(b => b.Votes), Is.Empty, "Every refusal changed nothing");
        }
    }

    [Test]
    public void VotingForYourselfOrATeammate_IsAllowed()
    {
        Open(("MVP", AwardCandidates.Player));

        Assert.That((Vote(1, "MVP", user: 1), Vote(2, "MVP", user: 1)), Is.EqualTo((AwardVoteResult.Done, AwardVoteResult.Done)));
    }

    [Test]
    public void ClosingEarly_CountsTheVotes_AndMakesTheMostVotedTheDraftWinners()
    {
        Open(("MVP", AwardCandidates.Player), ("Best Team", AwardCandidates.Team), ("Rookie", AwardCandidates.Player));
        Vote(1, "MVP", user: 3);
        Vote(2, "MVP", user: 3);
        Vote(4, "MVP", user: 1);
        Vote(1, "Best Team", team: 2);
        Vote(3, "Best Team", team: 2);
        ((IHasDomainEvents)_season).ClearDomainEvents();

        var closed = _season.CloseVoting(Now.AddDays(1), _roll);

        var awards = _season.Awards.OrderBy(a => a.Position).ToList();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(closed, Is.EqualTo(AwardVotingResult.Done));
            Assert.That(_season.VotingStageAt(Now.AddDays(1)), Is.EqualTo(AwardVotingStage.Closed));
            Assert.That(awards.Select(a => (a.Name, a.WinnerName, a.UserID, a.TeamID, a.IsDraft, a.GivenByStaff)), Is.EqualTo(new (string, string, int?, int?, bool, bool)[]
            {
                ("MVP", "Charlie", 3, 2, true, true), ("Best Team", "Blue", null, 2, true, true),
            }), "Rookie had no votes: no award");
            Assert.That(Events(_season).OfType<AwardVotingChanged>().Select(e => e.Change), Is.EqualTo(new List<AwardVotingChange> { AwardVotingChange.Closed }));
            Assert.That(_season.CloseVoting(Now.AddDays(2), _roll), Is.EqualTo(AwardVotingResult.NotOpen), "Counted once");
            Assert.That(Vote(1, "MVP", user: 2, at: Now.AddDays(2)), Is.EqualTo(AwardVoteResult.Closed));
        }
    }

    [Test]
    public void TiedCandidates_AllWin()
    {
        Open(("MVP", AwardCandidates.Player));
        Vote(1, "MVP", user: 4);
        Vote(2, "MVP", user: 3);

        _season.CloseVoting(Now.AddDays(1), _roll);

        Assert.That(_season.Awards.OrderBy(a => a.Position).Select(a => a.WinnerName), Is.EqualTo(new List<string> { "Charlie", "Delta" }), "One award with both");
    }

    [Test]
    public void TheClosingTime_ClosesVotingByItself_AtThatTime_AndOnlyOnce()
    {
        Open(("MVP", AwardCandidates.Player));
        Vote(1, "MVP", user: 3);

        var early = _season.CloseVotingIfDue(Closes.AddMinutes(-1), _roll);
        var due = _season.CloseVotingIfDue(Closes.AddHours(5), _roll);
        var again = _season.CloseVotingIfDue(Closes.AddHours(6), _roll);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((early, due, again), Is.EqualTo((false, true, false)));
            Assert.That(_season.AwardVotingClosedAt, Is.EqualTo(Closes), "Closed at its time, not when it was found");
            Assert.That(_season.Awards.Single().WinnerName, Is.EqualTo("Charlie"));
        }
    }

    [Test]
    public void AVoteCountsWhileItsVoterAndCandidateAreStillOnARoster()
    {
        Open(("MVP", AwardCandidates.Player));
        Vote(1, "MVP", user: 3);
        Vote(2, "MVP", user: 4);
        Vote(4, "MVP", user: 4);
        var afterDeltaLeft = new VotingRoll(new Dictionary<int, VotingPlayer> { [1] = new("Alpha", _red), [2] = new("Bravo", _red), [3] = new("Charlie", _blue) }, _roll.Teams);

        _season.CloseVoting(Now.AddDays(1), afterDeltaLeft);

        Assert.That(_season.Awards.Single().WinnerName, Is.EqualTo("Charlie"), "Delta left: the votes for them, and theirs, are not counted");
    }

    [Test]
    public void AnAwardTheCountGave_IsNotGivenAgainByHand()
    {
        Open(("MVP", AwardCandidates.Player));
        Vote(1, "MVP", user: 3);
        Assert.That(_season.GiveAward("MVP", [new SeasonAwardWinner("MVP", "Alpha", 1, null)]), Is.EqualTo(SeasonAwardResult.NameTaken), "Not while voting is on");

        _season.CloseVoting(Now.AddDays(1), _roll);
        var byHand = _season.GiveAward("MVP", [new SeasonAwardWinner("MVP", "Alpha", 1, null)]);

        Assert.That(byHand, Is.EqualTo(SeasonAwardResult.NameTaken), "The count gave it");
    }

    [Test]
    public void AVoteRaisesNoEvent_SoNoOneIsToldWhoVotedForWhom()
    {
        Open(("MVP", AwardCandidates.Player));
        ((IHasDomainEvents)_season).ClearDomainEvents();

        Vote(1, "MVP", user: 3);
        Vote(1, "MVP", user: 4);

        Assert.That(Events(_season), Is.Empty);
    }

    [Test]
    public void AMergeMovesAVotersVote_AndTheVotesForACandidate_ToTheUserKept()
    {
        Open(("MVP", AwardCandidates.Player));
        Vote(1, "MVP", user: 3);
        Vote(2, "MVP", user: 1);
        Vote(4, "MVP", user: 2);
        ((IHasDomainEvents)_season).ClearDomainEvents();

        var moved = _season.MergeVotes(1, 9);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(moved, Is.EqualTo(2));
            Assert.That(_season.VoteOf(9, "MVP"), Is.EqualTo(((int?)3, (int?)null)), "The voter's vote");
            Assert.That(_season.VoteOf(2, "MVP"), Is.EqualTo(((int?)9, (int?)null)), "A vote for the merged user");
            Assert.That(_season.VoteOf(1, "MVP"), Is.Null);
            Assert.That(Events(_season), Is.Empty);
        }
    }

    [Test]
    public void AMerge_KeepsTheTargetsOwnVote_WhenBothVoted()
    {
        Open(("MVP", AwardCandidates.Player));
        Vote(1, "MVP", user: 3);
        Vote(2, "MVP", user: 4);

        _season.MergeVotes(1, 2);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_season.Ballots.Single().Votes, Has.Count.EqualTo(1), "Still one vote a voter");
            Assert.That(_season.VoteOf(2, "MVP"), Is.EqualTo(((int?)4, (int?)null)));
        }
    }

    [Test]
    public void AMerge_OfSomeoneWithNoVotes_ChangesNothing()
    {
        Open(("MVP", AwardCandidates.Player));
        Vote(1, "MVP", user: 3);

        Assert.That(_season.MergeVotes(8, 9), Is.Zero);
    }

    [Test]
    public void CloseVoting_CountsVotingWhoseTimeHasPassed_NotYetCountedByTheJob()
    {
        Open(("MVP", AwardCandidates.Player));
        Vote(1, "MVP", user: 3);

        var result = _season.CloseVoting(Closes.AddHours(5), _roll);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(AwardVotingResult.Done));
            Assert.That(_season.AwardVotingClosedAt, Is.EqualTo(Closes), "Closed at its closing time, as the job does");
            Assert.That(_season.Awards.Select(a => (a.Name, a.WinnerName, a.IsDraft)), Is.EqualTo(new List<(string, string, bool)> { ("MVP", "Charlie", true) }));
        }
    }

    [Test]
    public void ATieOfPlayersListedByTheSameName_IsCountedWithNamesThatDiffer()
    {
        var twins = new VotingRoll(
            new Dictionary<int, VotingPlayer> { [1] = new("Twin", _red), [2] = new("Twin", _blue) },
            new Dictionary<int, Team> { [1] = _red, [2] = _blue });
        Open(("MVP", AwardCandidates.Player));
        _season.CastVote(1, "MVP", 2, null, twins, Now.AddHours(1));
        _season.CastVote(2, "MVP", 1, null, twins, Now.AddHours(1));

        _season.CloseVoting(Now.AddDays(1), twins);

        Assert.That(_season.Awards.Select(a => a.WinnerName).Distinct(StringComparer.OrdinalIgnoreCase).Count(), Is.EqualTo(2));
    }

    [Test]
    public void Votes_AreSecret_ButTheWinnersAreDrafts_NoLiveTopicNamesThem()
    {
        Open(("MVP", AwardCandidates.Player));
        Vote(1, "MVP", user: 3);
        _season.CloseVoting(Now.AddHours(2), _roll);

        var changed = Events(_season).OfType<SeasonAwardsChanged>().Single();

        Assert.That(changed.UserIDs, Is.Null.Or.Empty, "A draft is staff's alone: the winners' live topics are public, so they are not named");
    }
}
