using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Domain.Test;

/// <summary>A team's roster after the draft (#883): who joined it, when and how, and the times on it that are over.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class TeamRosterHistoryTests
{
    private const int Cap = 1, Pick = 2, New = 3;
    private static readonly DateTime DraftDay = new(2026, 1, 5, 20, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Later = DraftDay.AddDays(10);
    private static readonly DateTime LaterStill = DraftDay.AddDays(20);

    private readonly Team _team;

    public TeamRosterHistoryTests()
    {
        _team = Team.Drafted(5, "Reds", Cap, 2, DraftDay);
        _team.SetCaptain(Cap);
        _team.Draft(Pick, DraftDay);
        ((IHasDomainEvents)_team).ClearDomainEvents();
    }

    private IReadOnlyList<IDomainEvent> Raised() => ((IHasDomainEvents)_team).DomainEvents;

    [Test]
    public void TheDraft_KeepsWhenEachPlayerJoined()
        => Assert.That(_team.TeamPlayers.Select(p => (p.UserID, p.JoinedBy, p.JoinedAt)), Is.EquivalentTo(new[]
        {
            (Cap, (RosterJoin?)RosterJoin.Drafted, (DateTime?)DraftDay), (Pick, RosterJoin.Drafted, DraftDay),
        }));

    [Test]
    public void AnImportedTeamsPlayers_AreNotKnownToHaveJoined()
    {
        var archived = Team.Imported(5, "Blues");
        archived.AddPlayer(Pick);

        Assert.That((archived.PlayerOf(Pick)!.JoinedBy, archived.PlayerOf(Pick)!.JoinedAt), Is.EqualTo(((RosterJoin?)null, (DateTime?)null)));
    }

    [Test]
    public void Join_PutsThePlayerOnTheRoster_WithNoDraftRound()
    {
        var result = _team.Join(New, RosterJoin.AddedByStaff, Later);

        var row = _team.PlayerOf(New)!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(TeamRosterResult.Done));
            Assert.That((row.JoinedBy, row.JoinedAt, row.DraftRound), Is.EqualTo(((RosterJoin?)RosterJoin.AddedByStaff, (DateTime?)Later, (int?)null)));
            Assert.That(Raised(), Is.EqualTo(new IDomainEvent[] { new PlayerJoinedTeam(_team, New, RosterJoin.AddedByStaff) }));
        }
    }

    [Test]
    public void Join_RefusesAPlayerOnTheTeam()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(_team.Join(Pick, RosterJoin.Traded, Later), Is.EqualTo(TeamRosterResult.AlreadyOnTeam));
            Assert.That(_team.PlayerOf(Pick)!.JoinedBy, Is.EqualTo(RosterJoin.Drafted), "Unchanged when refused");
            Assert.That(Raised(), Is.Empty);
        }
    }

    private static readonly DateTime SeasonStart = DraftDay.AddDays(5);
    private static Season TheSeason(int seasonID = 5) => Season.Seed(seasonID: seasonID).WithDates(seasonStart: SeasonStart, seasonEnd: SeasonStart.AddDays(60));

    [Test]
    public void JoinSince_PutsThePlayerOnTheTeam_FromTheTimeGiven_AndSaysSo()
    {
        var result = _team.JoinSince(New, Later, TheSeason(), leftAnotherTeamAt: null, now: LaterStill);

        var row = _team.PlayerOf(New)!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(TeamRosterResult.Done));
            Assert.That((row.JoinedBy, row.JoinedAt), Is.EqualTo(((RosterJoin?)RosterJoin.AddedByStaff, (DateTime?)Later)));
            Assert.That(Raised(), Is.EqualTo(new IDomainEvent[] { new PlayerJoinedTeam(_team, New, RosterJoin.AddedByStaff, Later) }));
        }
    }

    [Test]
    public void JoinSince_Now_IsAPlainJoin()
    {
        _team.JoinSince(New, Later, TheSeason(), leftAnotherTeamAt: Later, now: Later);

        Assert.That(Raised(), Is.EqualTo(new IDomainEvent[] { new PlayerJoinedTeam(_team, New, RosterJoin.AddedByStaff) }));
    }

    [Test]
    public void JoinSince_MayBeADayBeforeTheSeason_AsItsGames_OrTheMomentTheyLeftAnotherTeam_OrNowHoweverEarly()
    {
        var early = SeasonStart.AddDays(-10);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(_team.JoinSince(8, early, TheSeason(), leftAnotherTeamAt: null, now: early), Is.EqualTo(TeamRosterResult.Done), "Now");
            Assert.That(_team.JoinSince(New, SeasonStart.AddDays(-1), TheSeason(), leftAnotherTeamAt: null, now: Later), Is.EqualTo(TeamRosterResult.Done));
            Assert.That(_team.JoinSince(7, Later, TheSeason(), leftAnotherTeamAt: Later, now: LaterStill), Is.EqualTo(TeamRosterResult.Done));
        }
    }

    [Test]
    public void JoinSince_RefusesATimeThatCantBe()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(_team.JoinSince(New, SeasonStart.AddDays(-1).AddTicks(-1), TheSeason(), null, LaterStill), Is.EqualTo(TeamRosterResult.BeforeSeason));
            Assert.That(_team.JoinSince(New, LaterStill.AddTicks(1), TheSeason(), null, LaterStill), Is.EqualTo(TeamRosterResult.InTheFuture));
            Assert.That(_team.JoinSince(New, Later, TheSeason(), Later.AddTicks(1), LaterStill), Is.EqualTo(TeamRosterResult.OnATeamThen));
            Assert.That(_team.JoinSince(Pick, Later, TheSeason(), null, LaterStill), Is.EqualTo(TeamRosterResult.AlreadyOnTeam));
            Assert.That(_team.PlayerOf(New), Is.Null, "Unchanged when refused");
            Assert.That(Raised(), Is.Empty);
        }
    }

    [Test]
    public void JoinSince_RefusesATimeTheyWereOnThisTeamBefore()
    {
        _team.Leave(Pick, RosterLeave.QuitSeasonEarly, Later);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_team.JoinSince(Pick, Later.AddDays(-1), TheSeason(), null, LaterStill), Is.EqualTo(TeamRosterResult.OnATeamThen));
            Assert.That(_team.JoinSince(Pick, Later, TheSeason(), null, LaterStill), Is.EqualTo(TeamRosterResult.Done));
        }
    }

    [Test]
    public void JoinSince_RefusesAnotherSeason_AndATimeThatIsNotUtc()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => _team.JoinSince(New, Later, TheSeason(seasonID: 6), null, LaterStill), Throws.ArgumentException);
            Assert.That(() => _team.JoinSince(New, DateTime.SpecifyKind(Later, DateTimeKind.Unspecified), TheSeason(), null, LaterStill), Throws.ArgumentException);
        }
    }

    [Test]
    public void Leave_TakesThePlayerOff_AndKeepsTheirTimeOnTheTeam()
    {
        var result = _team.Leave(Pick, RosterLeave.QuitSeasonEarly, Later);

        var past = _team.FormerPlayers.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(TeamRosterResult.Done));
            Assert.That(_team.PlayerOf(Pick), Is.Null);
            Assert.That((past.UserID, past.JoinedBy, past.JoinedAt, past.LeftBecause, past.LeftAt, past.DraftRound),
                Is.EqualTo((Pick, (RosterJoin?)RosterJoin.Drafted, (DateTime?)DraftDay, RosterLeave.QuitSeasonEarly, Later, (int?)1)));
            Assert.That(Raised(), Is.EqualTo(new IDomainEvent[] { new PlayerLeftTeam(_team, Pick, RosterLeave.QuitSeasonEarly) }));
        }
    }

    [Test]
    public void LeaveOn_TakesThePlayerOff_FromTheTimeGiven_AndSaysSo()
    {
        var result = _team.LeaveOn(Pick, RosterLeave.Banned, Later, TheSeason(), LaterStill);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(TeamRosterResult.Done));
            Assert.That(_team.FormerPlayers.Select(p => (p.UserID, p.LeftAt, p.LeftBecause)), Is.EqualTo(new[] { (Pick, Later, RosterLeave.Banned) }));
            Assert.That(Raised(), Is.EqualTo(new IDomainEvent[] { new PlayerLeftTeam(_team, Pick, RosterLeave.Banned, Later) }));
        }
    }

    [Test]
    public void LeaveOn_Now_IsAPlainLeaving()
    {
        _team.LeaveOn(Pick, RosterLeave.Banned, Later, TheSeason(), Later);

        Assert.That(Raised(), Is.EqualTo(new IDomainEvent[] { new PlayerLeftTeam(_team, Pick, RosterLeave.Banned) }));
    }

    [Test]
    public void LeaveOn_RefusesATimeThatCantBe_TheCaptain_AndAPlayerNotOnTheTeam()
    {
        _team.JoinSince(New, Later, TheSeason(), null, LaterStill);
        var archived = Team.Imported(5, "Blues");
        archived.AddPlayer(Pick);
        Raised();
        ((IHasDomainEvents)_team).ClearDomainEvents();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_team.LeaveOn(New, RosterLeave.Banned, Later.AddTicks(-1), TheSeason(), LaterStill), Is.EqualTo(TeamRosterResult.BeforeTheyJoined));
            Assert.That(_team.LeaveOn(New, RosterLeave.Banned, LaterStill.AddTicks(1), TheSeason(), LaterStill), Is.EqualTo(TeamRosterResult.InTheFuture));
            Assert.That(archived.LeaveOn(Pick, RosterLeave.Banned, SeasonStart.AddDays(-2), TheSeason(), LaterStill), Is.EqualTo(TeamRosterResult.BeforeTheyJoined),
                "When they joined isn't known: the season's first games");
            Assert.That(_team.LeaveOn(Cap, RosterLeave.Banned, Later, TheSeason(), LaterStill), Is.EqualTo(TeamRosterResult.Captain));
            Assert.That(_team.LeaveOn(99, RosterLeave.Banned, Later, TheSeason(), LaterStill), Is.EqualTo(TeamRosterResult.NotOnTeam));
            Assert.That(() => _team.LeaveOn(New, RosterLeave.Banned, Later, TheSeason(seasonID: 6), LaterStill), Throws.ArgumentException);
            Assert.That(_team.PlayerOf(New), Is.Not.Null, "Unchanged when refused");
            Assert.That(Raised(), Is.Empty);
        }
    }

    [Test]
    public void TheDraftBoard_LeavesPlayersStaffAdded_AndTheirRoundsAlone()
    {
        _team.Join(New, RosterJoin.AddedByStaff, Later);
        _team.Draft(4, Later);
        _team.Draft(5, Later);
        var other = Team.Drafted(5, "Blues", 20, 1);
        other.Join(21, RosterJoin.Traded, Later);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_team.MovePick(5, 1), Is.EqualTo(TeamRosterResult.Done));
            Assert.That(_team.MovePick(5, 4), Is.EqualTo(TeamRosterResult.RoundOutOfRange), "Three picks: the added player is none");
            Assert.That(_team.TradePick(4, other, 1), Is.EqualTo(TeamRosterResult.Done));
            Assert.That(_team.TeamPlayers.OrderBy(p => p.UserID).Select(p => (p.UserID, p.DraftRound)), Is.EqualTo(new[] { (Cap, (int?)null), (Pick, 2), (New, null), (5, 1) }));
            Assert.That((other.PlayerOf(4)!.DraftRound, other.PlayerOf(21)!.DraftRound), Is.EqualTo(((int?)1, (int?)null)));
            Assert.That(_team.Undraft(New), Is.EqualTo(TeamRosterResult.JoinedAfterTheDraft));
            Assert.That(_team.MovePick(New, 1), Is.EqualTo(TeamRosterResult.JoinedAfterTheDraft));
            Assert.That(_team.TradePick(New, other, 1), Is.EqualTo(TeamRosterResult.JoinedAfterTheDraft));
            Assert.That(_team.MovePick(Cap, 1), Is.EqualTo(TeamRosterResult.Captain));
        }
    }

    [Test]
    public void TheDraftBoard_LeavesTheOldCaptainOut_WhenTheCaptainWasChangedDuringTheDraft()
    {
        _team.Draft(4, Later);
        _team.Draft(5, Later);
        // Pick becomes captain: Cap has no round, as a captain has none, and is a player of the team like any other
        _team.ChangeCaptain(Pick);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_team.MovePick(5, 1), Is.EqualTo(TeamRosterResult.Done));
            Assert.That(_team.MovePick(5, 3), Is.EqualTo(TeamRosterResult.RoundOutOfRange), "Two picks: the old captain is none");
            Assert.That(_team.PlayerOf(Cap)!.DraftRound, Is.Null, "The old captain is not numbered as a pick");
            Assert.That((_team.PlayerOf(5)!.DraftRound, _team.PlayerOf(4)!.DraftRound), Is.EqualTo(((int?)1, (int?)2)));
            Assert.That(_team.Undraft(Cap), Is.EqualTo(TeamRosterResult.FormerCaptain), "Not the draft board's to take back, and not a player who joined after the draft");
            Assert.That(_team.Undraft(5), Is.EqualTo(TeamRosterResult.Done));
            Assert.That(_team.PlayerOf(4)!.DraftRound, Is.EqualTo(1));
            Assert.That(_team.PlayerOf(Cap)!.DraftRound, Is.Null);
        }
    }

    [Test]
    public void Leave_RefusesTheCaptain_AndAPlayerNotOnTheTeam()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(_team.Leave(Cap, RosterLeave.Banned, Later), Is.EqualTo(TeamRosterResult.Captain));
            Assert.That(_team.Leave(New, RosterLeave.Banned, Later), Is.EqualTo(TeamRosterResult.NotOnTeam));
            Assert.That(_team.TeamPlayers, Has.Count.EqualTo(2));
            Assert.That(_team.FormerPlayers, Is.Empty);
            Assert.That(Raised(), Is.Empty);
        }
    }

    [Test]
    public void APlayerWhoComesBack_HasATimeForEachStay()
    {
        _team.Leave(Pick, RosterLeave.QuitSeasonEarly, Later);
        _team.Join(Pick, RosterJoin.AddedByStaff, LaterStill);
        _team.Leave(Pick, RosterLeave.Banned, LaterStill.AddDays(1));

        Assert.That(_team.FormerPlayers.OrderBy(p => p.LeftAt).Select(p => (p.JoinedAt, p.LeftBecause)), Is.EqualTo(new[]
        {
            ((DateTime?)DraftDay, RosterLeave.QuitSeasonEarly), (LaterStill, RosterLeave.Banned),
        }));
    }

    [Test]
    public void Undraft_RecordsNoLeaving()
    {
        _team.Undraft(Pick);

        Assert.That(_team.FormerPlayers, Is.Empty);
    }

    [Test]
    public void JoinAndLeave_RefuseATimeThatIsNotUtc()
    {
        var local = DateTime.SpecifyKind(Later, DateTimeKind.Unspecified);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => _team.Join(New, RosterJoin.Traded, local), Throws.ArgumentException);
            Assert.That(() => _team.Leave(Pick, RosterLeave.Traded, local), Throws.ArgumentException);
        }
    }

    [Test]
    public void ChangeCaptain_GivesTheNewCaptainTheOldOnesPlace_AndKeepsTheOldOneOnTheTeam()
    {
        var result = _team.ChangeCaptain(Pick);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(TeamCaptainResult.Appointed));
            Assert.That(_team.IsCaptainedBy(Pick), Is.True);
            Assert.That(_team.PlayerOf(Pick)!.DraftCaptainOrder, Is.EqualTo(2));
            Assert.That(_team.PlayerOf(Cap)!.DraftCaptainOrder, Is.Null);
            Assert.That(Raised(), Is.EqualTo(new IDomainEvent[] { new TeamCaptainChanged(_team) }));
            Assert.That(_team.Leave(Cap, RosterLeave.QuitSeasonEarly, Later), Is.EqualTo(TeamRosterResult.Done), "Free to leave now");
        }
    }

    [Test]
    public void ChangeCaptain_RefusesAPlayerNotOnTheTeam_AndKeepsTheCaptainsPlace_WhenItIsTheSameOne()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(_team.ChangeCaptain(New), Is.EqualTo(TeamCaptainResult.NotOnRoster));
            Assert.That(_team.ChangeCaptain(Cap), Is.EqualTo(TeamCaptainResult.Appointed));
            Assert.That(_team.PlayerOf(Cap)!.DraftCaptainOrder, Is.EqualTo(2));
        }
    }

    [Test]
    public void ATeamWithNoCaptain_GetsOne_WithNoPlace()
    {
        _team.ClearCaptain();

        _team.ChangeCaptain(Pick);

        Assert.That((_team.IsCaptainedBy(Pick), _team.PlayerOf(Pick)!.DraftCaptainOrder), Is.EqualTo((true, (int?)null)));
    }

    [Test]
    public void MergePlayer_MovesThePastTimes_OfAnAccountThatLeft()
    {
        _team.Leave(Pick, RosterLeave.Traded, Later);

        var merged = _team.MergePlayer(Pick, New);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(merged, Is.True);
            Assert.That(_team.FormerPlayers.Single().UserID, Is.EqualTo(New));
            Assert.That(_team.PlayerOf(New), Is.Null, "Not on the team now");
            Assert.That(Raised().OfType<TeamRosterChanged>().Single().UserIDs, Is.EquivalentTo(new List<int> { Pick, New }));
        }
    }

    [Test]
    public void MergePlayer_OfTwoOnTheTeam_KeepsTheEarlierJoin()
    {
        _team.Join(New, RosterJoin.AddedByStaff, Later);
        _team.MergePlayer(Pick, New);
        var kept = _team.PlayerOf(New)!;
        Assert.That((kept.JoinedBy, kept.JoinedAt), Is.EqualTo(((RosterJoin?)RosterJoin.Drafted, (DateTime?)DraftDay)), "The one drafted was on it first");

        _team.Join(7, RosterJoin.AddedByStaff, LaterStill);
        _team.MergePlayer(7, New);
        Assert.That(_team.PlayerOf(New)!.JoinedAt, Is.EqualTo(DraftDay), "The target's own is earlier");
    }

    [Test]
    public void MergePlayer_OfTwoAdded_KeepsTheEarlierOfTheirTimes()
    {
        _team.Join(New, RosterJoin.AddedByStaff, LaterStill);
        _team.Join(7, RosterJoin.Traded, Later);

        _team.MergePlayer(7, New);

        var kept = _team.PlayerOf(New)!;
        Assert.That((kept.JoinedBy, kept.JoinedAt), Is.EqualTo(((RosterJoin?)RosterJoin.Traded, (DateTime?)Later)));
    }
}
