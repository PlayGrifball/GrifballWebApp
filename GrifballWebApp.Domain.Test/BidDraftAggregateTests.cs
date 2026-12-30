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
    private static readonly int[] MostMoneyFirst = [2, 3, 1];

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

        Assert.That((draft.SeasonID, draft.Rules, draft.BiddingEnded), Is.EqualTo((SeasonID, new BidDraftRules(600, 4, 10, 10, 300, 1), false)));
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
        var rules = new BidDraftRules(400, 5, 30, 1, 120, 0);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(draft.Change(rules, []), Is.EqualTo(BidDraftResult.Done));
            Assert.That(draft.Rules, Is.EqualTo(rules));
            Assert.That(Events(draft).OfType<BidDraftRulesChanged>().Count(), Is.EqualTo(1));
        }
    }

    [TestCase(-1, 4, 10, 10, 60, 1)]
    [TestCase(600, 1, 10, 10, 60, 1)]
    [TestCase(600, 21, 10, 10, 60, 1)]
    [TestCase(600, 4, 0, 10, 60, 1)]
    [TestCase(600, 4, 10, 0, 60, 1)]
    [TestCase(600, 4, 10, 10, 9, 1)]
    [TestCase(600, 4, 10, 10, 604801, 1)]
    [TestCase(600, 4, 10, 10, 60, -1)]
    // Three places at 10 each can't be bought with 20
    [TestCase(20, 4, 10, 10, 60, 1)]
    public void Change_RefusesRulesThatCannotWork_Unchanged(int budget, int size, int bid, int raise, int seconds, int extra)
    {
        var draft = BidDraft.Of(SeasonID);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(draft.Change(new BidDraftRules(budget, size, bid, raise, seconds, extra), []), Is.EqualTo(BidDraftResult.InvalidRules));
            Assert.That(draft.Rules, Is.EqualTo(BidDraft.DefaultRules));
        }
    }

    [Test]
    public void ACaptainsValue_ComesOutOfTheirMoney()
    {
        var draft = BidDraft.Of(SeasonID);
        var teams = TwoTeams();

        // 2022: an A captain is worth 198 of 600, so starts with 402
        draft.SetValue(CapA, 198, []);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(draft.MoneyOf(teams[0]), Is.EqualTo(new BidMoney(402, 0, 0, 3, 382)));
            Assert.That(draft.MoneyOf(teams[0]).Left, Is.EqualTo(402));
            Assert.That(draft.MoneyOf(teams[1]).Budget, Is.EqualTo(600), "No value, all of the money");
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
            Assert.That(draft.SetValue(P1, 601, []), Is.EqualTo(BidDraftResult.InvalidValue));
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

        var closed = draft.CloseForDraftEnd();
        var again = draft.CloseForDraftEnd();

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
        var closed = draft.CloseForDraftEnd();

        Assert.That((closed, Events(draft).OfType<DraftBidsClosed>().Count()), Is.EqualTo((false, 0)));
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
        draft.Change(new BidDraftRules(600, 2, 10, 10, 300, 1), []);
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
    public void AValue_CantChangeToWhatThePurchasesAndBidsNoLongerFit()
    {
        var draft = BidDraft.Of(SeasonID);
        var teams = TwoTeams();
        Buy(draft, teams, teams[0], P1, 300);
        draft.Bid(teams[0], teams, P2, 100, Start);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(draft.SetValue(CapA, 201, teams), Is.EqualTo(BidDraftResult.DoesNotFit));
            Assert.That(draft.ValueOf(CapA), Is.Null);
            Assert.That(draft.SetValue(CapA, 200, teams), Is.EqualTo(BidDraftResult.Done));
            Assert.That(draft.SetValue(P2, 101, teams), Is.EqualTo(BidDraftResult.DoesNotFit), "Their highest bid is 100");
            Assert.That(draft.SetValue(P2, 100, teams), Is.EqualTo(BidDraftResult.Done));
        }
    }

    [Test]
    public void HasPlace_CountsTheOpenBids_AndTheExtraPicksOnceTheBiddingIsOver()
    {
        var draft = BidDraft.Of(SeasonID);
        draft.Change(new BidDraftRules(600, 2, 10, 10, 300, 1), []);
        var teams = TwoTeams();
        var empty = draft.HasPlace(teams[0], teams);
        draft.Bid(teams[0], teams, P1, 10, Start);
        var withABid = draft.HasPlace(teams[0], teams);
        draft.Sell(P1, teams, Start.AddMinutes(5));
        var full = draft.HasPlace(teams[0], teams);
        draft.EndBidding();
        var extra = draft.HasPlace(teams[0], teams);
        teams[0].Draft(P2);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((empty, withABid, full, extra), Is.EqualTo((true, false, false, true)));
            Assert.That(draft.HasPlace(teams[0], teams), Is.False);
        }
    }

    [Test]
    public void TheBidding_EndsOnceNoOneCanBid()
    {
        var draft = BidDraft.Of(SeasonID);
        draft.SetValue(P1, 590, []);
        var teams = TwoTeams();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(draft.EndIfNoOneCanBid(teams, FirstThenSecond), Is.False, "They can pay for P2");
            draft.Bid(teams[0], teams, P2, 10, Start);
            Assert.That(draft.EndIfNoOneCanBid(teams, []), Is.False, "A bid is open");
            draft.RemoveBid(P2);
            // Three places to fill: 580 is the most anyone can bid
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
        draft.Clear();
        var nothing = Events(draft).Count;
        draft.SetValue(CapA, 50, teams);
        draft.EndBidding();

        draft.Clear();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(nothing, Is.Zero, "Nothing to clear");
            Assert.That((draft.Players.Count, draft.BiddingEnded), Is.EqualTo((0, false)));
        }
    }

    [Test]
    public void Clear_SaysTheOpenBidsAreGone()
    {
        var draft = BidDraft.Of(SeasonID);
        var teams = TwoTeams();
        draft.Bid(teams[0], teams, P1, 60, Start);
        draft.SetValue(P2, 20, teams);

        draft.Clear();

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
    public void ATeamCopiedToAnotherSeason_LeavesThePricesBehind()
    {
        var team = TeamOf(1, CapA, 1);
        team.Draft(P1, 120);

        var copy = team.Copy(out _);

        Assert.That((copy.PlayerOf(P1)!.DraftRound, copy.PlayerOf(P1)!.WinningBid), Is.EqualTo(((int?)1, (int?)null)));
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
            Assert.That(draft.StageOf(teams, captainsLocked: true), Is.EqualTo(BidDraftStage.PickingTheRest));
            Assert.That(draft.ReopenBidding(), Is.EqualTo(BidDraftResult.Done));
            Assert.That(draft.ReopenBidding(), Is.EqualTo(BidDraftResult.Done));
            Assert.That(Events(draft).OfType<BiddingEndedChanged>().Count(), Is.EqualTo(2));
            Assert.That(draft.StageOf(teams, captainsLocked: true), Is.EqualTo(BidDraftStage.Bidding));
            Assert.That(draft.StageOf(teams, captainsLocked: false), Is.EqualTo(BidDraftStage.Waiting));
        }
    }

    [Test]
    public void OnDeck_OnceEveryTeamIsFull_IsTheCaptainWhoBeganWithTheMostMoney_OnePickEach()
    {
        // Winter 2025: the six players nobody bid on went to the captains with the most money first
        var draft = BidDraft.Of(SeasonID);
        draft.Change(new BidDraftRules(600, 2, 10, 10, 60, 1), []);
        draft.SetValue(CapA, 220, []);
        draft.SetValue(CapB, 20, []);
        draft.SetValue(CapC, 220, []);
        Team[] teams = [TeamOf(1, CapA, 2), TeamOf(2, CapB, 3), TeamOf(3, CapC, 1)];
        Buy(draft, teams, teams[0], P1, 10);
        Buy(draft, teams, teams[1], P2, 10);
        var whileBidding = draft.OnDeck(teams);
        Buy(draft, teams, teams[2], P3, 10);

        var order = new List<int>();
        for (var player = 20; draft.OnDeck(teams) is { } onDeck; player++)
        {
            order.Add(onDeck.TeamID);
            onDeck.Draft(player);
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(whileBidding, Is.Null);
            // Tied on 380, the captains' order decides
            Assert.That(order, Is.EqualTo(MostMoneyFirst));
            Assert.That(draft.StageOf(teams, captainsLocked: true), Is.EqualTo(BidDraftStage.Over));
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
    public void MergePlayer_LeavesTheMoneyOfACaptainWhoseDraftHasStarted()
    {
        var draft = BidDraft.Of(SeasonID);
        var teams = TwoTeams();
        draft.SetValue(P1, 100, []);
        draft.SetValue(P2, 300, []);
        draft.SetValue(P3, 40, []);
        draft.SetValue(P4, 50, []);
        draft.Bid(teams[1], teams, P1, 200, Start);

        // The account kept is the captain, with no value; then the captain is the one merged, with none, and with their own
        draft.MergePlayer(P1, CapA, captainUserID: CapA);
        draft.MergePlayer(CapB, P2, captainUserID: CapB);
        draft.MergePlayer(P3, P4, captainUserID: P3);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((draft.ValueOf(CapA), draft.OpenBidOn(CapA)), Is.EqualTo(((int?)null, (BidDraftPlayer?)null)), "No bid on a captain either");
            Assert.That(draft.ValueOf(P2), Is.Null);
            Assert.That(draft.ValueOf(P4), Is.EqualTo(40));
            Assert.That(draft.Players.Select(p => p.UserID), Is.EqualTo(new List<int> { P4 }));
        }
    }

    [Test]
    public void MergePlayer_TakesTheBidOnTheAccountThatIsTheCaptainNow()
    {
        var draft = BidDraft.Of(SeasonID);
        var teams = TwoTeams();
        draft.SetValue(P1, 50, []);
        draft.Bid(teams[1], teams, P1, 100, Start);

        // Cap A's account goes into P1's, which team 2 leads on
        draft.MergePlayer(CapA, P1, captainUserID: CapA);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(draft.Players, Is.Empty);
            Assert.That(draft.MoneyOf(teams[1]).BidsOut, Is.Zero);
            Assert.That(Events(draft).OfType<BidRemoved>().Select(e => e.UserID), Is.EqualTo(OnlyFirst));
        }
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
        draft.Clear();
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
    [TestCase(false, 600, false)]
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
