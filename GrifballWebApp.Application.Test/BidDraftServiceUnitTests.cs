using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Draft;
using GrifballWebApp.Application.EventOrganizer;
using GrifballWebApp.Application.Live;
using GrifballWebApp.Application.Queries;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Application.Signups;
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
    private static readonly int[] Pool = [P1, P2, P3];
    private static readonly string[] NotFitting = ["3 players for 6 places."];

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

    private static DraftSettingsDto BidSettings(int teamSize = 4) => new() { DraftType = DraftType.Bid, TeamSize = teamSize };

    /// <summary>A bid draft with captains 1 and 2, locked unless told otherwise.</summary>
    private async Task StartDraft(int teamSize = 4, bool locked = true)
    {
        await _service.SetSettingsAsync(SeasonID, BidSettings(teamSize));
        await _teams.AddCaptain(new CaptainPlacementDto { SeasonID = SeasonID, PersonID = CapA, OrderNumber = 1 }, resortOnly: false);
        await _teams.AddCaptain(new CaptainPlacementDto { SeasonID = SeasonID, PersonID = CapB, OrderNumber = 2 }, resortOnly: false);
        if (locked)
            await _teams.LockCaptains(SeasonID, @lock: true);
    }

    private Task<string> Bid(int captain, int player, int amount, int? by = null)
        => _service.BidAsync(SeasonID, new PlaceBidDto { PersonID = player, Amount = amount, CaptainID = captain }, by ?? captain);

    /// <summary>Staff type <paramref name="captain"/>'s team's money; null: an emptied box.</summary>
    private async Task Money(int captain, int? money)
    {
        var team = await Context.Teams.AsNoTracking().Where(t => t.SeasonID == SeasonID && t.Captain.UserID == captain).Select(t => t.TeamID).SingleAsync();
        await _service.SetMoneyAsync(SeasonID, [new TeamMoneyDto { TeamID = team, Money = money }]);
    }

    private Task Value(int player, int? value) => _service.SetValuesAsync(SeasonID, [new PlayerValueDto { PersonID = player, Value = value }]);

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
    public async Task SetValues_AreTheLowestBids_NeverACaptains_AndAreRefusedOnceLocked()
    {
        await StartDraft(locked: false);

        await Value(P1, 50);
        var board = await Board();
        var tooHigh = await Refusal(() => Value(P1, 581));
        var stranger = await Refusal(() => Value(NotSignedUp, 10));
        var captain = await Refusal(() => Value(CapA, 10));
        await _teams.LockCaptains(SeasonID, @lock: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(board.Players.Single(p => p.PersonID == P1).LowestBid, Is.EqualTo(50));
            Assert.That(board.Players.Select(p => p.PersonID), Is.EqualTo(Pool));
            Assert.That(board.Stage, Is.EqualTo(BidDraftStage.Waiting));
            Assert.That(tooHigh, Is.EqualTo("A player's value is 0 to 580"));
            Assert.That(stranger, Is.EqualTo("This player has not signed up"));
            Assert.That(captain, Is.EqualTo("A captain has no value: set their team's money instead"));
            Assert.That(await Refusal(() => _service.SetValuesAsync(SeasonID, [])), Is.EqualTo(BidDraftService.CaptainsAreLocked));
        }
    }

    [Test]
    public async Task SetMoney_IsTheTeams_UntilTheCaptainsAreLocked_AndTheOthersFollowTheSeasonsAmount()
    {
        await StartDraft(locked: false);
        await Money(CapA, 380);
        await _service.SetSettingsAsync(SeasonID, new DraftSettingsDto { DraftType = DraftType.Bid, Budget = 500 });
        var board = await Board();
        var noTeam = await Refusal(() => _service.SetMoneyAsync(SeasonID, [new TeamMoneyDto { TeamID = 77, Money = 1 }]));
        var less = await Refusal(() => Money(CapA, -1));
        await _teams.LockCaptains(SeasonID, @lock: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(board.Teams.Select(t => (t.CaptainName, t.Budget, t.TypedMoney, t.CheckMoney)), Is.EquivalentTo(new[] { ("User1", 380, (int?)380, false), ("User2", 500, null, false) }));
            Assert.That(noTeam, Is.EqualTo("Team not found"));
            Assert.That(less, Is.EqualTo("A team's money is 0 to 1000000"));
            Assert.That(await Refusal(() => Money(CapA, 400)), Is.EqualTo(BidDraftService.CaptainsAreLocked));
            Assert.That(await Refusal(() => Money(CapA, null)), Is.EqualTo(BidDraftService.CaptainsAreLocked));
            Assert.That(await Refusal(() => Money(CapB, 500)), Is.EqualTo(BidDraftService.CaptainsAreLocked), "The season's amount typed is that number from then on, a change");
        }
    }

    [Test]
    public async Task ThePlayersNoTeamCanPayFor_AreNamedBeforeLocking()
    {
        await StartDraft(teamSize: 2, locked: false);
        await Value(P1, 400);
        await Value(P2, 350);
        await Value(P3, 300);
        await Money(CapA, 300);
        await Money(CapB, 320);
        const string named = "No team can pay for User3 (400), User4 (350): the most a team can bid is 320.";

        var board = await Board();
        var warnings = await _teams.LockCaptains(SeasonID, @lock: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(board.BeforeLocking, Does.Contain(named));
            Assert.That(warnings, Does.Contain(named));
        }
    }

    [Test]
    public async Task APickForACaptainsTurn_IsRefusedOnceTheTurnHasPassed_StaffsToo()
    {
        await StartDraft(teamSize: 2);
        await _service.EndBiddingAsync(SeasonID, ended: true);
        // As the board's Pick button sends it
        AddPlayerToTeamRequestDto ForTheTurnOf(int captain, int player) => System.Text.Json.JsonSerializer.Deserialize<AddPlayerToTeamRequestDto>(
            $$"""{"seasonID":{{SeasonID}},"captainID":{{captain}},"personID":{{player}},"onDeckOnly":true}""", System.Text.Json.JsonSerializerOptions.Web)!;
        await _teams.AddPlayerToTeam(ForTheTurnOf(CapA, P1), CapA);

        var passed = await Record(() => _teams.AddPlayerToTeam(ForTheTurnOf(CapA, P2), Staff));
        await _service.EndBiddingAsync(SeasonID, ended: false);
        var bidding = await Record(() => _teams.AddPlayerToTeam(ForTheTurnOf(CapB, P3), Staff));

        Assert.That((passed, bidding), Is.EqualTo(("It is User2's turn to pick now", "No one is on deck now")));
    }

    /// <summary>What <paramref name="change"/> was refused with; null: it wasn't.</summary>
    private static async Task<string?> Record(Func<Task> change)
    {
        try
        {
            await change();
            return null;
        }
        catch (TeamServiceException e)
        {
            return e.Message;
        }
    }

    [Test]
    public async Task AChangeOfCaptain_KeepsTheMoney_AndTheBoardAsksStaffToCheckIt_UntilTheySayIt()
    {
        await StartDraft(locked: false);
        await Money(CapA, 380);
        await Pick(CapA, P1);
        await _teams.LockCaptains(SeasonID, @lock: true);
        (await Context.Teams.WithRoster().SingleAsync(t => t.Captain.UserID == CapA)).ChangeCaptain(P1);
        await Context.SaveChangesAsync();

        var changed = (await Board()).Teams.Single(t => t.CaptainID == P1);
        // The amount it has, though the captains are locked: it was checked
        await Money(P1, 380);
        var kept = (await Board()).Teams.Single(t => t.CaptainID == P1);

        Assert.That((changed.Budget, changed.CheckMoney, kept.Budget, kept.CheckMoney), Is.EqualTo((380, true, 380, false)));
    }

    private const int LastSeason = 2;

    /// <summary>The league's bid draft before: Cap B captained with 380, and bought P1 (since traded) for 120, unless another price is given, and P2 for 900.</summary>
    private async Task HadABidDraft(int leagueID = 1, int firstPrice = 120)
    {
        var start = new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc);
        var last = Season.Seed(seasonName: "Spring", seasonID: LastSeason, leagueID: leagueID).WithDates(signupsOpen: start, signupsClose: start, draftStart: start, seasonStart: start, seasonEnd: start.AddMonths(1));
        last.ChooseDraftType(DraftType.Bid, hasPicks: false);
        Context.Seasons.Add(last);
        await Context.SaveChangesAsync();
        var team = Team.Drafted(LastSeason, "Then", CapB, 1);
        var draft = BidDraft.Of(LastSeason);
        Context.AddRange(team, draft);
        await Context.SaveChangesAsync();
        team.SetCaptain(CapB);
        draft.SetMoney(team, 380);
        team.Draft(P1, firstPrice, start);
        team.Draft(P2, 900, start);
        team.Leave(P1, RosterLeave.Traded, start.AddDays(3));
        await Context.SaveChangesAsync();
        // This season drafts after it
        (await Context.Seasons.SingleAsync(s => s.SeasonID == SeasonID)).WithDates(draftStart: start.AddYears(1), seasonStart: start.AddYears(1), seasonEnd: start.AddYears(2));
        await Context.SaveChangesAsync();
    }

    [Test]
    public async Task FillValues_AreHalfOfWhatWasPaidInTheLeaguesLastBidDraft_NeverOverAValueSet()
    {
        await StartDraft(locked: false);
        await HadABidDraft();
        var shown = (await _service.LastBidDraftAsync(SeasonID))!;
        var unchanged = (await Board()).Players.Select(p => p.Value).ToList();
        await Value(P1, 50);

        var filled = (await _service.FillValuesAsync(SeasonID))!;

        var board = await Board();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((shown.SeasonID, shown.SeasonName), Is.EqualTo((LastSeason, "Spring")));
            // Traded since, P1 was bought all the same. The price paid then stands beside the value, half of it
            Assert.That(shown.Prices.Select(p => (p.PersonID, p.Name, p.Price, p.Value)), Is.EqualTo(new[] { (P1, "User3", 120, 60), (P2, "User4", 900, 450) }));
            Assert.That(shown.Money.Select(m => (m.CaptainID, m.Name, m.Money)), Is.EqualTo(new[] { (CapB, "User2", 380) }));
            Assert.That(unchanged, Is.All.Null, "Shown, nothing is saved");
            Assert.That(filled.Prices.Select(p => p.PersonID), Is.EqualTo(new List<int> { P2 }));
            Assert.That(board.Players.Select(p => p.Value), Is.EqualTo(new List<int?> { 50, 450, null }));
            Assert.That(board.Teams.Select(t => t.Budget), Is.All.EqualTo(600), "A captain's money then is only a hint");
        }
        await _teams.LockCaptains(SeasonID, @lock: true);
        Assert.That(await Refusal(() => _service.FillValuesAsync(SeasonID)), Is.EqualTo(BidDraftService.CaptainsAreLocked));
    }

    // Half of the price, down to a whole step of the lowest raise, at least the lowest bid, at most the highest first bid
    [TestCase(250, 10, 10, 120)]
    [TestCase(255, 50, 10, 100)]
    [TestCase(30, 10, 20, 20)]
    [TestCase(2000, 10, 10, 580)]
    public async Task FillValues_RoundHalfThePriceDownToARaise_WithinTheLowestBidAndTheHighestFirstBid(int paid, int raise, int lowest, int value)
    {
        await StartDraft(locked: false);
        await _service.SetSettingsAsync(SeasonID, new DraftSettingsDto { DraftType = DraftType.Bid, MinimumRaise = raise, MinimumBid = lowest });
        await HadABidDraft(firstPrice: paid);

        var filled = (await _service.FillValuesAsync(SeasonID))!;

        var price = filled.Prices.Single(p => p.PersonID == P1);
        Assert.That((price.Price, price.Value, (await Board()).Players.Single(p => p.PersonID == P1).Value), Is.EqualTo((paid, value, (int?)value)));
    }

    [Test]
    public async Task LastBidDraft_IsNone_OfAnotherLeagueOrASnakeSeason()
    {
        var snake = await Refusal(() => _service.LastBidDraftAsync(SeasonID));
        await StartDraft(locked: false);
        await HadABidDraft(leagueID: 3);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(snake, Is.EqualTo(BidDraftService.NotABidDraft));
            Assert.That(await _service.LastBidDraftAsync(SeasonID), Is.Null);
            Assert.That(await _service.FillValuesAsync(SeasonID), Is.Null);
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
    public async Task Bid_WhoseTimeRunsOutWhileItWaitsForTheLock_IsRefused()
    {
        await StartDraft();
        await Bid(CapA, P1, 100);
        _time.Advance(TimeSpan.FromSeconds(299));
        _locks.LockSeasonRowAsync(SeasonID, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            return Task.CompletedTask;
        });

        Assert.That(await Refusal(() => Bid(CapB, P1, 200)), Is.EqualTo("The bidding on this player is over"));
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
        await _service.SetValuesAsync(SeasonID, [.. Pool.Select(p => new PlayerValueDto { PersonID = p, Value = 400 })]);
        await Money(CapA, 200);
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
        await Money(CapB, 400);
        await _service.SetValuesAsync(SeasonID, [new PlayerValueDto { PersonID = P2, Value = 500 }, new PlayerValueDto { PersonID = P3, Value = byStaff ? 100 : 500 }]);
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
    public async Task WhenAGameIsReported_TheBiddingEndsForGood_AndTheOpenBidsGo()
    {
        await StartDraft();
        await Bid(CapA, P1, 100);
        var teams = await Context.Teams.Where(t => t.SeasonID == SeasonID).OrderBy(t => t.TeamID).Select(t => t.TeamID).ToListAsync();
        var match = SeasonMatch.Seed(SeasonID, teams[0], teams[1]);
        Context.SeasonMatches.Add(match);
        await Context.SaveChangesAsync();
        await _service.SellDueAsync();
        var scheduled = (await Board()).Stage;
        match.AddGame(Domain.Halo.Match.Seed(Guid.NewGuid()), 1);
        await Context.SaveChangesAsync();

        await _service.SellDueAsync();

        var board = await Board();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(scheduled, Is.EqualTo(BidDraftStage.Bidding), "A match not played yet ends nothing");
            Assert.That((board.Stage, board.BiddingEnded), Is.EqualTo((BidDraftStage.Over, true)));
            Assert.That(board.Players.Select(p => p.HighestBid), Is.All.Null);
        }
    }

    [Test]
    public async Task ADraftThatCameToItsOwnEnd_IsLookedAtOnce_WithNothingToTell()
    {
        await StartDraft(teamSize: 2);
        await Pick(CapA, P1);
        await Pick(CapB, P2);
        await Pick(CapA, P3);
        _locks.ClearReceivedCalls();

        await _service.SellDueAsync();
        await _service.SellDueAsync();

        await _locks.Received(1).LockSeasonRowAsync(SeasonID, Arg.Any<CancellationToken>());
        Assert.That(((IHasDomainEvents)await Context.BidDrafts.SingleAsync()).DomainEvents.OfType<DraftBidsClosed>(), Is.Empty);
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
            Assert.That(reopen, Is.EqualTo(TeamService.DraftOverForGood));
            Assert.That(left, Is.All.Null);
        }
    }

    private Task<PlayerNotice> Withdraw(int player)
        => new SignupsService(Context, _time, _locks).WithdrawSignupByStaff(SeasonID, player, canSignUpAgain: true);

    [Test]
    public async Task AWithdrawnSignup_TakesItsBidAndValueAway_AndFreesTheMoneyAndThePlace()
    {
        await StartDraft(teamSize: 2, locked: false);
        await Value(P1, 50);
        await _teams.LockCaptains(SeasonID, @lock: true);
        await Bid(CapA, P1, 100);

        await Withdraw(P1);

        var board = await Board();
        var team = board.Teams.Single(t => t.CaptainID == CapA);
        var left = await Context.BidDrafts.AsNoTracking().SelectMany(d => d.Players).Select(p => p.UserID).ToListAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((team.BidsOut, team.Left, team.PlacesLeft), Is.EqualTo((0, 600, 1)));
            Assert.That(left, Is.Empty);
            Assert.That(board.Players.Select(p => p.PersonID), Is.EquivalentTo(new[] { P2, P3 }));
            Assert.That(await Bid(CapA, P2, 10), Is.EqualTo("Team1 has the highest bid now: 10"));
        }
    }

    [Test]
    public async Task WithdrawingTheOnlyPlayerLeft_EndsTheBidding()
    {
        await StartDraft(teamSize: 4);
        await Pick(CapA, P1);
        await Pick(CapB, P2);
        await Bid(CapA, P3, 10);

        await Withdraw(P3);

        Assert.That((await Board()).BiddingEnded, Is.True);
    }

    [Test]
    public async Task ASale_IsRefused_OfAPlayerNotSignedUp()
    {
        await StartDraft();
        await Bid(CapA, P1, 100);
        Context.ChangeTracker.Clear();
        Context.SeasonSignups.Remove(await Context.SeasonSignups.SingleAsync(s => s.SeasonID == SeasonID && s.UserID == P1));
        await Context.SaveChangesAsync();
        _time.Advance(TimeSpan.FromMinutes(5));

        var sold = await _service.SellDueAsync();

        var team = (await Board()).Teams.Single(t => t.CaptainID == CapA);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(sold, Is.Zero);
            Assert.That((await _teams.GetTeams(SeasonID)).SelectMany(t => t.Players).Select(p => p.PersonID), Does.Not.Contain(P1));
            Assert.That((team.BidsOut, team.Spent), Is.EqualTo((0, 0)));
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
            Assert.That((await Board()).BeforeLocking, Is.EqualTo(NotFitting));
        }
        var again = await _teams.LockCaptains(SeasonID, @lock: true);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(again, Is.Not.Empty);
            Assert.That((await Board()).Stage, Is.EqualTo(BidDraftStage.Bidding));
            Assert.That((await Board()).BeforeLocking, Is.Empty);
        }
    }

    [Test]
    public async Task LockCaptains_WithEveryPlaceFillable_SaysNothing()
    {
        await StartDraft(teamSize: 2, locked: false);

        Assert.That(await _teams.LockCaptains(SeasonID, @lock: true), Is.Empty);
    }

    [Test]
    public async Task AddCaptain_WhilePaused_TakesTheBidOnThemAndTheirValueAway()
    {
        await StartDraft(locked: false);
        await Value(P1, 50);
        await _teams.LockCaptains(SeasonID, @lock: true);
        await Bid(CapA, P1, 100);
        await _teams.LockCaptains(SeasonID, @lock: false);

        await _teams.AddCaptain(new CaptainPlacementDto { SeasonID = SeasonID, PersonID = P1, OrderNumber = 3 }, resortOnly: false);

        var board = await Board();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(board.Teams.Select(t => (t.CaptainID, t.BidsOut)), Is.EquivalentTo(new[] { (CapA, 0), (CapB, 0), (P1, 0) }));
            Assert.That((await Context.BidDrafts.AsNoTracking().Include(d => d.Players).SingleAsync()).Players, Is.Empty);
        }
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
    public async Task EndBidding_TheTeamWithTheMostMoneyLeftPicksFirst_InTurn_UntilNoOneIsLeft()
    {
        await StartDraft(teamSize: 2, locked: false);
        await Money(CapA, 400);
        await _teams.LockCaptains(SeasonID, @lock: true);
        await Bid(CapA, P1, 100);
        var open = await Refusal(() => _service.EndBiddingAsync(SeasonID, ended: true));
        await _service.RemoveBidAsync(SeasonID, P1);
        var none = await Refusal(() => _service.RemoveBidAsync(SeasonID, P1));
        Task PickOwn(int captain, int player) => _teams.AddPlayerToTeam(new AddPlayerToTeamRequestDto { SeasonID = SeasonID, CaptainID = captain, PersonID = player }, captain);

        await _service.EndBiddingAsync(SeasonID, ended: true);
        var ended = await Board();
        var notTheirs = await Refusal(() => PickOwn(CapA, P1));
        await PickOwn(CapB, P1);
        var second = await Board();
        // Staff pick for a captain who doesn't
        await Pick(CapA, P2);
        var third = await Board();
        // Past the two places a team bids for
        await PickOwn(CapB, P3);
        var over = await Board();
        Context.SeasonSignups.Add(SeasonSignup.Seed(SeasonID, NotSignedUp));
        await Context.SaveChangesAsync();
        var late = await Board();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(open, Does.StartWith("There are open bids"));
            Assert.That(none, Is.EqualTo("There is no open bid on this player"));
            Assert.That(notTheirs, Is.EqualTo("It is not your turn to pick: it is User2's."));
            Assert.That((ended.Stage, ended.OnDeckCaptainID, ended.BiddingEnded), Is.EqualTo((BidDraftStage.PickingTheRest, (int?)CapB, true)));
            Assert.That((second.OnDeckCaptainID, third.OnDeckCaptainID), Is.EqualTo(((int?)CapA, (int?)CapB)));
            Assert.That((over.Stage, over.OnDeckCaptainID), Is.EqualTo((BidDraftStage.Over, (int?)null)));
            Assert.That(over.Teams.Select(t => t.Spent), Is.All.Zero, "The players left cost nothing");
            Assert.That((late.Stage, late.OnDeckCaptainID), Is.EqualTo((BidDraftStage.PickingTheRest, (int?)CapA)), "A late signup joins");
        }
    }

    [Test]
    public async Task EndBidding_CanBeOpenedAgain()
    {
        await StartDraft();
        await _service.EndBiddingAsync(SeasonID, ended: true);

        await _service.EndBiddingAsync(SeasonID, ended: false);

        Assert.That((await Board()).Stage, Is.EqualTo(BidDraftStage.Bidding));
    }

    [Test]
    public async Task ThePlayersLeft_AreNoOnesToPick_OnceTheDraftIsOver()
    {
        await StartDraft();
        await _service.EndBiddingAsync(SeasonID, ended: true);
        await StaffAddsAPlayer();

        var board = await Board();

        Assert.That((board.Stage, board.OnDeckCaptainID), Is.EqualTo((BidDraftStage.Over, (int?)null)));
    }

    [Test]
    public async Task MovePlayer_ToATeamThatCantAffordThem_IsRefused()
    {
        await StartDraft(teamSize: 2, locked: false);
        await Money(CapB, 100);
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
        await StartDraft(teamSize: 2);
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
            Assert.That(await Refusal(() => Money(CapA, 299)), Is.EqualTo("Team1 has spent and bid 300 already: its money can't be less"));
            Assert.That(await Refusal(() => Value(P1, 301)), Is.EqualTo("The highest bid on this player is lower than that value"));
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
    public async Task AFinishedDraftThatCannotBeClosed_IsSaid_WhenTheOthersAreDone()
    {
        await StartDraft();
        await StaffAddsAPlayer();
        _locks.LockSeasonRowAsync(SeasonID, Arg.Any<CancellationToken>()).Returns(Task.FromException(new TimeoutException("Down")));

        var failed = await Assert.ThrowsAsync<AggregateException>(() => _service.SellDueAsync());

        Assert.That(failed!.InnerExceptions.Single().Message, Is.EqualTo("Season 1's bid draft couldn't be closed"));
    }

    [Test]
    public async Task ASeasonDraftedByBids_WithNoRulesSaved_HasTheDefaults()
    {
        (await Context.Seasons.SingleAsync()).ChooseDraftType(DraftType.Bid, hasPicks: false);
        await Context.SaveChangesAsync();

        await _teams.AddCaptain(new CaptainPlacementDto { SeasonID = SeasonID, PersonID = CapA, OrderNumber = 1 }, resortOnly: false);
        await Money(CapA, 380);

        var board = await Board();
        Assert.That((board.Settings.Budget, board.Teams.Single().Budget), Is.EqualTo((600, 380)));
    }

    [Test]
    public async Task AnotherDraftType_ClearsTheValues_TheBids_AndTheTeamsMoney()
    {
        await StartDraft();
        await Bid(CapA, P1, 100);
        await _teams.LockCaptains(SeasonID, @lock: false);
        await Value(P2, 50);
        await Money(CapB, 380);

        await _service.SetSettingsAsync(SeasonID, new DraftSettingsDto { DraftType = DraftType.Snake });
        await _service.SetSettingsAsync(SeasonID, BidSettings());

        var board = await Board();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(board.Players.Select(p => (p.Value, p.HighestBid)), Is.All.EqualTo(((int?)null, (int?)null)));
            Assert.That(board.Teams.Select(t => t.Budget), Is.All.EqualTo(600));
        }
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
    public void ACareer_InWords_SaysWhatIsKnown()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(new DraftCareer(2, 12, 58.33m, 1.4m, 6.25m, 1).InWords(), Is.EqualTo("2 seasons · 12 games · 58.3% won · 1.4 goals a game · 6.3 kills a game · 1 title"));
            Assert.That(new DraftCareer(1, 1, null, null, null, 0).InWords(), Is.EqualTo("1 season · 1 game"));
        }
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
}
