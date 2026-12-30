using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Domain.Test;

/// <summary>
/// A season's bid draft (#19): its money rules, its bids and what they win, and whose pick the players left over are. The numbers
/// are the league's own drafts' where a test names a season.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
public class BidDraftAggregateTests
{
    private const int SeasonID = 5, CapA = 1, CapB = 2, CapC = 3, P1 = 11, P2 = 12, P3 = 13, P4 = 14;
    private static readonly DateTime Start = new(2026, 12, 29, 20, 0, 0, DateTimeKind.Utc);
    private static readonly int[] FirstThenSecond = [P1, P2];
    private static readonly int[] OnlySecond = [P2];
    private static readonly int[] OnlyFirst = [P1];
    private static readonly int[] SecondAndFourth = [P2, P4];
    private static readonly int[] FewestPlayersFirst = [3, 3, 2, 1, 3, 2];
    private static readonly int[] Everyone = [P1, P2, P3, P4];

    private static Team TeamOf(int teamID, int captain, int order)
    {
        var team = Team.Seed($"Team {teamID}", SeasonID, teamID);
        team.SeedPlayer(captain, draftCaptainOrder: order);
        team.SetCaptain(captain);
        return team;
    }

    private static Team[] TwoTeams() => [TeamOf(1, CapA, 1), TeamOf(2, CapB, 2)];

    private static IReadOnlyList<IDomainEvent> Events(IHasDomainEvents aggregate) => aggregate.DomainEvents;

    /// <summary>Buys <paramref name="userID"/> for <paramref name="team"/> outright.</summary>
    private static void Buy(BidDraft draft, Team[] teams, Team team, int userID, int amount)
    {
        draft.Bid(team, teams, userID, amount, Start);
        Assert.That(draft.Sell(userID, teams, Start.AddSeconds(draft.BidSeconds)), Is.True);
    }

    [Test]
    public void Of_HasTheLeagues2025Rules()
    {
        var draft = BidDraft.Of(SeasonID);

        Assert.That((draft.SeasonID, draft.Rules, draft.BiddingEnded), Is.EqualTo((SeasonID, new BidDraftRules(600, 4, 10, 10, 300), false)));
    }

    [TestCase(300, "5 minutes")]
    [TestCase(60, "1 minute")]
    [TestCase(90, "90 seconds")]
    public void BidTime_IsInWords(int seconds, string expected)
        => Assert.That((BidDraft.DefaultRules with { BidSeconds = seconds }).BidTime, Is.EqualTo(expected));

