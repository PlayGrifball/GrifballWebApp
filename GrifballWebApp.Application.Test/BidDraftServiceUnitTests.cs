using GrifballWebApp.Application.Commissioner;
using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Draft;
using GrifballWebApp.Application.EventOrganizer;
using GrifballWebApp.Application.Live;
using GrifballWebApp.Application.Queries;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Application.Teams;
using GrifballWebApp.Application.Test.TestDoubles;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;

namespace GrifballWebApp.Application.Test;

/// <summary>A season's bid draft through its service (#19): its settings, values, bids and sales, and the draft board's own moves in one.</summary>
[TestFixture]
internal sealed class BidDraftServiceUnitTests : ApplicationDbContextTests
{
    private const int SeasonID = 1, CapA = 1, CapB = 2, P1 = 3, P2 = 4, P3 = 5, NotSignedUp = 8, Staff = 9;
    private const int CommissionerRoleID = 2; // RoleConfiguration's HasData
    private static readonly int[] PoolThenCaptains = [P1, P2, P3, CapA, CapB];
    private static readonly string[] NotFitting = ["3 players for 6 places.", "2 captains have no value."];

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 29, 20, 0, 0, TimeSpan.Zero));
    private IDatabaseLocks _locks = null!;
    private BidDraftService _service = null!;
    private TeamService _teams = null!;

    [SetUp]
    public async Task SetUp()
    {
        _locks = Substitute.For<IDatabaseLocks>();
        _service = new BidDraftService(Context, _locks, _time);
        _teams = new TeamService(Context, _locks, _time);
        Context.Seasons.Add(Season.Seed(seasonName: "S1", seasonID: SeasonID));
        foreach (var id in new[] { CapA, CapB, P1, P2, P3, NotSignedUp, Staff })
            Context.Users.Add(User.Seed(userName: $"user{id}", displayName: $"User{id}", id: id));
        await Context.SaveChangesAsync();
        Context.UserRoles.Add(new UserRole { UserId = Staff, RoleId = CommissionerRoleID });
        foreach (var id in new[] { CapA, CapB, P1, P2, P3 })
            Context.SeasonSignups.Add(SeasonSignup.Seed(SeasonID, id, teamName: $"Team{id}"));
        await Context.SaveChangesAsync();
    }

    private static DraftSettingsDto BidSettings(int teamSize = 4, int extraPicks = 1) => new() { DraftType = DraftType.Bid, TeamSize = teamSize, ExtraPicks = extraPicks };

    /// <summary>A bid draft with captains 1 and 2, locked unless told otherwise.</summary>
    private async Task StartDraft(int teamSize = 4, int extraPicks = 1, bool locked = true)
    {
        await _service.SetSettingsAsync(SeasonID, BidSettings(teamSize, extraPicks));
        await _teams.AddCaptain(new CaptainPlacementDto { SeasonID = SeasonID, PersonID = CapA, OrderNumber = 1 }, resortOnly: false);
        await _teams.AddCaptain(new CaptainPlacementDto { SeasonID = SeasonID, PersonID = CapB, OrderNumber = 2 }, resortOnly: false);
        if (locked)
            await _teams.LockCaptains(SeasonID, @lock: true);
    }

    private Task<string> Bid(int captain, int player, int amount, int? by = null)
        => _service.BidAsync(SeasonID, new PlaceBidDto { PersonID = player, Amount = amount, CaptainID = captain }, by ?? captain);

    private static async Task<string> Refusal(Func<Task> change) => (await Assert.ThrowsAsync<TeamServiceException>(async () => await change()))!.Message;

    private async Task<BidDraftDto> Board() => (await _service.BoardAsync(SeasonID))!;

    [Test]
    public async Task ASnakeSeason_HasTheDefaultRules_AndNoBoard()
    {
        var settings = (await _service.SettingsAsync(SeasonID))!;

        using (Assert.EnterMultipleScope())
        {
            Assert.That((settings.DraftType, settings.Budget, settings.TeamSize), Is.EqualTo((DraftType.Snake, 600, 4)));
            Assert.That(await _service.BoardAsync(SeasonID), Is.Null);
            Assert.That(await _service.SettingsAsync(77), Is.Null);
            Assert.That(await Refusal(() => Bid(CapA, P1, 10)), Is.EqualTo(BidDraftService.NotABidDraft));
        }
    }

    [Test]
    public async Task SetSettings_KeepsThem_UntilTheCaptainsAreLocked()
    {
        await StartDraft(teamSize: 5);
        var locked = await Refusal(() => _service.SetSettingsAsync(SeasonID, BidSettings()));
        var type = await Refusal(() => _service.SetSettingsAsync(SeasonID, new DraftSettingsDto { DraftType = DraftType.Snake }));
        await _service.SetSettingsAsync(SeasonID, BidSettings(teamSize: 5));

        using (Assert.EnterMultipleScope())
        {
            Assert.That((await _service.SettingsAsync(SeasonID))!.TeamSize, Is.EqualTo(5));
            Assert.That(locked, Is.EqualTo(BidDraftService.CaptainsAreLocked));
            Assert.That(type, Is.EqualTo("The draft has started: its type can't change now"));
        }
    }

    [Test]
    public async Task SetSettings_RefusesWhatCannotWork()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Refusal(() => _service.SetSettingsAsync(SeasonID, BidSettings(teamSize: 1))), Does.StartWith("Those bid draft settings don't work"));
            Assert.That(await Refusal(() => _service.SetSettingsAsync(SeasonID, new DraftSettingsDto { DraftType = (DraftType)7 })), Is.EqualTo("There is no such draft type"));
            Assert.That(await Refusal(() => _service.SetSettingsAsync(77, BidSettings())), Is.EqualTo("Season does not exist"));
        }
    }

    [Test]
    public async Task SetValues_ComeOutOfACaptainsMoney_AndAreRefusedOnceLocked()
    {
        await StartDraft(locked: false);

        await _service.SetValuesAsync(SeasonID, [new PlayerValueDto { PersonID = CapA, Value = 200 }, new PlayerValueDto { PersonID = P1, Value = 50 }]);
        var board = await Board();
        var tooHigh = await Refusal(() => _service.SetValuesAsync(SeasonID, [new PlayerValueDto { PersonID = P1, Value = 601 }]));
        var stranger = await Refusal(() => _service.SetValuesAsync(SeasonID, [new PlayerValueDto { PersonID = NotSignedUp, Value = 10 }]));
        await _teams.LockCaptains(SeasonID, @lock: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(board.Teams.Select(t => (t.CaptainID, t.Budget)), Is.EquivalentTo(new[] { (CapA, 400), (CapB, 600) }));
            Assert.That(board.Players.Single(p => p.PersonID == P1).LowestBid, Is.EqualTo(50));
            Assert.That(board.Players.Select(p => p.PersonID), Is.EqualTo(PoolThenCaptains));
            Assert.That(board.Stage, Is.EqualTo(BidDraftStage.Waiting));
            Assert.That(tooHigh, Is.EqualTo("A player's value is 0 to 600"));
            Assert.That(stranger, Is.EqualTo("This player has not signed up"));
            Assert.That(await Refusal(() => _service.SetValuesAsync(SeasonID, [])), Is.EqualTo(BidDraftService.CaptainsAreLocked));
        }
    }

    [Test]
    public async Task Bid_HoldsTheSeasonsDraftLock_AndIsTheHighest()
    {
        await StartDraft();
        _locks.ClearReceivedCalls();

        var answer = await Bid(CapA, P1, 100);
        var player = (await Board()).Players.Single(p => p.PersonID == P1);
        var money = (await Board()).Teams.Single(t => t.CaptainID == CapA);

        using (Assert.EnterMultipleScope())
        {
            await _locks.Received(1).LockSeasonRowAsync(SeasonID, Arg.Any<CancellationToken>());
            Assert.That(answer, Is.EqualTo("Team1 has the highest bid now: 100"));
            Assert.That((player.HighestBid, player.TeamID, player.LowestBid, player.EndsAt), Is.EqualTo(((int?)100, (int?)money.TeamID, 110, (DateTime?)_time.GetUtcNow().UtcDateTime.AddMinutes(5))));
            Assert.That((money.BidsOut, money.Left, money.PlacesLeft, money.HighestNextBid), Is.EqualTo((100, 500, 2, 490)));
        }
    }

    [Test]
    public async Task Bid_SaysWhyItIsRefused()
    {
        await StartDraft(teamSize: 2);
        await Bid(CapA, P1, 100);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Refusal(() => Bid(CapB, P1, 105)), Is.EqualTo("The lowest bid on this player is 110 now"));
            Assert.That(await Refusal(() => Bid(CapA, P1, 200)), Is.EqualTo("Team1 already has the highest bid on this player"));
            Assert.That(await Refusal(() => Bid(CapA, P2, 10)), Is.EqualTo("Team1 has no place left: its players and open bids fill them all"));
            Assert.That(await Refusal(() => Bid(CapB, P2, 601)), Does.StartWith("Team2 can bid 600 at most"));
            Assert.That(await Refusal(() => Bid(CapB, NotSignedUp, 10)), Is.EqualTo("This player has not signed up"));
            Assert.That(await Refusal(() => Bid(CapB, CapA, 10)), Is.EqualTo("This player is already on a team"));
            Assert.That(await Refusal(() => Bid(P2, P3, 10)), Is.EqualTo("You are not a captain of this season"));
            Assert.That(await Refusal(() => Bid(CapB, P2, 10, by: CapA)), Does.StartWith("You cannot bid on behalf of another captain"));
            Assert.That(await Refusal(() => Bid(P2, P3, 10, by: Staff)), Is.EqualTo("Team not found"));
            _time.Advance(TimeSpan.FromMinutes(5));
            // Sold at once: the bid doesn't wait for the job
            Assert.That(await Refusal(() => Bid(CapB, P1, 200)), Is.EqualTo("This player is already on a team"));
            Assert.That((await _teams.GetTeams(SeasonID))[0].Players.Single().WinningBid, Is.EqualTo(100));
        }
    }

    [Test]
    public async Task Bid_ByStaffForACaptain_IsTheCaptains()
    {
        await StartDraft();

        await Bid(CapB, P1, 40, by: Staff);

        var board = await Board();
        Assert.That(board.Players.Single(p => p.PersonID == P1).TeamID, Is.EqualTo(board.Teams.Single(t => t.CaptainID == CapB).TeamID));
    }

    [Test]
    public async Task SellDue_GivesThePlayerToTheHighestBid_WithItsPrice()
    {
        await StartDraft();
        await Bid(CapA, P1, 100);
        await Bid(CapB, P1, 110);
        await Bid(CapA, P2, 10);
        _time.Advance(TimeSpan.FromSeconds(299));
        var early = await _service.SellDueAsync();
        _time.Advance(TimeSpan.FromSeconds(1));

        var sold = await _service.SellDueAsync();

        var teams = await _teams.GetTeams(SeasonID);
        using (Assert.EnterMultipleScope())
        {
            Assert.That((early, sold), Is.EqualTo((0, 2)));
            Assert.That(teams.SelectMany(t => t.Players.Select(p => (t.Captain.PersonID, p.PersonID, p.WinningBid))),
                Is.EquivalentTo(new[] { (CapB, P1, (int?)110), (CapA, P2, (int?)10) }));
            Assert.That((await Board()).Teams.Single(t => t.CaptainID == CapB).Spent, Is.EqualTo(110));
            Assert.That(await _service.SellDueAsync(), Is.Zero);
        }
    }

    [Test]
    public async Task Unlocked_TheOpenBidsWait_AndTheirTimeStartsOverOnceLocked()
    {
        await StartDraft();
        await Bid(CapA, P1, 100);
        await _teams.LockCaptains(SeasonID, @lock: false);
        _time.Advance(TimeSpan.FromHours(1));
        var refused = await Refusal(() => Bid(CapB, P1, 200));
        var sold = await _service.SellDueAsync();
        await _teams.LockCaptains(SeasonID, @lock: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(refused, Is.EqualTo("The draft has not started: the captains are not locked yet"));
            Assert.That(sold, Is.Zero);
            Assert.That((await Board()).Players.Single(p => p.PersonID == P1).EndsAt, Is.EqualTo(_time.GetUtcNow().UtcDateTime.AddMinutes(5)));
        }
    }

    [Test]
    public async Task LockedAgainWhileLocked_TheOpenBidsKeepTheirTime()
    {
        await StartDraft();
        await Bid(CapA, P1, 100);
        var ends = _time.GetUtcNow().UtcDateTime.AddMinutes(5);
        _time.Advance(TimeSpan.FromMinutes(4));

        await _teams.LockCaptains(SeasonID, @lock: true);

        Assert.That((await Board()).Players.Single(p => p.PersonID == P1).EndsAt, Is.EqualTo(ends));
    }

    private Task Pick(int captain, int player)
        => _teams.AddPlayerToTeam(new AddPlayerToTeamRequestDto { SeasonID = SeasonID, CaptainID = captain, PersonID = player }, Staff);

    private Task Remove(int captain, int player)
        => _teams.RemovePlayerFromTeam(new RemovePlayerFromTeamRequestDto { SeasonID = SeasonID, CaptainID = captain, PersonID = player });

    [Test]
    public async Task RemovingAPick_EndsTheBidding_WhenNoOneCanBidOnWhoIsLeft()
    {
        await StartDraft(teamSize: 2, locked: false);
        await _service.SetValuesAsync(SeasonID, [.. new[] { CapA, P1, P2, P3 }.Select(p => new PlayerValueDto { PersonID = p, Value = 400 })]);
        await _teams.LockCaptains(SeasonID, @lock: true);
        // Every team full, for no money; then a free place its captain hasn't the money to fill
        await Pick(CapA, P1);
        await Pick(CapB, P2);
        await Remove(CapA, P1);

        var board = await Board();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((board.Stage, board.BiddingEnded, board.OnDeckCaptainID), Is.EqualTo((BidDraftStage.PickingTheRest, true, (int?)CapA)));
            Assert.That(await Refusal(() => _service.EndBiddingAsync(SeasonID, ended: false)), Does.StartWith("No team can bid on a player that is left"));
        }
    }

    [Test]
    public async Task RemovingAPick_OpensTheBiddingAgain_WhenSomeoneCan()
    {
        await StartDraft(teamSize: 2);
        await Pick(CapA, P1);
        await Pick(CapB, P2);
        var full = (await Board()).Stage;

        await Remove(CapA, P1);

        Assert.That((full, (await Board()).Stage), Is.EqualTo((BidDraftStage.PickingTheRest, BidDraftStage.Bidding)));
    }

    /// <summary>How many times the last change said the bidding ended or opened (its events are kept: nothing sends them here).</summary>
    private int TimesToldOfTheBidding()
        => ((IHasDomainEvents)Context.ChangeTracker.Entries<BidDraft>().Single().Entity).DomainEvents.OfType<BiddingEndedChanged>().Count();

    [TestCase(false)]
    [TestCase(true)]
    public async Task APickRemovedOrMoved_ThatOpensTheBiddingAgain_SaysSo(bool moved)
    {
        await StartDraft(teamSize: 2);
        await Pick(CapA, P1);
        await Pick(CapB, P2);

        await (moved ? Move(CapA, CapB, P1) : Remove(CapA, P1));

        var told = TimesToldOfTheBidding();
        Assert.That(((await Board()).Stage, told), Is.EqualTo((BidDraftStage.Bidding, 1)));
    }

    private Task Move(int from, int to, int player) => _teams.MovePlayerToTeam(new MovePlayerToTeamRequestDto
    {
        SeasonID = SeasonID, PreviousCaptainID = from, NewCaptainID = to, PersonID = player, RoundNumber = 1,
    });

    /// <summary>Cap A buys P1 for 300, and the bidding ends: by itself, as P2 and P3 are worth more than either captain can pay then, or by staff first.</summary>
    private async Task EndedAfterASale(bool byStaff)
    {
        await StartDraft(locked: false);
        await _service.SetValuesAsync(SeasonID, [new PlayerValueDto { PersonID = CapB, Value = 200 },
            new PlayerValueDto { PersonID = P2, Value = 500 }, new PlayerValueDto { PersonID = P3, Value = byStaff ? 100 : 500 }]);
        await _teams.LockCaptains(SeasonID, @lock: true);
        await Bid(CapA, P1, 300);
        _time.Advance(TimeSpan.FromMinutes(5));
        await _service.SellDueAsync();
        if (byStaff)
            await _service.EndBiddingAsync(SeasonID, ended: true);
        Assert.That((await Board()).Stage, Is.EqualTo(BidDraftStage.PickingTheRest));
    }

    [TestCase(false, false, BidDraftStage.Bidding)]
    [TestCase(true, false, BidDraftStage.Bidding)]
    [TestCase(false, true, BidDraftStage.PickingTheRest)]
    [TestCase(true, true, BidDraftStage.PickingTheRest)]
    public async Task ABoughtPlayerTakenOffATeam_OpensBiddingThatEndedByItself_NotWhatStaffEnded(bool moved, bool byStaff, BidDraftStage expected)
    {
        await EndedAfterASale(byStaff);

        await (moved ? Move(CapA, CapB, P1) : Remove(CapA, P1));

        Assert.That((await Board()).Stage, Is.EqualTo(expected));
    }

    [Test]
    public async Task APlayerPickedForNoMoneyTakenOff_LeavesTheBiddingEnded()
    {
        await EndedAfterASale(byStaff: false);
        await Pick(CapA, P2);

        await Remove(CapA, P2);

        Assert.That((await Board()).Stage, Is.EqualTo(BidDraftStage.PickingTheRest));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task WhilePaused_ABoughtPlayerWhoseTeamGoes_OrTheyLeave_OpensTheBiddingOnceLocked(bool teamGoes)
    {
        await EndedAfterASale(byStaff: false);
        await _teams.LockCaptains(SeasonID, @lock: false);

        await (teamGoes ? _teams.RemoveCaptain(new RemoveCaptainDto { SeasonID = SeasonID, PersonID = CapA }) : Remove(CapA, P1));
        await _teams.LockCaptains(SeasonID, @lock: true);

        Assert.That((await Board()).Stage, Is.EqualTo(BidDraftStage.Bidding));
    }

    /// <summary>Staff add a player to a team of the season: a roster change, which ends the draft for good (<see cref="RosterRules"/>).</summary>
    private async Task StaffAddsAPlayer()
    {
        var team = await Context.Teams.WithRoster().FirstAsync(t => t.SeasonID == SeasonID && t.Captain.UserID == CapB);
        team.Join(P3, RosterJoin.AddedByStaff, _time.GetUtcNow().UtcDateTime);
        await Context.SaveChangesAsync();
    }

    [Test]
    public async Task WhenTheDraftIsOver_ThroughARosterChange_TheJobEndsTheBiddingForGood_TakesTheOpenBidsAway_AndSaysSo()
    {
        await StartDraft();
        await Bid(CapA, P1, 100);
        await StaffAddsAPlayer();

        await _service.SellDueAsync();

        var board = await Board();
        var draft = Context.ChangeTracker.Entries<BidDraft>().Single().Entity;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(board.Players.Select(p => p.HighestBid), Is.All.Null);
            Assert.That(board.Stage, Is.Not.EqualTo(BidDraftStage.Bidding));
            Assert.That(board.BiddingEnded, Is.True);
            Assert.That(((IHasDomainEvents)draft).DomainEvents.OfType<DraftBidsClosed>().Count(), Is.EqualTo(1));
        }
    }

    [Test]
    public async Task WhenTheDraftIsOver_ABidIsRefusedAsOver_AndStaffCannotOpenTheBiddingAgain()
    {
        await StartDraft();
        await Bid(CapA, P1, 100);
        await StaffAddsAPlayer();

        var bid = await Refusal(() => Bid(CapB, P2, 10));
        var reopen = await Refusal(() => _service.EndBiddingAsync(SeasonID, ended: false));
        var left = (await Board()).Players.Select(p => p.HighestBid);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(bid, Is.EqualTo("The bidding is over"));
            Assert.That(reopen, Is.EqualTo(TeamService.DraftOver));
            Assert.That(left, Is.All.Null);
        }
    }

    [Test]
    public async Task LockCaptains_SaysWhatDoesNotFit_InNumbers_AndLocksAllTheSame()
    {
        await StartDraft(locked: false);

        var warnings = await _teams.LockCaptains(SeasonID, @lock: true);
        var unlocking = await _teams.LockCaptains(SeasonID, @lock: false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(warnings, Is.EqualTo(NotFitting));
            Assert.That(unlocking, Is.Empty);
            Assert.That((await Board()).Stage, Is.EqualTo(BidDraftStage.Waiting));
        }
        var again = await _teams.LockCaptains(SeasonID, @lock: true);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(again, Is.Not.Empty);
            Assert.That((await Board()).Stage, Is.EqualTo(BidDraftStage.Bidding));
        }
    }

    [Test]
    public async Task LockCaptains_WithEveryPlaceFillableAndEveryCaptainValued_SaysNothing()
    {
        await StartDraft(teamSize: 2, locked: false);
        await _service.SetValuesAsync(SeasonID, [new PlayerValueDto { PersonID = CapA, Value = 100 }, new PlayerValueDto { PersonID = CapB, Value = 100 }]);

        Assert.That(await _teams.LockCaptains(SeasonID, @lock: true), Is.Empty);
    }

    [Test]
    public async Task AddCaptain_WhilePaused_TakesTheBidOnThemAway()
    {
        await StartDraft();
        await Bid(CapA, P1, 100);
        await _teams.LockCaptains(SeasonID, @lock: false);

        await _teams.AddCaptain(new CaptainPlacementDto { SeasonID = SeasonID, PersonID = P1, OrderNumber = 3 }, resortOnly: false);

        var board = await Board();
        Assert.That((board.Players.Single(p => p.PersonID == P1).HighestBid, board.Teams.Single(t => t.CaptainID == CapA).BidsOut), Is.EqualTo(((int?)null, 0)));
    }

    [Test]
    public async Task RemoveCaptain_WhilePaused_TakesTheTeamsBidWithIt()
    {
        await StartDraft();
        await Bid(CapA, P1, 100);
        await _teams.LockCaptains(SeasonID, @lock: false);

        await _teams.RemoveCaptain(new RemoveCaptainDto { SeasonID = SeasonID, PersonID = CapA });

        Assert.That((await Board()).Players.Single(p => p.PersonID == P1).HighestBid, Is.Null);
    }

    [Test]
    public async Task WhileBidding_ACaptainCantPick_AndNoOneTakesAPlayerWithABid()
    {
        await StartDraft();
        await Bid(CapA, P1, 100);
        Task Pick(int captain, int player, int by) => _teams.AddPlayerToTeam(new AddPlayerToTeamRequestDto { SeasonID = SeasonID, CaptainID = captain, PersonID = player }, by);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await _teams.OnDeck(SeasonID, CancellationToken.None), Is.Null);
            Assert.That(await Refusal(() => Pick(CapA, P2, CapA)), Is.EqualTo("The players are up for bids: bid on this player instead"));
            Assert.That(await Refusal(() => Pick(CapB, P1, Staff)), Is.EqualTo("There is an open bid on this player"));
        }
        // Staff may place a player any time, as in a snake draft
        await Pick(CapB, P2, Staff);
        Assert.That((await _teams.GetTeams(SeasonID))[1].Players.Single().WinningBid, Is.Null);
    }

    [Test]
    public async Task EndBidding_TheCaptainWithTheMostMoneyPicksThePlayersLeftFirst()
    {
        await StartDraft(locked: false);
        await _service.SetValuesAsync(SeasonID, [new PlayerValueDto { PersonID = CapA, Value = 200 }]);
        await _teams.LockCaptains(SeasonID, @lock: true);
        await Bid(CapA, P1, 100);
        var open = await Refusal(() => _service.EndBiddingAsync(SeasonID, ended: true));
        await _service.RemoveBidAsync(SeasonID, P1);
        var none = await Refusal(() => _service.RemoveBidAsync(SeasonID, P1));

        await _service.EndBiddingAsync(SeasonID, ended: true);
        var ended = await Board();
        await _teams.AddPlayerToTeam(new AddPlayerToTeamRequestDto { SeasonID = SeasonID, CaptainID = CapB, PersonID = P1 }, CapB);
        var picked = await Board();
        await _service.EndBiddingAsync(SeasonID, ended: false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(open, Does.StartWith("There are open bids"));
            Assert.That(none, Is.EqualTo("There is no open bid on this player"));
            Assert.That((ended.Stage, ended.OnDeckCaptainID, ended.BiddingEnded), Is.EqualTo((BidDraftStage.PickingTheRest, (int?)CapB, true)));
            Assert.That(picked.OnDeckCaptainID, Is.EqualTo(CapA));
            Assert.That((await Board()).Stage, Is.EqualTo(BidDraftStage.Bidding));
        }
    }

    [Test]
    public async Task MovePlayer_ToATeamThatCantAffordThem_IsRefused()
    {
        await StartDraft(teamSize: 2, locked: false);
        await _service.SetValuesAsync(SeasonID, [new PlayerValueDto { PersonID = CapB, Value = 500 }]);
        await _teams.LockCaptains(SeasonID, @lock: true);
        await Bid(CapA, P1, 300);
        _time.Advance(TimeSpan.FromMinutes(5));
        await _service.SellDueAsync();
        Context.ChangeTracker.Clear();

        var refused = await Refusal(() => _teams.MovePlayerToTeam(new MovePlayerToTeamRequestDto
        {
            SeasonID = SeasonID, PreviousCaptainID = CapA, NewCaptainID = CapB, PersonID = P1, RoundNumber = 1,
        }));

        Assert.That(refused, Is.EqualTo("That team can't afford this player, bought for 300"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task CopyingAnotherSeasonsTeams_StartsTheDraftOver(bool ended)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        (await Context.Seasons.SingleAsync()).ScheduleSeeded(now.AddDays(-20), now.AddDays(-1), now, now.AddDays(5), now.AddDays(60));
        Context.Seasons.Add(Season.Seed(seasonName: "S2", seasonID: 2));
        await Context.SaveChangesAsync();
        await StartDraft();
        if (ended)
            await _service.EndBiddingAsync(SeasonID, ended: true);
        else
            await Bid(CapA, P1, 100);
        await _teams.LockCaptains(SeasonID, @lock: false);
        Context.ChangeTracker.Clear();
        _locks.ClearReceivedCalls();
        var organizer = new EventOrganizerService(Context, _time, _locks);
        var season = (await organizer.GetSeason(SeasonID))!;
        season.PublicAt = now.AddDays(-30);
        season.CopyFromSeasonID = 2;
        season.CopyTeams = true;

        await organizer.UpsertSeason(season);

        var board = await Board();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(board.Teams, Is.Empty);
            Assert.That(board.Players.Select(p => p.HighestBid), Is.All.Null);
            Assert.That(board.BiddingEnded, Is.False);
            await _locks.Received(1).LockSeasonRowAsync(SeasonID, Arg.Any<CancellationToken>());
        }
    }

    [Test]
    public async Task TheLiveDraft_ComesWithItsBids_ASnakesWithout()
    {
        var snake = await _teams.GetBidDraft(SeasonID);
        await StartDraft();
        await Bid(CapA, P1, 100);

        var pushed = (DraftLiveDto)(await new LiveSnapshots(_teams, null!, null!, null!, null!, null!, null!, null!).For(LiveTopics.Draft(SeasonID), SeasonViewer.Public))!;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(snake, Is.Null);
            Assert.That(pushed.Bids!.Players.Single(p => p.PersonID == P1).HighestBid, Is.EqualTo(100));
        }
    }

    [Test]
    public async Task SellDue_ToATeamWhosePlayerIsOnAnotherByThen_TakesTheBidAway()
    {
        await StartDraft();
        await Bid(CapA, P1, 100);
        // Put on the other team past the service (which refuses a player with a bid on them)
        (await Context.Teams.Include(t => t.TeamPlayers).Include(t => t.Captain).SingleAsync(t => t.Captain.UserID == CapB)).Draft(P1);
        await Context.SaveChangesAsync();
        _time.Advance(TimeSpan.FromMinutes(5));

        var sold = await _service.SellDueAsync();

        Context.ChangeTracker.Clear();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(sold, Is.Zero);
            Assert.That((await Context.BidDrafts.Include(d => d.Players).SingleAsync()).Players, Is.Empty);
        }
    }

    [Test]
    public async Task AStaffPick_OrMove_CantGoPastTheTeamsPlaces()
    {
        await StartDraft(teamSize: 2, extraPicks: 0);
        await Bid(CapA, P1, 100);
        Task Pick(int captain, int player) => _teams.AddPlayerToTeam(new AddPlayerToTeamRequestDto { SeasonID = SeasonID, CaptainID = captain, PersonID = player }, Staff);
        var pick = await Refusal(() => Pick(CapA, P2));
        await Pick(CapB, P2);
        Context.ChangeTracker.Clear();
        var move = await Refusal(() => _teams.MovePlayerToTeam(new MovePlayerToTeamRequestDto
        {
            SeasonID = SeasonID, PreviousCaptainID = CapB, NewCaptainID = CapA, PersonID = P2, RoundNumber = 1,
        }));

        const string full = "That team has no place left: its players and open bids fill them all";
        Assert.That((pick, move), Is.EqualTo((full, full)));
    }

    [Test]
    public async Task ChangesThatNoLongerFitWhatWasBought_AreRefused()
    {
        await StartDraft();
        await Bid(CapA, P1, 300);
        await _teams.LockCaptains(SeasonID, @lock: false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Refusal(() => _service.SetSettingsAsync(SeasonID, new DraftSettingsDto { DraftType = DraftType.Bid, Budget = 200 })),
                Is.EqualTo("What the teams have bought and bid already doesn't fit those settings"));
            Assert.That(await Refusal(() => _service.SetValuesAsync(SeasonID, [new PlayerValueDto { PersonID = CapA, Value = 400 }])),
                Is.EqualTo("What has been bought and bid already doesn't fit that value"));
        }
    }

    [Test]
    public async Task TheBidding_EndsByItself_OnceTheLastPlayerIsSold()
    {
        await StartDraft();
        await Bid(CapA, P1, 10);
        await Bid(CapA, P2, 10);
        await Bid(CapB, P3, 10);
        _time.Advance(TimeSpan.FromMinutes(5));

        await _service.SellDueAsync();

        var board = await Board();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((board.Stage, board.BiddingEnded), Is.EqualTo((BidDraftStage.Over, true)));
            Assert.That(await Refusal(() => _service.EndBiddingAsync(SeasonID, ended: false)), Is.EqualTo(TeamService.DraftOver), "Everyone is on a team");
        }
    }

    [Test]
    public async Task PausingOrEnding_SellsWhatIsDueFirst()
    {
        await StartDraft();
        await Bid(CapA, P1, 100);
        _time.Advance(TimeSpan.FromMinutes(5));
        await _teams.LockCaptains(SeasonID, @lock: false);
        var paused = (await _teams.GetTeams(SeasonID))[0].Players.Count;
        await _teams.LockCaptains(SeasonID, @lock: true);
        await Bid(CapB, P2, 100);
        _time.Advance(TimeSpan.FromMinutes(5));

        await _service.EndBiddingAsync(SeasonID, ended: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(paused, Is.EqualTo(1));
            Assert.That((await _teams.GetTeams(SeasonID))[1].Players.Single().WinningBid, Is.EqualTo(100));
        }
    }

    [Test]
    public async Task OneSeasonThatFails_DoesNotKeepAnotherFromItsSales()
    {
        await StartDraft();
        await Bid(CapA, P1, 100);
        var bad = Season.Seed(seasonName: "Bad", seasonID: 0);
        Context.Seasons.Add(bad);
        await Context.SaveChangesAsync();
        await _service.SetSettingsAsync(bad.SeasonID, BidSettings());
        var badTeam = Team.Drafted(bad.SeasonID, "Bad", CapB, 1);
        Context.Teams.Add(badTeam);
        await Context.SaveChangesAsync();
        var badDraft = await Context.BidDrafts.Include(d => d.Players).SingleAsync(d => d.SeasonID == bad.SeasonID);
        badDraft.Bid(badTeam, [badTeam], P3, 10, _time.GetUtcNow().UtcDateTime);
        await Context.SaveChangesAsync();
        _time.Advance(TimeSpan.FromMinutes(5));
        _locks.LockSeasonRowAsync(bad.SeasonID, Arg.Any<CancellationToken>()).Returns(Task.FromException(new TimeoutException("Down")));

        var failed = await Assert.ThrowsAsync<AggregateException>(() => _service.SellDueAsync());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(failed!.InnerExceptions.Single().InnerException, Is.InstanceOf<TimeoutException>());
            Assert.That((await _teams.GetTeams(SeasonID))[0].Players.Single().WinningBid, Is.EqualTo(100));
        }
    }

    [Test]
    public async Task AnotherDraftType_ClearsTheValuesAndTheBids()
    {
        await StartDraft();
        await Bid(CapA, P1, 100);
        await _teams.LockCaptains(SeasonID, @lock: false);
        await _service.SetValuesAsync(SeasonID, [new PlayerValueDto { PersonID = CapB, Value = 50 }]);

        await _service.SetSettingsAsync(SeasonID, new DraftSettingsDto { DraftType = DraftType.Snake });
        await _service.SetSettingsAsync(SeasonID, BidSettings());

        Assert.That((await Board()).Players.Select(p => (p.Value, p.HighestBid)), Is.All.EqualTo(((int?)null, (int?)null)));
    }

    [Test]
    public async Task OnceEnded_NoOneBids_AndTheHelperSuggestsNoOneWhileTheyDid()
    {
        await StartDraft();
        var helped = await new DraftHelperService(Context, null!).SuggestAsync(SeasonID);
        await _service.EndBiddingAsync(SeasonID, ended: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(helped, Is.Null, "No one is on deck while the players are up for bids");
            Assert.That(await Refusal(() => Bid(CapA, P1, 10)), Is.EqualTo("The bidding is over"));
        }
    }

    [Test]
    public async Task AnImportedSeason_KeepsItsDraftType()
    {
        var imported = Season.Imported("a/b", "Old", 1, null, null, null, SeasonFormat.LeagueSeason);
        Context.Seasons.Add(imported);
        await Context.SaveChangesAsync();

        Assert.That(await Refusal(() => _service.SetSettingsAsync(imported.SeasonID, BidSettings())), Does.StartWith("That season was imported"));
    }

    [Test]
    public async Task PlayerUp_IsThePlayersNameAndLowestBid_WhileTheyAreOnNoTeam()
    {
        var snake = await _service.PlayerUpAsync(SeasonID, P1);
        await StartDraft();
        await Bid(CapA, P1, 100);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(snake, Is.Null);
            Assert.That(await _service.PlayerUpAsync(SeasonID, P1), Is.EqualTo(("User3", 110)));
            Assert.That(await _service.PlayerUpAsync(SeasonID, P2), Is.EqualTo(("User4", 10)));
            Assert.That(await _service.PlayerUpAsync(SeasonID, CapA), Is.Null, "On a team");
            Assert.That(await _service.PlayerUpAsync(SeasonID, NotSignedUp), Is.Null);
        }
    }

    [Test]
    public async Task TheBoard_IsOver_OnceNoOneIsLeft()
    {
        await StartDraft();
        foreach (var player in new[] { P1, P2, P3 })
            await _teams.AddPlayerToTeam(new AddPlayerToTeamRequestDto { SeasonID = SeasonID, CaptainID = CapA, PersonID = player }, Staff);

        Assert.That((await Board()).Stage, Is.EqualTo(BidDraftStage.Over));
    }

    [Test]
    public async Task TheDashboard_AsksForTheCaptainsValues_InABidDraft()
    {
        var now = _time.GetUtcNow().UtcDateTime;
        await StartDraft(locked: false);
        (await Context.Seasons.SingleAsync()).ScheduleSeeded(now.AddDays(-20), now.AddDays(-1), now, now.AddDays(5), now.AddDays(60));
        await Context.SaveChangesAsync();
        async Task<SeasonCheckDto> Check() => (await new SeasonDashboardService(Context, _time).GetAsync(SeasonID))!.Checklist
            .Single(c => c.Title == "Every captain has a value for the bid draft");
        await _service.SetValuesAsync(SeasonID, [new PlayerValueDto { PersonID = CapA, Value = 200 }]);
        var one = await Check();
        await _service.SetValuesAsync(SeasonID, [new PlayerValueDto { PersonID = CapB, Value = 0 }]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((one.Done, one.Detail), Is.EqualTo((false, "1 without a value")));
            Assert.That((await Check()).Done, Is.True);
        }
    }
}
