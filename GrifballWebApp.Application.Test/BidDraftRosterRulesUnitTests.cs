using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Draft;
using GrifballWebApp.Application.Queries;
using GrifballWebApp.Application.Signups;
using GrifballWebApp.Application.Teams;
using GrifballWebApp.Application.Test.TestDoubles;
using GrifballWebApp.Application.Trades;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Domain.Test;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;

namespace GrifballWebApp.Application.Test;

/// <summary>A bid draft under the rosters' rules: late signups, and a trade while the bidding runs.</summary>
[TestFixture]
internal sealed class BidDraftRosterRulesUnitTests : ApplicationDbContextTests
{
    private const int SeasonID = 1, CapA = 1, CapB = 2, P1 = 3, P2 = 4, P3 = 5, Late = 6, Staff = 9;
    private const int CommissionerRoleID = 2; // RoleConfiguration's HasData

    private const string NotUpForBids = "This player signed up after the draft finished, so they aren't up for bids: a commissioner adds them to a team with Change roster";

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 29, 20, 0, 0, TimeSpan.Zero));
    private BidDraftService _service = null!;
    private TeamService _teams = null!;

    protected override IReadOnlyList<IInterceptor> Interceptors => [new AuditInterceptor(Substitute.For<ICurrentUserService>(), _time)];

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    /// <summary>Captains 1 and 2 bidding, locked; <paramref name="signedUp"/> players besides them.</summary>
    private async Task StartDraft(int teamSize, DateTime seasonStart, params int[] signedUp)
    {
        var locks = Substitute.For<IDatabaseLocks>();
        _service = new BidDraftService(Context, locks, _time);
        _teams = new TeamService(Context, locks, _time);
        Context.Seasons.Add(Season.Seed(seasonName: "Winter", seasonID: SeasonID).WithDates(signupsOpen: Now.AddDays(-9), signupsClose: Now.AddDays(-2),
            draftStart: Now.AddDays(-1), seasonStart: seasonStart, seasonEnd: Now.AddDays(60)));
        foreach (var id in new[] { CapA, CapB, P1, P2, P3, Late, Staff })
            Context.Users.Add(User.Seed(userName: $"user{id}", displayName: $"User{id}", id: id, xboxUser: XboxUser.FromXbox(600 + id, $"User{id}")));
        await Context.SaveChangesAsync();
        Context.UserRoles.Add(new UserRole { UserId = Staff, RoleId = CommissionerRoleID });
        foreach (var id in new[] { CapA, CapB }.Concat(signedUp))
            Context.SeasonSignups.Add(SeasonSignup.Seed(SeasonID, id, teamName: $"Team{id}"));
        await Context.SaveChangesAsync();
        await _service.SetSettingsAsync(SeasonID, new DraftSettingsDto { DraftType = DraftType.Bid, TeamSize = teamSize });
        await _teams.AddCaptain(new CaptainPlacementDto { SeasonID = SeasonID, PersonID = CapA, OrderNumber = 1 }, resortOnly: false);
        await _teams.AddCaptain(new CaptainPlacementDto { SeasonID = SeasonID, PersonID = CapB, OrderNumber = 2 }, resortOnly: false);
        await _teams.LockCaptains(SeasonID, @lock: true);
    }

    private Task<string> Bid(int captain, int player, int amount)
        => _service.BidAsync(SeasonID, new PlaceBidDto { PersonID = player, Amount = amount, CaptainID = captain }, captain);

    /// <summary>Team 1 buys P1 for 120 and team 2 P2 for 110.</summary>
    private async Task BothBuy()
    {
        await Bid(CapA, P1, 120);
        await Bid(CapB, P2, 110);
        _time.Advance(TimeSpan.FromMinutes(5));
        await _service.SellDueAsync();
    }

    private async Task StaffAddsLate()
    {
        _time.Advance(TimeSpan.FromMinutes(1));
        Context.ChangeTracker.Clear();
        await new SignupsService(Context, _time).AddSignupByStaff(new SignupRequestDto { SeasonID = SeasonID, UserID = Late });
        Context.ChangeTracker.Clear();
    }

    private async Task<BidDraftDto> Board() => (await _service.BoardAsync(SeasonID))!;

    private static async Task<string> Refusal(Func<Task> change) => (await Assert.ThrowsAsync<TeamServiceException>(async () => await change()))!.Message;

    [Test]
    public async Task ALateSignup_LeavesAFinishedBidDraftOver()
    {
        await StartDraft(teamSize: 4, seasonStart: Now.AddDays(5), P1, P2);
        await BothBuy();
        var before = await _teams.IsDraftOver(SeasonID);

        await StaffAddsLate();
        await _service.SellDueAsync();

        var board = await Board();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((before, await _teams.IsDraftOver(SeasonID)), Is.EqualTo((true, true)));
            Assert.That((board.Stage, board.BiddingEnded, board.OnDeckCaptainID), Is.EqualTo((BidDraftStage.Over, true, (int?)null)));
            Assert.That(await Refusal(() => Bid(CapA, Late, 10)), Is.EqualTo(NotUpForBids));
            Assert.That(await Refusal(() => _service.EndBiddingAsync(SeasonID, ended: false)), Is.EqualTo(TeamService.DraftOver));
        }
    }

    /// <summary>Both teams buy, the draft is over, Late signs up, then staff unlock the captains, take P1 off and lock them again.</summary>
    private async Task ReopenedWithALateSignup()
    {
        await BothBuy();
        await StaffAddsLate();
        await _teams.LockCaptains(SeasonID, @lock: false);
        Context.ChangeTracker.Clear();
        await _teams.RemovePlayerFromTeam(new RemovePlayerFromTeamRequestDto { SeasonID = SeasonID, CaptainID = CapA, PersonID = P1 });
        Context.ChangeTracker.Clear();
    }

    [Test]
    public async Task AReopenedBidDraft_LeavesALateSignupOut()
    {
        await StartDraft(teamSize: 4, seasonStart: Now.AddDays(5), P1, P2);
        await ReopenedWithALateSignup();
        var value = await Refusal(() => _service.SetValuesAsync(SeasonID, [new PlayerValueDto { PersonID = Late, Value = 50 }]));
        await _teams.LockCaptains(SeasonID, @lock: true);

        var board = await Board();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(board.Stage, Is.EqualTo(BidDraftStage.Bidding));
            Assert.That(board.Players.Select(p => p.PersonID), Is.EqualTo(new[] { P1 }));
            Assert.That((await _teams.GetPlayerPool(SeasonID)).Select(p => p.PersonID), Is.EqualTo(new[] { P1 }), "the board's and Discord's menus");
            Assert.That(await _service.PlayerUpAsync(SeasonID, Late), Is.Null);
            Assert.That(value, Is.EqualTo(NotUpForBids));
            Assert.That(await Refusal(() => Bid(CapA, Late, 10)), Is.EqualTo(NotUpForBids));
            Assert.That(await Refusal(() => _teams.AddPlayerToTeam(new AddPlayerToTeamRequestDto { SeasonID = SeasonID, CaptainID = CapA, PersonID = Late }, Staff)),
                Is.EqualTo(NotUpForBids), "nor picked: staff use Change roster");
        }
    }

    [Test]
    public async Task AReopenedBidDraft_KeepsNoBidToTakeAwayWithItsEnd()
    {
        await StartDraft(teamSize: 4, seasonStart: Now.AddDays(5), P1, P2);
        await ReopenedWithALateSignup();
        await _teams.LockCaptains(SeasonID, @lock: true);

        await Bid(CapA, P1, 10);
        _time.Advance(TimeSpan.FromMinutes(5));
        await _service.SellDueAsync();
        await _service.SellDueAsync();

        var board = await Board();
        Assert.That((await _teams.IsDraftOver(SeasonID), board.Stage, board.Players.Count), Is.EqualTo((true, BidDraftStage.Over, 0)));
    }

    [Test]
    public async Task ALateSignup_WhilePlayersAreLeftOver_JoinsThem()
    {
        await StartDraft(teamSize: 2, seasonStart: Now.AddDays(5), P1, P2, P3);
        await BothBuy();

        await StaffAddsLate();

        var board = await Board();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(await _teams.IsDraftOver(SeasonID), Is.False);
            Assert.That(board.Stage, Is.EqualTo(BidDraftStage.PickingTheRest));
            Assert.That(board.Players.Select(p => p.PersonID), Is.EquivalentTo(new[] { P3, Late }));
        }
    }

    [Test]
    public async Task AnApprovedTrade_EndsTheBidding_AndThePriceStaysWithTheTeamThatPaidIt()
    {
        await StartDraft(teamSize: 4, seasonStart: Now.AddHours(-1), P1, P2, P3);
        await BothBuy();
        await Bid(CapA, P3, 10);
        Context.ChangeTracker.Clear();
        var trades = new TradeService(Context, Substitute.For<IDatabaseLocks>(), _time);
        var trade = await trades.OfferAsync(SeasonID, new OfferTradeDto { PlayerUserID = P1, OtherPlayerUserID = P2 }, CapA);
        await trades.AnswerAsync(trade, true, CapB);
        await trades.DecideAsync(trade, new DecideTradeDto { Approve = true }, Staff);
        Context.ChangeTracker.Clear();

        var sold = await _service.SellDueAsync();

        var board = await Board();
        var teams = await Context.Teams.AsNoTracking().WithRosterHistory().Where(t => t.SeasonID == SeasonID).OrderBy(t => t.TeamName).ToListAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(sold, Is.Zero);
            Assert.That((board.Stage, board.BiddingEnded), Is.EqualTo((BidDraftStage.Over, true)));
            Assert.That(board.Players.Single().HighestBid, Is.Null, "The open bid on P3 is taken away");
            Assert.That(teams.Select(t => t.TeamPlayers.Single(p => !t.IsCaptainedBy(p.UserID))).Select(p => (p.UserID, p.WinningBid)),
                Is.EqualTo(new[] { (P2, (int?)null), (P1, (int?)null) }));
            Assert.That(teams.SelectMany(t => t.FormerPlayers).Select(p => (p.UserID, p.WinningBid)), Is.EqualTo(new[] { (P1, (int?)120), (P2, (int?)110) }));
            Assert.That(await Refusal(() => _service.EndBiddingAsync(SeasonID, ended: false)), Is.EqualTo(TeamService.DraftOverForGood));
        }
    }
}