    [Test]
    public void Change_TakesTheRules()
    {
        var draft = BidDraft.Of(SeasonID);
        var rules = new BidDraftRules(400, 5, 30, 1, 120);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(draft.Change(rules, []), Is.EqualTo(BidDraftResult.Done));
            Assert.That(draft.Rules, Is.EqualTo(rules));
            Assert.That(Events(draft).OfType<BidDraftRulesChanged>().Count(), Is.EqualTo(1));
        }
    }

    [TestCase(-1, 4, 10, 10, 60)]
    [TestCase(600, 1, 10, 10, 60)]
    [TestCase(600, 21, 10, 10, 60)]
    [TestCase(600, 4, 0, 10, 60)]
    [TestCase(600, 4, 10, 0, 60)]
    [TestCase(600, 4, 10, 10, 9)]
    [TestCase(600, 4, 10, 10, 604801)]
    // Three places at 10 each can't be bought with 20
    [TestCase(20, 4, 10, 10, 60)]
    public void Change_RefusesRulesThatCannotWork_Unchanged(int budget, int size, int bid, int raise, int seconds)
    {
        var draft = BidDraft.Of(SeasonID);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(draft.Change(new BidDraftRules(budget, size, bid, raise, seconds), []), Is.EqualTo(BidDraftResult.InvalidRules));
            Assert.That(draft.Rules, Is.EqualTo(BidDraft.DefaultRules));
        }
    }

    [Test]
    public void ATeamsMoney_IsWhatStaffTyped_AndTheSeasonsAmountUntilThen()
    {
        var draft = BidDraft.Of(SeasonID);
        var teams = TwoTeams();

        // 2025: a figure for each captain, 380 for one of the strongest
        var typed = draft.SetMoney(teams[0], 380);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(typed, Is.EqualTo(BidDraftResult.Done));
            Assert.That(draft.MoneyOf(teams[0]), Is.EqualTo(new BidMoney(380, 0, 0, 3, 360)));
            Assert.That(draft.MoneyOf(teams[0]).Left, Is.EqualTo(380));
            Assert.That(draft.MoneyOf(teams[1]).Budget, Is.EqualTo(600), "An empty box: the season's amount");
            Assert.That(Events(draft).OfType<TeamMoneyChanged>(), Is.EqualTo(new[] { new TeamMoneyChanged(draft, teams[0], 380) }));
        }
    }

    [Test]
    public void ChangingTheSeasonsAmount_MovesOnlyTheTeamsStillOnIt()
    {
        var draft = BidDraft.Of(SeasonID);
        Team[] teams = [TeamOf(1, CapA, 1), TeamOf(2, CapB, 2), TeamOf(3, CapC, 3)];
        draft.SetMoney(teams[0], 380);
        // A number typed stays that number, the season's amount too: only an empty box follows it
        draft.SetMoney(teams[1], 600);

        draft.Change(BidDraft.DefaultRules with { Budget = 500 }, teams);
        var moved = teams.Select(t => draft.MoneyOf(t).Budget).ToList();
        draft.SetMoney(teams[0], null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(moved, Is.EqualTo(new List<int> { 380, 600, 500 }));
            Assert.That(draft.MoneyOf(teams[0]).Budget, Is.EqualTo(500), "Emptied, it is the season's amount again");
        }
    }

    [Test]
    public void SetMoney_RefusesLessThanTheTeamSpentAndBid_AndWhatIsNoAmount()
    {
        var draft = BidDraft.Of(SeasonID);
        var teams = TwoTeams();
        draft.SetMoney(teams[0], 700);
        Buy(draft, teams, teams[0], P1, 500);
        draft.Bid(teams[0], teams, P2, 110, Start);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(draft.SetMoney(teams[0], 609), Is.EqualTo(BidDraftResult.DoesNotFit));
            Assert.That(draft.SetMoney(teams[0], null), Is.EqualTo(BidDraftResult.DoesNotFit), "The season's 600 is less than 610 too");
            Assert.That(draft.SetMoney(teams[0], -1), Is.EqualTo(BidDraftResult.InvalidMoney));
            Assert.That(draft.SetMoney(teams[0], BidDraft.MaxMoney + 1), Is.EqualTo(BidDraftResult.InvalidMoney));
            Assert.That(draft.MoneyOf(teams[0]).Budget, Is.EqualTo(700), "Refused, nothing changed");
            Assert.That(draft.SetMoney(teams[0], 610), Is.EqualTo(BidDraftResult.Done));
        }
    }

    [Test]
    public void AChangeOfCaptain_KeepsTheTeamsMoney_AndAsksStaffToCheckIt()
    {
        var draft = BidDraft.Of(SeasonID);
        var team = TeamOf(1, CapA, 1);
        draft.SetMoney(team, 380);
        team.Draft(P1, 50);
        team.ChangeCaptain(CapA);
        var same = team.DraftMoneyToCheck;

        team.ChangeCaptain(P1);
        var money = (draft.MoneyOf(team).Budget, team.DraftMoneyToCheck);
        var before = Events(draft).Count;
        draft.SetMoney(team, 380);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(same, Is.False, "The captain they had is no change");
            Assert.That(money, Is.EqualTo((380, true)));
            Assert.That(team.DraftMoneyToCheck, Is.False, "The same amount says it was checked");
            Assert.That(Events(draft), Has.Count.EqualTo(before + 1));
        }
    }

    [Test]
    public void CheckBeforeLocking_SaysInNumbersWhatDoesNotFit()
    {
        var draft = BidDraft.Of(SeasonID);
        var teams = TwoTeams();
        var none = draft.CheckBeforeLocking([], 4);
        var fits = draft.CheckBeforeLocking(teams, 6);
        draft.SetMoney(teams[1], 20);
        teams[0].Draft(P1);
        teams[0].ChangeCaptain(P1);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(none, Is.EqualTo(new List<string> { "There are no captains yet." }));
            Assert.That(fits, Is.Empty);
            Assert.That(draft.CheckBeforeLocking(teams, 1), Is.EqualTo(new List<string>
            {
                "1 player for 5 places.",
                "Team 2 has 20 for 3 places: less than the lowest bid for each.",
                "Team 1 has a new captain: check its money.",
            }));
        }
    }

    [Test]
    public void CheckBeforeLocking_CountsAPlayerWithAnOpenBid_InThePlaceItHolds()
    {
        var draft = BidDraft.Of(SeasonID);
        var teams = TwoTeams();
        draft.Bid(teams[0], teams, P1, 100, Start);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(draft.CheckBeforeLocking(teams, 6), Is.Empty);
            Assert.That(draft.CheckBeforeLocking(teams, 5), Is.EqualTo(new List<string> { "4 players for 5 places." }));
        }
    }

    [Test]
    public void APlayersValue_IsTheLowestBidOnThem_WhenAboveTheLowestBid()
    {
        var draft = BidDraft.Of(SeasonID);
        draft.SetValue(P1, 150, []);
        draft.SetValue(P2, 5, []);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(draft.LowestBidOn(P1), Is.EqualTo(150));
            Assert.That(draft.LowestBidOn(P2), Is.EqualTo(10));
            Assert.That(draft.LowestBidOn(P3), Is.EqualTo(10));
            Assert.That(draft.Bid(TwoTeams()[0], TwoTeams(), P1, 140, Start), Is.EqualTo(BidDraftResult.BidTooLow));
        }
    }

    [Test]
    public void SetValue_RefusesOneOutOfRange_AndNullTakesItAway()
    {
        var draft = BidDraft.Of(SeasonID);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(draft.SetValue(P1, -1, []), Is.EqualTo(BidDraftResult.InvalidValue));
            Assert.That(draft.SetValue(P1, 581, []), Is.EqualTo(BidDraftResult.InvalidValue));
            Assert.That(draft.SetValue(CapA, 60, TwoTeams()), Is.EqualTo(BidDraftResult.IsCaptain), "A captain has no value");
            Assert.That(draft.SetValue(P1, 60, []), Is.EqualTo(BidDraftResult.Done));
            Assert.That(draft.SetValue(P1, 60, []), Is.EqualTo(BidDraftResult.Done));
            Assert.That(Events(draft).OfType<PlayerValueChanged>().Count(), Is.EqualTo(1), "The same value is no change");
            Assert.That(draft.SetValue(P1, null, []), Is.EqualTo(BidDraftResult.Done));
            Assert.That(draft.Players, Is.Empty);
        }
    }

    [Test]
    public void CloseForDraftEnd_TakesTheOpenBidsAway_AndEndsTheBiddingForGood()
    {
        var draft = BidDraft.Of(SeasonID);
        var teams = TwoTeams();
        draft.Bid(teams[0], teams, P1, 20, Start);
        draft.Bid(teams[1], teams, P2, 30, Start);

        var closed = draft.CloseForDraftEnd(TwoTeams());
        var again = draft.CloseForDraftEnd(TwoTeams());

        using (Assert.EnterMultipleScope())
        {
            Assert.That((closed, again), Is.EqualTo((true, false)));
            Assert.That(draft.OpenBidOn(P1), Is.Null);
            Assert.That(draft.OpenBidOn(P2), Is.Null);
            Assert.That((draft.BiddingEnded, draft.EndedByStaff), Is.EqualTo((true, true)));
            Assert.That(Events(draft).OfType<BidRemoved>().Select(e => e.UserID), Is.EquivalentTo(new[] { P1, P2 }));
            Assert.That(Events(draft).OfType<DraftBidsClosed>().Count(), Is.EqualTo(1));
            Assert.That(draft.Bid(teams[0], teams, P3, 10, Start), Is.EqualTo(BidDraftResult.BiddingIsOver));
        }
    }

    [Test]
    public void CloseForDraftEnd_WithNoBidOpenAndTheBiddingAlreadyEnded_ChangesNothing()
    {
        var draft = BidDraft.Of(SeasonID);

        draft.EndBidding();
        var closed = draft.CloseForDraftEnd(TwoTeams());

        Assert.That((closed, Events(draft).OfType<DraftBidsClosed>().Count()), Is.EqualTo((false, 0)));
    }

    [Test]
    public void CloseForDraftEnd_WithEveryTeamFull_TellsNoOne_AndLeavesTheBiddingToOpenAgain()
    {
        var draft = BidDraft.Of(SeasonID);
        draft.Change(BidDraft.DefaultRules with { TeamSize = 2 }, []);
        var teams = TwoTeams();
        teams[0].Draft(P1, 50);
        teams[1].Draft(P2);
        var before = Events(draft).Count;

        var closed = draft.CloseForDraftEnd(teams);
        var again = draft.CloseForDraftEnd(teams);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((closed, again), Is.EqualTo((true, false)));
            Assert.That((draft.BiddingEnded, draft.EndedByStaff), Is.EqualTo((true, false)), "It ended by itself");
            Assert.That(Events(draft), Has.Count.EqualTo(before));
        }
    }

    [Test]
    public void Bid_IsTheHighest_UntilARaise_AndItsTimeStartsOver()
    {
        var draft = BidDraft.Of(SeasonID);
        var teams = TwoTeams();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(draft.Bid(teams[0], teams, P1, 10, Start), Is.EqualTo(BidDraftResult.Done));
            Assert.That(draft.Bid(teams[0], teams, P1, 20, Start), Is.EqualTo(BidDraftResult.AlreadyHighest));
            Assert.That(draft.Bid(teams[1], teams, P1, 19, Start), Is.EqualTo(BidDraftResult.BidTooLow));
            Assert.That(draft.Bid(teams[1], teams, P1, 20, Start.AddSeconds(299), CapB), Is.EqualTo(BidDraftResult.Done));
            Assert.That((draft.OpenBidOn(P1)!.HighestBid, draft.OpenBidOn(P1)!.TeamID, draft.OpenBidOn(P1)!.EndsAt),
                Is.EqualTo(((int?)20, (int?)2, (DateTime?)Start.AddSeconds(599))));
            Assert.That(draft.MoneyOf(teams[0]).BidsOut, Is.Zero, "Outbid, the money is free again");
            Assert.That(Events(draft).OfType<BidPlaced>().Last(), Is.EqualTo(new BidPlaced(draft, teams[1], P1, 20, CapB, PreviousTeamID: teams[0].TeamID)));
        }
    }

    [Test]
    public void Bid_AfterItsTimeIsUp_IsRefused()
    {
        var draft = BidDraft.Of(SeasonID);
        var teams = TwoTeams();
        draft.Bid(teams[0], teams, P1, 10, Start);

        Assert.That(draft.Bid(teams[1], teams, P1, 500, Start.AddMinutes(5)), Is.EqualTo(BidDraftResult.PlayerSold));
    }

    [Test]
    public void Bid_KeepsTheLowestBidForEachOtherPlace()
    {
        var draft = BidDraft.Of(SeasonID);
        var teams = TwoTeams();

        using (Assert.EnterMultipleScope())
        {
            // 600 for three places: 580 leaves 10 for each of the other two
            Assert.That(draft.Bid(teams[0], teams, P1, 590, Start), Is.EqualTo(BidDraftResult.NotEnoughMoney));
            Assert.That(draft.Bid(teams[0], teams, P1, 580, Start), Is.EqualTo(BidDraftResult.Done));
            Assert.That(draft.MoneyOf(teams[0]), Is.EqualTo(new BidMoney(600, 0, 580, 2, 10)));
            Assert.That(draft.Bid(teams[0], teams, P2, 20, Start), Is.EqualTo(BidDraftResult.NotEnoughMoney));
            Assert.That(draft.Bid(teams[0], teams, P2, 10, Start), Is.EqualTo(BidDraftResult.Done));
            Assert.That(draft.Bid(teams[0], teams, P3, 10, Start), Is.EqualTo(BidDraftResult.Done));
            Assert.That(draft.Bid(teams[0], teams, P4, 10, Start), Is.EqualTo(BidDraftResult.TeamFull), "Its open bids fill its places");
        }
    }

    [Test]
    public void Sell_OnceTheBidHasStoodItsTime_KeepsThePriceOnThePick()
    {
        var draft = BidDraft.Of(SeasonID);
        var teams = TwoTeams();
        draft.Bid(teams[0], teams, P1, 120, Start);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(draft.WonAt(Start.AddSeconds(299)), Is.Empty);
            Assert.That(draft.Sell(P1, teams, Start.AddSeconds(299)), Is.False);
            Assert.That(draft.Sell(P2, teams, Start.AddMinutes(5)), Is.False, "No bid on them");
            Assert.That(draft.Sell(P1, teams, Start.AddMinutes(5)), Is.True);
            Assert.That((teams[0].PlayerOf(P1)!.WinningBid, teams[0].PlayerOf(P1)!.DraftRound), Is.EqualTo(((int?)120, (int?)1)));
            Assert.That(Events(teams[0]).OfType<PlayerDrafted>().Single().WinningBid, Is.EqualTo(120));
            Assert.That(draft.MoneyOf(teams[0]), Is.EqualTo(new BidMoney(600, 120, 0, 2, 470)));
            Assert.That(draft.OpenBidOn(P1), Is.Null);
        }
    }

    [Test]
    public void Sell_ToATeamGone_OrOfAPlayerOnATeam_DoesNothing()
    {
        var draft = BidDraft.Of(SeasonID);
        var teams = TwoTeams();
        draft.Bid(teams[0], teams, P1, 120, Start);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(draft.Sell(P1, [teams[1]], Start.AddMinutes(5)), Is.False);
            teams[1].Draft(P1);
            Assert.That(draft.Sell(P1, teams, Start.AddMinutes(5)), Is.False);
        }
    }

    [Test]
    public void Sell_ToATeamWithNoPlaceLeft_DoesNothing()
    {
        var draft = BidDraft.Of(SeasonID);
        draft.Change(new BidDraftRules(600, 2, 10, 10, 300), []);
        var teams = TwoTeams();
        draft.Bid(teams[0], teams, P1, 10, Start);
        // Staff filled the place meanwhile
        teams[0].Draft(P2);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(draft.Sell(P1, teams, Start.AddMinutes(5)), Is.False);
            Assert.That(teams[0].PlayerOf(P1), Is.Null);
        }
    }

    [Test]
    public void Sell_ToATeamWithoutTheMoney_DoesNothing()
    {
        var draft = BidDraft.Of(SeasonID);
        var teams = TwoTeams();
        draft.Bid(teams[0], teams, P1, 300, Start);
        // A pick bought elsewhere came to the team meanwhile
        teams[0].Draft(P2, 400);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(draft.Sell(P1, teams, Start.AddMinutes(5)), Is.False);
            Assert.That(teams[0].PlayerOf(P1), Is.Null);
        }
    }

    [Test]
    public void TheRules_CantChangeToWhatThePurchasesAndBidsNoLongerFit()
    {
        var draft = BidDraft.Of(SeasonID);
        var teams = TwoTeams();
        Buy(draft, teams, teams[0], P1, 300);
        draft.Bid(teams[0], teams, P2, 100, Start);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(draft.Change(BidDraft.DefaultRules with { Budget = 399 }, teams), Is.EqualTo(BidDraftResult.DoesNotFit));
            Assert.That(draft.Change(BidDraft.DefaultRules with { TeamSize = 2 }, teams), Is.EqualTo(BidDraftResult.DoesNotFit));
            Assert.That(draft.Rules, Is.EqualTo(BidDraft.DefaultRules));
            Assert.That(draft.Change(BidDraft.DefaultRules with { Budget = 400, TeamSize = 3 }, teams), Is.EqualTo(BidDraftResult.Done));
        }
    }

    [Test]
    public void AValue_IsNoMoreThanTheHighestBidOnThem_NorThanTheHighestFirstBidOfATeam()
    {
        var draft = BidDraft.Of(SeasonID);
        var teams = TwoTeams();
        draft.SetMoney(teams[1], 700);
        draft.Bid(teams[0], teams, P2, 100, Start);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(draft.SetValue(P2, 101, teams), Is.EqualTo(BidDraftResult.DoesNotFit), "Their highest bid is 100");
            Assert.That(draft.SetValue(P2, 100, teams), Is.EqualTo(BidDraftResult.Done));
            // 700, less 10 for each of the two other places
            Assert.That(draft.SetValue(P1, 681, teams), Is.EqualTo(BidDraftResult.InvalidValue));
            Assert.That(draft.SetValue(P1, 680, teams), Is.EqualTo(BidDraftResult.Done));
            Assert.That(draft.SetValue(P1, 681, []), Is.EqualTo(BidDraftResult.InvalidValue), "The season's 600 while there are no teams");
        }
    }

    [Test]
    public void HasPlace_CountsTheOpenBids_AndThereIsNoLimitOnceTheBiddingIsOver()
    {
        var draft = BidDraft.Of(SeasonID);
        draft.Change(new BidDraftRules(600, 2, 10, 10, 300), []);
        var teams = TwoTeams();
        var empty = draft.HasPlace(teams[0], teams);
        draft.Bid(teams[0], teams, P1, 10, Start);
        var withABid = draft.HasPlace(teams[0], teams);
        draft.Sell(P1, teams, Start.AddMinutes(5));
        var full = draft.HasPlace(teams[0], teams);
        draft.EndBidding();
        var over = draft.HasPlace(teams[0], teams);
        teams[0].Draft(P2);
        teams[0].Draft(P3);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((empty, withABid, full, over), Is.EqualTo((true, false, false, true)));
            Assert.That(draft.HasPlace(teams[0], teams), Is.True, "No cap on the players left over");
        }
    }

    [Test]
    public void TheBidding_EndsOnceNoOneCanBid()
    {
        var draft = BidDraft.Of(SeasonID);
        draft.SetValue(P1, 580, []);
        var teams = TwoTeams();
        foreach (var team in teams)
            draft.SetMoney(team, 590);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(draft.EndIfNoOneCanBid(teams, FirstThenSecond), Is.False, "They can pay for P2");
            draft.Bid(teams[0], teams, P2, 10, Start);
            Assert.That(draft.EndIfNoOneCanBid(teams, []), Is.False, "A bid is open");
            draft.RemoveBid(P2);
            // Three places to fill: 570 is the most anyone can bid
            Assert.That(draft.EndIfNoOneCanBid(teams, OnlyFirst), Is.True);
            Assert.That(draft.BiddingEnded, Is.True);
            Assert.That(draft.EndIfNoOneCanBid(teams, OnlyFirst), Is.False, "It has already");
        }
    }

    [Test]
    public void Clear_LeavesOnlyTheRules()
    {
        var draft = BidDraft.Of(SeasonID);
        var teams = TwoTeams();
        draft.Clear(teams);
        var nothing = Events(draft).Count;
        draft.SetValue(P1, 50, teams);
        draft.SetMoney(teams[0], 380);
        draft.EndBidding();

        draft.Clear(teams);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(nothing, Is.Zero, "Nothing to clear");
            Assert.That((draft.Players.Count, draft.BiddingEnded, teams[0].DraftMoney), Is.EqualTo((0, false, (int?)null)));
        }
    }

    [Test]
    public void Clear_SaysTheOpenBidsAreGone()
    {
        var draft = BidDraft.Of(SeasonID);
        var teams = TwoTeams();
        draft.Bid(teams[0], teams, P1, 60, Start);
        draft.SetValue(P2, 20, teams);

        draft.Clear(teams);

        Assert.That(Events(draft).OfType<BidRemoved>().Select(e => e.UserID), Is.EqualTo(OnlyFirst));
    }

    [Test]
    public void EndIfNoOneCanBid_SaysTheBiddingIsOpenAgain_WhenItWasNot()
    {
        var draft = BidDraft.Of(SeasonID);
        var teams = TwoTeams();

        var open = draft.EndIfNoOneCanBid(teams, OnlyFirst, wasBidding: true);
        var nothing = Events(draft).Count;
        var reopened = draft.EndIfNoOneCanBid(teams, OnlyFirst, wasBidding: false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((open, reopened, draft.BiddingEnded), Is.EqualTo((false, false, false)));
            Assert.That(nothing, Is.Zero);
            Assert.That(Events(draft), Is.EqualTo(new List<IDomainEvent> { new BiddingEndedChanged(draft) }));
        }
    }

    [Test]
    public void ATeamCopiedToAnotherSeason_LeavesThePricesAndItsMoneyBehind()
    {
        var team = TeamOf(1, CapA, 1);
        BidDraft.Of(SeasonID).SetMoney(team, 380);
        team.Draft(P1, 120);

        var copy = team.Copy(out _);

        Assert.That((copy.PlayerOf(P1)!.DraftRound, copy.PlayerOf(P1)!.WinningBid, copy.DraftMoney), Is.EqualTo(((int?)1, (int?)null, (int?)null)));
    }

    [Test]
    public void APlayerWhoLeavesTheTeam_LeavesWhatWasPaidInItsHistory()
    {
        var team = TeamOf(1, CapA, 1);
        team.Draft(P1, 120);

        team.Leave(P1, RosterLeave.Traded, Start);

        Assert.That(team.FormerPlayers.Single().WinningBid, Is.EqualTo(120));
    }

    [Test]
    public void WonAt_ListsTheFirstToEndFirst()
    {
        var draft = BidDraft.Of(SeasonID);
        var teams = TwoTeams();
        draft.Bid(teams[0], teams, P2, 10, Start.AddSeconds(5));
        draft.Bid(teams[1], teams, P1, 10, Start);

        Assert.That(draft.WonAt(Start.AddSeconds(305)), Is.EqualTo(FirstThenSecond));
    }

    [Test]
    public void Undrafted_ABoughtPlayersMoneyIsBack()
    {
        var draft = BidDraft.Of(SeasonID);
        var teams = TwoTeams();
        Buy(draft, teams, teams[0], P1, 300);

        teams[0].Undraft(P1);

        Assert.That(draft.MoneyOf(teams[0]), Is.EqualTo(new BidMoney(600, 0, 0, 3, 580)));
    }

    [Test]
    public void Pause_StopsTheOpenBidsTime_AndResumeStartsItOver()
    {
        var draft = BidDraft.Of(SeasonID);
        var teams = TwoTeams();
        draft.SetValue(P2, 50, []);
        draft.Bid(teams[0], teams, P1, 10, Start);

        draft.Pause();
        var paused = (draft.OpenBidOn(P1)!.HighestBid, draft.OpenBidOn(P1)!.EndsAt, draft.WonAt(Start.AddDays(1)).Count);
        draft.Resume(Start.AddHours(1));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(paused, Is.EqualTo(((int?)10, (DateTime?)null, 0)));
            Assert.That(draft.OpenBidOn(P1)!.EndsAt, Is.EqualTo(Start.AddHours(1).AddMinutes(5)));
            Assert.That(draft.Players.Single(p => p.UserID == P2).EndsAt, Is.Null, "No bid on them");
        }
    }

    [Test]
    public void RemoveBid_TakesItAway()
    {
        var draft = BidDraft.Of(SeasonID);
        var teams = TwoTeams();
        draft.Bid(teams[0], teams, P1, 100, Start);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(draft.RemoveBid(P1), Is.EqualTo(BidDraftResult.Done));
            Assert.That(draft.RemoveBid(P1), Is.EqualTo(BidDraftResult.NoBid));
            Assert.That(draft.LowestBidOn(P1), Is.EqualTo(10));
        }
    }

    [Test]
    public void RemoveBidsOf_TakesOnlyThatTeamsBids()
    {
        var draft = BidDraft.Of(SeasonID);
        var teams = TwoTeams();
        draft.Bid(teams[0], teams, P1, 100, Start);
        draft.Bid(teams[1], teams, P2, 100, Start);

        draft.RemoveBidsOf(1);

        Assert.That(draft.Players.Select(p => p.UserID), Is.EqualTo(OnlySecond));
    }

    [Test]
    public void EndBidding_WaitsForTheOpenBids_ThenNoOneBids_UntilItIsOpenedAgain()
    {
        var draft = BidDraft.Of(SeasonID);
        var teams = TwoTeams();
        draft.Bid(teams[0], teams, P1, 100, Start);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(draft.EndBidding(), Is.EqualTo(BidDraftResult.BidsOpen));
            draft.RemoveBid(P1);
            Assert.That(draft.EndBidding(), Is.EqualTo(BidDraftResult.Done));
            Assert.That(draft.Bid(teams[0], teams, P1, 100, Start), Is.EqualTo(BidDraftResult.BiddingIsOver));
            Assert.That(draft.StageOf(teams, Everyone, captainsLocked: true), Is.EqualTo(BidDraftStage.PickingTheRest));
            Assert.That(draft.ReopenBidding(), Is.EqualTo(BidDraftResult.Done));
            Assert.That(draft.ReopenBidding(), Is.EqualTo(BidDraftResult.Done));
            Assert.That(Events(draft).OfType<BiddingEndedChanged>().Count(), Is.EqualTo(2));
            Assert.That(draft.StageOf(teams, Everyone, captainsLocked: true), Is.EqualTo(BidDraftStage.Bidding));
            Assert.That(draft.StageOf(teams, Everyone, captainsLocked: false), Is.EqualTo(BidDraftStage.Waiting));
        }
    }

    [Test]
    public void OnDeck_AfterTheBidding_GoesOnUntilNoOneIsLeft_FewestPlayers_ThenMostMoneyLeft_ThenTheCaptainsOrder()
    {
        var draft = BidDraft.Of(SeasonID);
        Team[] teams = [TeamOf(1, CapA, 2), TeamOf(2, CapB, 3), TeamOf(3, CapC, 1)];
        draft.SetMoney(teams[0], 380);
        // Team 1 has two players and 370 left, team 2 two and 590, team 3 only its captain and 600
        Buy(draft, teams, teams[0], P1, 10);
        Buy(draft, teams, teams[1], P2, 10);
        List<int> left = [20, 21, 22, 23, 24, 25];
        var whileBidding = draft.OnDeck(teams, left);
        draft.EndBidding();

        var order = new List<int>();
        while (draft.OnDeck(teams, left) is { } onDeck)
        {
            order.Add(onDeck.TeamID);
            onDeck.Draft(left[0]);
            left.RemoveAt(0);
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(whileBidding, Is.Null);
            Assert.That(order, Is.EqualTo(FewestPlayersFirst));
            Assert.That(draft.StageOf(teams, left, captainsLocked: true), Is.EqualTo(BidDraftStage.Over));
            Assert.That(draft.StageOf(teams, [30], captainsLocked: true), Is.EqualTo(BidDraftStage.PickingTheRest), "Someone signs up late");
            Assert.That(draft.OnDeck(teams, [30])!.TeamID, Is.EqualTo(1), "The only team with three players");
        }
    }

    [Test]
    public void OnDeck_WithTheSamePlayersAndMoney_IsTheCaptainsOrder_AndNoOneWithoutCaptains()
    {
        var draft = BidDraft.Of(SeasonID);
        Team[] teams = [TeamOf(1, CapA, 2), TeamOf(2, CapB, 1)];
        draft.EndBidding();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(draft.OnDeck(teams, Everyone)!.TeamID, Is.EqualTo(2));
            Assert.That(draft.OnDeck([], Everyone), Is.Null);
            Assert.That(draft.StageOf([], Everyone, captainsLocked: true), Is.EqualTo(BidDraftStage.Over));
        }
    }

    [Test]
    public void CanAfford_LeavesTheTeamItsOtherPlaces()
    {
        var draft = BidDraft.Of(SeasonID);
        var team = TwoTeams()[0];

        using (Assert.EnterMultipleScope())
        {
            Assert.That(draft.CanAfford(team, 580), Is.True);
            Assert.That(draft.CanAfford(team, 581), Is.False);
        }
    }

    [Test]
    public void MergePlayer_WithACaptain_LeavesNoValueAndNoBidOnThem_AndNoTeamsMoneyChanged()
    {
        var draft = BidDraft.Of(SeasonID);
        var teams = TwoTeams();
        draft.SetMoney(teams[0], 380);
        draft.SetValue(P1, 50, []);
        draft.Bid(teams[1], teams, P1, 100, Start);
        draft.SetValue(P2, 60, []);

        // P1's account goes into Cap A's, and Cap B's into P2's
        draft.MergePlayer(P1, CapA, MergedInto.ACaptain);
        draft.MergePlayer(CapB, P2, MergedInto.ACaptain);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(draft.Players, Is.Empty);
            Assert.That(teams.Select(t => draft.MoneyOf(t)), Is.EqualTo(new List<BidMoney> { new(380, 0, 0, 3, 360), new(600, 0, 0, 3, 580) }));
            Assert.That(Events(draft).OfType<BidRemoved>().Select(e => e.UserID), Is.EqualTo(new List<int> { CapA }));
        }
    }

    [Test]
    public void MergePlayer_WithAPlayerOnATeam_TakesTheBidAway_AndKeepsTheirValue()
    {
        var draft = BidDraft.Of(SeasonID);
        var teams = TwoTeams();
        draft.SetValue(P1, 50, []);
        draft.Bid(teams[1], teams, P1, 100, Start);

        draft.MergePlayer(P1, P2, MergedInto.ATeamsPlayer);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((draft.OpenBidOn(P2), draft.ValueOf(P2)), Is.EqualTo(((BidDraftPlayer?)null, (int?)50)), "No one bids on a player on a team");
            Assert.That(draft.MoneyOf(teams[1]).BidsOut, Is.Zero);
        }
    }

    [Test]
    public void MakeCaptain_LeavesNoValueAndNoBidOnThem()
    {
        var draft = BidDraft.Of(SeasonID);
        var teams = TwoTeams();
        draft.SetValue(P1, 50, []);
        draft.Bid(teams[1], teams, P1, 100, Start);
        draft.SetValue(P2, 60, []);

        draft.MakeCaptain(P1);
        draft.MakeCaptain(P2);
        draft.MakeCaptain(P3);

        Assert.That(draft.Players, Is.Empty);
    }

    [Test]
    public void WhoEndedTheBidding_IsRemembered()
    {
        var draft = BidDraft.Of(SeasonID);
        var teams = TwoTeams();
        draft.EndIfNoOneCanBid(teams, []);
        var byItself = (draft.BiddingEnded, draft.EndedByStaff);
        draft.ReopenBidding();
        draft.EndBidding();
        var byStaff = (draft.BiddingEnded, draft.EndedByStaff);
        draft.MergePlayer(P1, P2);
        var merged = draft.EndedByStaff;
        draft.ReopenBidding();
        var reopened = (draft.BiddingEnded, draft.EndedByStaff);
        draft.EndBidding();
        draft.Clear(teams);
        var cleared = (draft.BiddingEnded, draft.EndedByStaff);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(byItself, Is.EqualTo((true, false)));
            Assert.That(byStaff, Is.EqualTo((true, true)));
            Assert.That(merged, Is.True);
            Assert.That(reopened, Is.EqualTo((false, false)));
            Assert.That(cleared, Is.EqualTo((false, false)));
        }
    }

    [TestCase(false, 10, true)]
    [TestCase(false, 500, false)]
    [TestCase(true, 10, false)]
    public void ReopenIfSomeoneCanBid_IsForBiddingThatEndedByItself(bool byStaff, int value, bool opens)
    {
        var draft = BidDraft.Of(SeasonID);
        var teams = TwoTeams();
        draft.SetValue(P3, value, teams);
        Buy(draft, teams, teams[0], P1, 100);
        Buy(draft, teams, teams[1], P2, 100);
        if (byStaff)
            draft.EndBidding();
        else
            draft.EndIfNoOneCanBid(teams, []);
        var before = Events(draft).Count;

        var opened = draft.ReopenIfSomeoneCanBid(teams, [P3]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((opened, draft.BiddingEnded), Is.EqualTo((opens, !opens)));
            Assert.That(Events(draft).Skip(before), Is.EqualTo(opens ? new List<IDomainEvent> { new BiddingEndedChanged(draft) } : []));
        }
    }

    [Test]
    public void StartOver_LeavesTheRulesAndTheValues()
    {
        var draft = BidDraft.Of(SeasonID);
        var teams = TwoTeams();
        draft.SetValue(P2, 20, teams);
        draft.EndBidding();
        draft.StartOver();
        var ended = (draft.BiddingEnded, draft.EndedByStaff);
        draft.Bid(teams[0], teams, P1, 60, Start);

        draft.StartOver();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ended, Is.EqualTo((false, false)));
            Assert.That(draft.Players.Select(p => (p.UserID, p.Value, p.HighestBid)), Is.EqualTo(new List<(int, int?, int?)> { (P2, 20, null) }));
            Assert.That(Events(draft).OfType<BidRemoved>().Select(e => e.UserID), Is.EqualTo(OnlyFirst));
        }
    }

    [Test]
    public void MergePlayer_MovesTheValueAndTheBid_UnlessTheAccountKeptHasItsOwn()
    {
        var draft = BidDraft.Of(SeasonID);
        var teams = TwoTeams();
        draft.SetValue(P1, 50, []);
        draft.Bid(teams[0], teams, P1, 60, Start);
        draft.SetValue(P3, 20, []);
        draft.SetValue(P4, 30, []);

        draft.MergePlayer(P1, P2);
        draft.MergePlayer(P3, P4);
        draft.MergePlayer(99, P4);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((draft.ValueOf(P2), draft.OpenBidOn(P2)!.HighestBid, draft.OpenBidOn(P2)!.TeamID), Is.EqualTo(((int?)50, (int?)60, (int?)1)));
            Assert.That(draft.ValueOf(P4), Is.EqualTo(30));
            Assert.That(draft.Players.Select(p => p.UserID), Is.EquivalentTo(SecondAndFourth));
        }
    }

    [Test]
    public void ChooseDraftType_UntilTheDraftStarts()
    {
        var season = Season.Organized("Winter", 1, 6);
        var started = Season.Organized("Spring", 1, 6);
        started.LockCaptains(true);
        var imported = Season.Imported("a/b", "Old", 1, null, null, null, SeasonFormat.LeagueSeason);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(season.DraftType, Is.EqualTo(DraftType.Snake));
            Assert.That(season.ChooseDraftType(DraftType.Bid, hasPicks: true), Is.EqualTo(SeasonDraftTypeResult.DraftStarted));
            Assert.That(season.ChooseDraftType(DraftType.Bid, hasPicks: false), Is.EqualTo(SeasonDraftTypeResult.Chosen));
            Assert.That(season.DraftType, Is.EqualTo(DraftType.Bid));
            Assert.That(season.ChooseDraftType(DraftType.Bid, hasPicks: true), Is.EqualTo(SeasonDraftTypeResult.Chosen), "The type it has is no change");
            Assert.That(started.ChooseDraftType(DraftType.Bid, hasPicks: false), Is.EqualTo(SeasonDraftTypeResult.DraftStarted));
            Assert.That(imported.ChooseDraftType(DraftType.Bid, hasPicks: false), Is.EqualTo(SeasonDraftTypeResult.Imported));
        }
    }
}
