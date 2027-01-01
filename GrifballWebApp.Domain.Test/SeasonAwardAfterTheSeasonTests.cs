using GrifballWebApp.Domain.League;

namespace GrifballWebApp.Domain.Test;

/// <summary>
/// Awards come after the whole season (#885): voting opens and awards are published only once its final is decided or its end date
/// has passed. Staff may reopen a closed vote: the votes are kept, and the winners are counted again.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public class SeasonAwardAfterTheSeasonTests
{
    private static readonly DateTime Now = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Ends = Now.AddDays(30);
    private static readonly DateTime AfterTheSeason = Ends.AddDays(1);

    private readonly Season _season = Season.Seed("Spring", seasonID: 7)
        .WithDates(signupsOpen: Now.AddDays(-60), signupsClose: Now.AddDays(-50), draftStart: Now.AddDays(-40), seasonStart: Now.AddDays(-30), seasonEnd: Ends);
    private readonly Team _red = Team.Seed(teamID: 1, seasonID: 7, teamName: "Red");
    private readonly Team _blue = Team.Seed(teamID: 2, seasonID: 7, teamName: "Blue");
    private readonly VotingRoll _roll;

    public SeasonAwardAfterTheSeasonTests()
    {
        _roll = new VotingRoll(
            new Dictionary<int, VotingPlayer> { [1] = new("Alpha", _red), [2] = new("Bravo", _red), [3] = new("Charlie", _blue), [4] = new("Delta", _blue) },
            new Dictionary<int, Team> { [1] = _red, [2] = _blue });
    }

    private void DecideTheFinal() => _season.RecordChampions(_red, [new ChampionMember(1, "Alpha", true)]);

    private List<(string Name, string Winner, bool IsDraft)> Awards()
        => [.. _season.Awards.OrderBy(a => a.Name).ThenBy(a => a.IsDraft).ThenBy(a => a.WinnerName).Select(a => (a.Name, a.WinnerName, a.IsDraft))];

    private void Vote(int voter, int candidate, DateTime at, string award = "MVP")
        => Assert.That(_season.CastVote(voter, award, candidate, null, _roll, at), Is.EqualTo(AwardVoteResult.Done));

    /// <summary>An ended season whose MVP vote Charlie won, closed and counted.</summary>
    private void CountedVote()
    {
        _season.SetUpVoting("MVP", AwardCandidates.Player);
        _season.OpenVoting(AfterTheSeason.AddDays(3), AfterTheSeason);
        Vote(1, 3, AfterTheSeason);
        Vote(2, 3, AfterTheSeason);
        _season.CloseVoting(AfterTheSeason.AddDays(1), _roll);
    }

    private static readonly DateTime Later = AfterTheSeason.AddDays(2);

    [Test]
    public void VotingCannotOpen_NorAnyAwardBePublished_WhileTheSeasonIsNotOver()
    {
        _season.SetUpVoting("MVP", AwardCandidates.Player);
        _season.GiveAward("Rookie", [new SeasonAwardWinner("Rookie", "Alpha", 1, null)]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_season.IsOverAt(Now), Is.False);
            Assert.That(_season.OpenVoting(Now.AddDays(3), Now), Is.EqualTo(AwardVotingResult.SeasonNotOver));
            Assert.That(_season.PublishAwards(Now), Is.Null);
            Assert.That(Awards(), Is.EqualTo(new[] { ("Rookie", "Alpha", true) }));
        }
    }

    [Test]
    public void TheSeasonIsOver_OnItsEndDate()
    {
        _season.SetUpVoting("MVP", AwardCandidates.Player);
        _season.GiveAward("Rookie", [new SeasonAwardWinner("Rookie", "Alpha", 1, null)]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_season.IsOverAt(Ends.AddSeconds(-1)), Is.False);
            Assert.That(_season.OpenVoting(Ends.AddDays(3), Ends), Is.EqualTo(AwardVotingResult.Done));
            Assert.That(_season.PublishAwards(Ends), Is.EqualTo(new List<string> { "Rookie" }));
        }
    }

    [Test]
    public void TheSeasonIsOver_OnceItsFinalIsDecided_BeforeItsEndDate()
    {
        DecideTheFinal();
        _season.SetUpVoting("MVP", AwardCandidates.Player);
        _season.GiveAward("Rookie", [new SeasonAwardWinner("Rookie", "Alpha", 1, null)]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_season.OpenVoting(Now.AddDays(3), Now), Is.EqualTo(AwardVotingResult.Done));
            Assert.That(_season.PublishAwards(Now), Is.EqualTo(new List<string> { "Rookie" }));
        }
    }

    [Test]
    public void Reopening_IsForClosedVotingOfAnEndedSeason_WithALaterClosingTime()
    {
        _season.SetUpVoting("MVP", AwardCandidates.Player);
        var notOpened = _season.ReopenVoting(Later.AddDays(1), Later);
        _season.OpenVoting(AfterTheSeason.AddDays(3), AfterTheSeason);
        var open = _season.ReopenVoting(Later.AddDays(1), AfterTheSeason);
        _season.CloseVoting(AfterTheSeason.AddDays(1), _roll);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((notOpened, open), Is.EqualTo((AwardVotingResult.NotClosed, AwardVotingResult.NotClosed)));
            Assert.That(_season.ReopenVoting(Later, Later), Is.EqualTo(AwardVotingResult.ClosingInThePast));
            Assert.That(_season.ReopenVoting(Later.AddDays(1), Later), Is.EqualTo(AwardVotingResult.Done));
            Assert.That(_season.VotingStageAt(Later), Is.EqualTo(AwardVotingStage.Open));
        }
    }

    [Test]
    public void Reopening_IsRefused_ForAFinalUndoneSince_AndForAnImportedSeason()
    {
        DecideTheFinal();
        _season.SetUpVoting("MVP", AwardCandidates.Player);
        _season.OpenVoting(Now.AddDays(3), Now);
        _season.CloseVoting(Now.AddDays(1), _roll);
        _season.RecordChampions(null!, []);
        var imported = Season.Imported("wb:sheet", "Old", Shared.League.DefaultLeagueID, null, null!, null!, SeasonFormat.LeagueSeason);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_season.ReopenVoting(Now.AddDays(5), Now.AddDays(2)), Is.EqualTo(AwardVotingResult.SeasonNotOver));
            Assert.That(imported.ReopenVoting(Now.AddDays(5), Now), Is.EqualTo(AwardVotingResult.Imported));
        }
    }

    [Test]
    public void AnAnnouncedAwardTakenBack_WhileTheVoteIsReopened_IsCountedAgain()
    {
        CountedVote();
        _season.PublishAwards(Later);
        _season.ReopenVoting(Later.AddDays(1), Later, announcedConfirmed: true);
        _season.WithdrawAwards(["MVP"]);
        Vote(1, 4, Later);
        Vote(2, 4, Later);

        _season.CloseVotingIfDue(Later.AddDays(1), _roll);

        Assert.That(Awards(), Is.EqualTo(new[] { ("MVP", "Delta", true) }));
    }

    [Test]
    public void AReopenedVote_CannotBeClosedByHand_AndItsClosingTimeStaysAtLeastADayAway()
    {
        CountedVote();

        var soon = _season.ReopenVoting(Later.AddHours(23), Later);
        var reopened = _season.ReopenVoting(Later.AddDays(3), Later);
        var closed = _season.CloseVoting(Later.AddDays(2), _roll);
        var shortened = _season.ChangeVotingClose(Later.AddHours(2), Later.AddHours(1));
        var nearlyOver = _season.ChangeVotingClose(Later.AddDays(2).AddHours(1), Later.AddDays(2));
        var moved = _season.ChangeVotingClose(Later.AddDays(4), Later.AddDays(2));

        using (Assert.EnterMultipleScope())
        {
            Assert.That((soon, reopened), Is.EqualTo((AwardVotingResult.ClosingTooSoon, AwardVotingResult.Done)));
            Assert.That(closed, Is.EqualTo(AwardVotingResult.ReopenedRunsItsTime));
            Assert.That((shortened, nearlyOver), Is.EqualTo((AwardVotingResult.ClosingTooSoon, AwardVotingResult.ClosingTooSoon)));
            Assert.That(moved, Is.EqualTo(AwardVotingResult.Done));
            Assert.That(_season.VotingStageAt(Later.AddDays(3)), Is.EqualTo(AwardVotingStage.Open));
        }
    }

    [Test]
    public void AReopenedVote_PastItsClosingTime_IsCounted_AlsoByStaff_AndReopensForAnotherDayAtLeast()
    {
        CountedVote();
        _season.ReopenVoting(Later.AddDays(1), Later);

        var counted = _season.CloseVoting(Later.AddDays(1), _roll);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(counted, Is.EqualTo(AwardVotingResult.Done));
            Assert.That(_season.ReopenVoting(Later.AddDays(1).AddHours(5), Later.AddDays(1).AddHours(1)), Is.EqualTo(AwardVotingResult.ClosingTooSoon));
        }
    }

    /// <summary>An ended season's counted vote: MVP went to Charlie, Rookie to no one, Runner to Delta.</summary>
    private void ThreeAwardsCounted()
    {
        _season.SetUpVoting("MVP", AwardCandidates.Player);
        _season.SetUpVoting("Rookie", AwardCandidates.Player);
        _season.SetUpVoting("Runner", AwardCandidates.Player);
        _season.OpenVoting(AfterTheSeason.AddDays(3), AfterTheSeason);
        Vote(1, 3, AfterTheSeason);
        Vote(1, 4, AfterTheSeason, "Runner");
        _season.CloseVoting(AfterTheSeason.AddDays(1), _roll);
    }

    [Test]
    public void AReopenedVote_LeavesOffTheAwardsStaffGaveOrChanged_AndRefusesVotesForThem()
    {
        ThreeAwardsCounted();
        var firstVote = _season.AwardsLeftOffBallot();
        _season.ChangeAward("MVP", "MVP", [new SeasonAwardWinner("MVP", "Charlie", 3, null, "12")]);
        _season.GiveAward("Rookie", [new SeasonAwardWinner("Rookie", "Alpha", 1, null)]);

        _season.ReopenVoting(Later.AddDays(1), Later);
        var leftOff = _season.AwardsLeftOffBallot();
        var changed = _season.CastVote(2, "MVP", 4, null, _roll, Later);
        var given = _season.CastVote(2, "Rookie", 4, null, _roll, Later);
        Vote(2, 2, Later, "Runner");
        Vote(3, 2, Later, "Runner");
        _season.CloseVotingIfDue(Later.AddDays(1), _roll);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(firstVote, Is.Empty);
            Assert.That(leftOff, Is.EqualTo(new List<string> { "MVP", "Rookie" }));
            Assert.That((changed, given), Is.EqualTo((AwardVoteResult.LeftOff, AwardVoteResult.LeftOff)));
            Assert.That(Awards(), Is.EqualTo(new[] { ("MVP", "Charlie", true), ("Rookie", "Alpha", true), ("Runner", "Bravo", true) }));
        }
    }

    [Test]
    public void StaffMayStillChangeAnAwardLeftOff_AndRemovingItPutsItBackOnTheBallot()
    {
        ThreeAwardsCounted();
        _season.GiveAward("Rookie", [new SeasonAwardWinner("Rookie", "Alpha", 1, null)]);
        _season.ReopenVoting(Later.AddDays(1), Later);

        var changed = _season.ChangeAward("Rookie", "Rookie", [new SeasonAwardWinner("Rookie", "Bravo", 2, null)]);
        _season.RemoveAward("Rookie");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(changed, Is.EqualTo(SeasonAwardResult.Done));
            Assert.That(_season.AwardsLeftOffBallot(), Is.Empty);
            Assert.That(_season.CastVote(2, "Rookie", 4, null, _roll, Later), Is.EqualTo(AwardVoteResult.Done));
        }
    }

    [Test]
    public void AnAwardStaffRenamed_TakesItsBallotEntryWithIt_AndIsLeftOff()
    {
        ThreeAwardsCounted();

        _season.ChangeAward("MVP", "Most Valuable", [new SeasonAwardWinner("Most Valuable", "Charlie", 3, null)]);
        _season.ReopenVoting(Later.AddDays(1), Later);
        _season.CloseVotingIfDue(Later.AddDays(1), _roll);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_season.Ballots.OrderBy(b => b.Position).Select(b => b.Name), Is.EqualTo(new List<string> { "Most Valuable", "Rookie", "Runner" }));
            Assert.That(_season.AwardsLeftOffBallot(), Is.EqualTo(new List<string> { "Most Valuable" }));
            Assert.That(Awards(), Is.EqualTo(new[] { ("Most Valuable", "Charlie", true), ("Runner", "Delta", true) }));
        }
    }

    [Test]
    public void AnAwardOfTheBallot_IsNotRenamedToAnotherEntrysName()
    {
        ThreeAwardsCounted();

        var result = _season.ChangeAward("MVP", "rookie", [new SeasonAwardWinner("rookie", "Charlie", 3, null)]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(SeasonAwardResult.NameTaken));
            Assert.That(Awards(), Is.EqualTo(new[] { ("MVP", "Charlie", true), ("Runner", "Delta", true) }));
        }
    }

    [Test]
    public void RenamingWithANewResultWaiting_RenamesTheAnnouncedAwardToo_SoPublishingStillReplacesIt()
    {
        CountedVote();
        _season.PublishAwards(Later);
        _season.ReopenVoting(Later.AddDays(1), Later, announcedConfirmed: true);
        Vote(1, 4, Later);
        Vote(2, 4, Later);
        _season.CloseVotingIfDue(Later.AddDays(1), _roll);

        _season.ChangeAward("MVP", "Most Valuable", [new SeasonAwardWinner("Most Valuable", "Delta", 4, null)]);
        var renamed = Awards();
        _season.PublishAwards(Later.AddDays(2));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(renamed, Is.EqualTo(new[] { ("Most Valuable", "Charlie", false), ("Most Valuable", "Delta", true) }));
            Assert.That(Awards(), Is.EqualTo(new[] { ("Most Valuable", "Delta", false) }));
        }
    }

    [Test]
    public void Reopening_KeepsTheVotes_TakesChanges_AndCountsAgain_ReplacingTheUnpublishedWinners()
    {
        CountedVote();

        _season.ReopenVoting(Later.AddDays(1), Later);
        var drafts = Awards();
        var kept = _season.VoteOf(1, "MVP");
        Vote(1, 4, Later);
        Vote(2, 4, Later);
        _season.CloseVotingIfDue(Later.AddDays(1), _roll);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(drafts, Is.Empty, "The earlier count's drafts can't be published while the vote is open again");
            Assert.That(kept, Is.EqualTo(((int?)3, (int?)null)));
            Assert.That(Awards(), Is.EqualTo(new[] { ("MVP", "Delta", true) }));
        }
    }

    [Test]
    public void AReopenedVote_TakesAMissedAward()
    {
        CountedVote();
        _season.ReopenVoting(Later.AddDays(1), Later);

        var added = _season.SetUpVoting("Rookie", AwardCandidates.Player);
        Vote(1, 2, Later, "Rookie");
        _season.CloseVotingIfDue(Later.AddDays(1), _roll);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(added, Is.EqualTo(AwardVotingResult.Done));
            Assert.That(Awards(), Is.EqualTo(new[] { ("MVP", "Charlie", true), ("Rookie", "Bravo", true) }));
        }
    }

    [Test]
    public void Reopening_LeavesAnAwardStaffGaveByHand()
    {
        _season.SetUpVoting("MVP", AwardCandidates.Player);
        _season.OpenVoting(AfterTheSeason.AddDays(3), AfterTheSeason);
        _season.CloseVoting(AfterTheSeason.AddDays(1), _roll);
        _season.GiveAward("MVP", [new SeasonAwardWinner("MVP", "Alpha", 1, null)]);

        _season.ReopenVoting(Later.AddDays(1), Later);
        Assert.That(_season.CastVote(1, "MVP", 4, null, _roll, Later), Is.EqualTo(AwardVoteResult.LeftOff));
        _season.CloseVotingIfDue(Later.AddDays(1), _roll);

        Assert.That(Awards(), Is.EqualTo(new[] { ("MVP", "Alpha", true) }));
    }

    [Test]
    public void ReopeningAfterTheWinnersWereAnnounced_MustBeConfirmed_AndTheyStayShownUntilTheNewResultIsPublished()
    {
        CountedVote();
        _season.PublishAwards(Later);

        var unconfirmed = _season.ReopenVoting(Later.AddDays(1), Later);
        var announced = _season.AnnouncedVoteWinners();
        var confirmed = _season.ReopenVoting(Later.AddDays(1), Later, announcedConfirmed: true);
        var whileOpen = Awards();
        Vote(1, 4, Later);
        Vote(2, 4, Later);
        _season.CloseVotingIfDue(Later.AddDays(1), _roll);
        var counted = Awards();
        var published = _season.PublishAwards(Later.AddHours(2));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(unconfirmed, Is.EqualTo(AwardVotingResult.AlreadyAnnounced));
            Assert.That(announced, Is.EqualTo(new List<string> { "MVP" }));
            Assert.That(confirmed, Is.EqualTo(AwardVotingResult.Done));
            Assert.That(whileOpen, Is.EqualTo(new[] { ("MVP", "Charlie", false) }));
            Assert.That(counted, Is.EqualTo(new[] { ("MVP", "Charlie", false), ("MVP", "Delta", true) }));
            Assert.That(published, Is.EqualTo(new List<string> { "MVP" }));
            Assert.That(Awards(), Is.EqualTo(new[] { ("MVP", "Delta", false) }));
        }
    }

    [Test]
    public void ARecountWithTheSameWinners_LeavesTheAnnouncedAwardAlone()
    {
        CountedVote();
        _season.PublishAwards(Later);

        _season.ReopenVoting(Later.AddDays(1), Later, announcedConfirmed: true);
        _season.CloseVotingIfDue(Later.AddDays(1), _roll);

        Assert.That(Awards(), Is.EqualTo(new[] { ("MVP", "Charlie", false) }));
    }

    [Test]
    public void WithANewResultWaiting_RemovingDropsTheNewOne_AndTakingBackDropsTheAnnouncedOne()
    {
        CountedVote();
        _season.PublishAwards(Later);
        _season.ReopenVoting(Later.AddDays(1), Later, announcedConfirmed: true);
        Vote(1, 4, Later);
        Vote(2, 4, Later);
        _season.CloseVotingIfDue(Later.AddDays(1), _roll);

        var taken = _season.WithdrawAwards(["MVP"]);
        var afterTaking = Awards();
        _season.RemoveAward("MVP");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(taken, Is.EqualTo(new List<string> { "MVP" }));
            Assert.That(afterTaking, Is.EqualTo(new[] { ("MVP", "Delta", true) }));
            Assert.That(Awards(), Is.Empty);
        }
    }
}
