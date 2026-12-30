using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Domain.Test;

/// <summary>A trade's rules (#24): who may do each step, when it can't happen, and what an approval does to the two teams.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class TradeTests
{
    private const int SeasonID = 5, RedCap = 1, Red = 2, BlueCap = 3, Blue = 4, Stranger = 8, Staff = 9;
    private static readonly int[] RedsAfter = [RedCap, Blue];
    private static readonly int[] BluesAfter = [BlueCap, Red];
    private static readonly DateTime Now = new(2026, 2, 1, 20, 0, 0, DateTimeKind.Utc);

    private readonly Season _season = Season.Seed(seasonName: "Winter", seasonID: SeasonID).WithDates(Now.AddDays(-30), Now.AddDays(-20), Now.AddDays(-15), Now.AddDays(-10), Now.AddDays(30));
    private readonly Team _reds = NewTeam("Reds", 10, RedCap, Red);
    private readonly Team _blues = NewTeam("Blues", 20, BlueCap, Blue);

    private static Team NewTeam(string name, int teamID, int captain, int player, int seasonID = SeasonID)
    {
        var team = Team.Drafted(seasonID, name, captain, 1);
        team.TeamID = teamID;
        team.SetCaptain(captain);
        team.Draft(player);
        return team;
    }

    private TradeSeason When(bool playoffs = false) => new(_season, RostersOpen: true, ReachedPlayoffs: playoffs, Now);

    private TradeOfferResult Offer(int player = Red, int other = Blue, int by = RedCap, bool playoffs = false)
        => Trade.Offer(When(playoffs), _reds, player, _blues, other, by);

    private Trade Offered() => Offer().Trade!;

    private Trade Accepted()
    {
        var trade = Offered();
        trade.Answer(true, BlueCap, When());
        return trade;
    }

    [Test]
    public void Offer_WaitsForTheOtherCaptain()
    {
        var trade = Offered();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((trade.SeasonID, trade.TeamID, trade.PlayerUserID, trade.OtherTeamID, trade.OtherPlayerUserID), Is.EqualTo((SeasonID, 10, Red, 20, Blue)));
            Assert.That((trade.OfferedByUserID, trade.OfferedAt, trade.Status, trade.IsOpen), Is.EqualTo((RedCap, Now, TradeStatus.Offered, true)));
            Assert.That(((IHasDomainEvents)trade).DomainEvents, Is.EqualTo(new IDomainEvent[] { new TradeOffered(trade) }));
            Assert.That(_reds.PlayerOf(Red), Is.Not.Null, "nobody moves until it is approved");
        }
    }

    [TestCase(Red)]
    [TestCase(BlueCap)]
    [TestCase(Staff)]
    public void Offer_IsTheTeamsCaptainsAlone(int by)
        => Assert.That(Offer(by: by), Is.EqualTo(new TradeOfferResult(null, TradeResult.NotTheCaptain, null)));

    [TestCase(RedCap, Blue, "A captain can't be traded: the player offered from Reds is its captain.")]
    [TestCase(Red, BlueCap, "A captain can't be traded: the player offered from Blues is its captain.")]
    [TestCase(Stranger, Blue, "The player offered from Reds is no longer on that team.")]
    [TestCase(Red, Stranger, "The player offered from Blues is no longer on that team.")]
    public void Offer_IsForTwoPlayersWhoCanBeTraded(int player, int other, string why)
        => Assert.That(Offer(player, other), Is.EqualTo(new TradeOfferResult(null, TradeResult.NotPossible, why)));

    [Test]
    public void Offer_IsRefused_OnceThePlayoffsStart_OrTheSeasonIsOver()
    {
        var over = Season.Seed(seasonName: "Old", seasonID: SeasonID).WithDates(Now.AddDays(-90), Now.AddDays(-80), Now.AddDays(-70), Now.AddDays(-60), Now);
        var archived = Season.Seed(seasonName: "Archive", seasonID: SeasonID, historicalSourceID: "book/sheet");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Offer(playoffs: true).Why, Is.EqualTo(Trade.PlayoffsStarted));
            Assert.That(new TradeSeason(_season, RostersOpen: false, ReachedPlayoffs: false, Now).WhyClosed, Is.EqualTo(Trade.DraftNotOver));
            Assert.That(new TradeSeason(over, RostersOpen: true, ReachedPlayoffs: false, Now).WhyClosed, Is.EqualTo(Trade.SeasonEnded));
            Assert.That(new TradeSeason(archived, RostersOpen: true, ReachedPlayoffs: false, Now).WhyClosed, Is.EqualTo(Trade.SeasonImported));
            Assert.That(new TradeSeason(_season, RostersOpen: true, ReachedPlayoffs: true, _season.SeasonStart.AddDays(-1)).WhyClosed, Is.Null, "a bracket made before the season starts isn't its playoffs yet");
            Assert.That(new TradeSeason(_season, RostersOpen: true, ReachedPlayoffs: true, _season.SeasonStart.AddHours(-12), PlayoffsPlayed: true).WhyClosed, Is.EqualTo(Trade.PlayoffsStarted), "one of its games the evening before");
        }
    }

    [Test]
    public void Offer_IsBetweenTwoTeams_OfOneSeason()
    {
        var elsewhere = NewTeam("Greens", 30, Stranger, Blue, seasonID: 6);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Trade.Offer(When(), _reds, Red, elsewhere, Blue, RedCap).Why, Is.EqualTo("Both teams must be of the same season."));
            Assert.That(Trade.Offer(When(), _reds, Red, _reds, Red, RedCap).Why, Is.EqualTo("Both players are on the same team."));
        }
    }

    [TestCase(true, TradeStatus.Accepted, true)]
    [TestCase(false, TradeStatus.Declined, false)]
    public void Answer_IsTheOtherCaptains_Once(bool accept, TradeStatus status, bool open)
    {
        var trade = Offered();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(trade.Answer(accept, RedCap, When()), Is.EqualTo(TradeResult.NotTheCaptain));
            Assert.That(trade.Answer(accept, BlueCap, When()), Is.EqualTo(TradeResult.Done));
            Assert.That((trade.Status, trade.IsOpen, trade.AnsweredByUserID, trade.AnsweredAt), Is.EqualTo((status, open, (int?)BlueCap, (DateTime?)Now)));
            Assert.That(trade.Answer(accept, BlueCap, When()), Is.EqualTo(TradeResult.TooLate));
            Assert.That(((IHasDomainEvents)trade).DomainEvents, Has.One.EqualTo(new TradeChanged(trade)));
        }
    }

    [Test]
    public void Answer_CanOnlyDecline_WhatCanNoLongerHappen()
    {
        var trade = Offered();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(trade.Answer(true, BlueCap, When(playoffs: true)), Is.EqualTo(TradeResult.NotPossible));
            Assert.That(trade.Answer(false, BlueCap, When(playoffs: true)), Is.EqualTo(TradeResult.Done));
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Withdraw_IsTheOfferingCaptains_UntilItIsDecided(bool accepted)
    {
        var trade = accepted ? Accepted() : Offered();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(trade.Withdraw(BlueCap, Now), Is.EqualTo(TradeResult.NotTheCaptain));
            Assert.That(trade.Withdraw(RedCap, Now), Is.EqualTo(TradeResult.Done));
            Assert.That((trade.Status, trade.IsOpen, trade.DecidedByUserID, trade.DecidedAt), Is.EqualTo((TradeStatus.Withdrawn, false, (int?)RedCap, (DateTime?)Now)));
            Assert.That(trade.Withdraw(RedCap, Now), Is.EqualTo(TradeResult.TooLate));
            Assert.That(trade.Decide(true, Staff, null, When()), Is.EqualTo(TradeResult.TooLate));
        }
    }

    [Test]
    public void Approve_SwapsBothPlayers_AndKeepsThatTheyWereThere()
    {
        var trade = Accepted();

        var result = trade.Decide(true, Staff, " Fine ", When());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(TradeResult.Done));
            Assert.That((trade.Status, trade.DecidedByUserID, trade.DecidedAt, trade.StaffNotes), Is.EqualTo((TradeStatus.Approved, (int?)Staff, (DateTime?)Now, "Fine")));
            Assert.That(_reds.TeamPlayers.Select(p => p.UserID), Is.EquivalentTo(RedsAfter));
            Assert.That(_blues.TeamPlayers.Select(p => p.UserID), Is.EquivalentTo(BluesAfter));
            Assert.That((_reds.PlayerOf(Blue)!.JoinedBy, _reds.PlayerOf(Blue)!.JoinedAt), Is.EqualTo(((RosterJoin?)RosterJoin.Traded, (DateTime?)Now)));
            Assert.That(_reds.FormerPlayers.Select(p => (p.UserID, p.LeftBecause, p.LeftAt)), Is.EqualTo(new[] { (Red, RosterLeave.Traded, Now) }));
            Assert.That(_blues.FormerPlayers.Select(p => (p.UserID, p.LeftBecause, p.LeftAt)), Is.EqualTo(new[] { (Blue, RosterLeave.Traded, Now) }));
        }
    }

    [Test]
    public void Reject_LeavesTheTeamsAsTheyAre()
    {
        var trade = Accepted();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(trade.Decide(false, Staff, " ", When()), Is.EqualTo(TradeResult.Done));
            Assert.That((trade.Status, trade.StaffNotes), Is.EqualTo((TradeStatus.Rejected, (string?)null)));
            Assert.That((_reds.PlayerOf(Red) is not null, _blues.PlayerOf(Blue) is not null), Is.EqualTo((true, true)));
            Assert.That(trade.Decide(true, Staff, null, When()), Is.EqualTo(TradeResult.TooLate), "decided once");
        }
    }

    [TestCase(RedCap)]
    [TestCase(Red)]
    [TestCase(BlueCap)]
    [TestCase(Blue)]
    public void Decide_IsForStaffWhoAreNoPartOfIt(int staff)
    {
        var trade = Accepted();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((trade.Decide(true, staff, null, When()), trade.Decide(false, staff, null, When())), Is.EqualTo((TradeResult.OwnTrade, TradeResult.OwnTrade)));
            Assert.That(trade.Status, Is.EqualTo(TradeStatus.Accepted));
            Assert.That((trade.Involves(staff), trade.Involves(Staff)), Is.EqualTo((true, false)));
        }
    }

    [Test]
    public void Decide_IsNotForTheCaptainWhoOfferedOrAnswered_ThoughAnotherCaptainsTheTeamNow()
    {
        var trade = Accepted();
        _reds.Join(6, RosterJoin.AddedByStaff, Now);
        _reds.ChangeCaptain(6);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(trade.Decide(true, RedCap, null, When()), Is.EqualTo(TradeResult.OwnTrade), "offered it");
            Assert.That(trade.Decide(true, 6, null, When()), Is.EqualTo(TradeResult.OwnTrade), "captains the team now");
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ANewCaptain_ClosesAnOpenTrade_ByNobody(bool accepted)
    {
        var trade = accepted ? Accepted() : Offered();
        trade.CaptainReplaced(Now);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((trade.Status, trade.IsOpen, trade.DecidedByUserID, trade.DecidedAt), Is.EqualTo((TradeStatus.CaptainChanged, false, (int?)null, (DateTime?)Now)));
            Assert.That(trade.Decide(true, Staff, null, When()), Is.EqualTo(TradeResult.TooLate));
        }
    }

    [Test]
    public void ANewCaptain_LeavesATradeThatEndedAsItWas()
    {
        var trade = Offered();
        trade.Withdraw(RedCap, Now);
        trade.CaptainReplaced(Now.AddDays(1));

        Assert.That((trade.Status, trade.DecidedAt), Is.EqualTo((TradeStatus.Withdrawn, (DateTime?)Now)));
    }

    [Test]
    public void Decide_RefusesNotesTooLong_AndTakesTheLongest()
    {
        var trade = Accepted();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(trade.Decide(false, Staff, new string('x', Trade.NotesMaxLength + 1), When()), Is.EqualTo(TradeResult.NotesTooLong));
            Assert.That(trade.Status, Is.EqualTo(TradeStatus.Accepted));
            Assert.That(trade.Decide(false, Staff, new string('x', Trade.NotesMaxLength), When()), Is.EqualTo(TradeResult.Done));
        }
    }

    [Test]
    public void Decide_WaitsForTheOtherCaptain()
        => Assert.That(Offered().Decide(true, Staff, null, When()), Is.EqualTo(TradeResult.NotAccepted));

    [Test]
    public void Approve_IsRefused_ForAPlayerWhoLeftOrBecameCaptainSince_OrOnceThePlayoffsStart()
    {
        var left = Accepted();
        _reds.Leave(Red, RosterLeave.QuitSeasonEarly, Now);
        var gone = (left.Decide(true, Staff, null, When()), left.WhyNotPossible(When()));
        _reds.Join(Red, RosterJoin.AddedByStaff, Now);
        _blues.ChangeCaptain(Blue);
        var captain = (left.Decide(true, Staff, null, When()), left.WhyNotPossible(When()));
        _blues.ChangeCaptain(BlueCap);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(gone, Is.EqualTo((TradeResult.NotPossible, "The player offered from Reds is no longer on that team.")));
            Assert.That(captain, Is.EqualTo((TradeResult.NotPossible, "A captain can't be traded: the player offered from Blues is its captain.")));
            Assert.That(left.Decide(true, Staff, null, When(playoffs: true)), Is.EqualTo(TradeResult.NotPossible));
            Assert.That(left.Status, Is.EqualTo(TradeStatus.Accepted), "still waiting: it can be rejected");
            Assert.That(left.Decide(true, Staff, null, When()), Is.EqualTo(TradeResult.Done), "possible again");
        }
    }

    [Test]
    public void ReassignUser_MovesWhatTheUserWasAndDid()
    {
        var trade = Accepted();
        trade.Decide(false, Staff, null, When());

        foreach (var (from, to) in new[] { (Red, 12), (Blue, 14), (RedCap, 11), (BlueCap, 13), (Staff, 19) })
            trade.ReassignUser(from, to);

        Assert.That((trade.PlayerUserID, trade.OtherPlayerUserID, trade.OfferedByUserID, trade.AnsweredByUserID, trade.DecidedByUserID), Is.EqualTo((12, 14, 11, (int?)13, (int?)19)));
    }
}
