using GrifballWebApp.Application.Draft;
using GrifballWebApp.Application.Profile;
using GrifballWebApp.Application.Queries;
using GrifballWebApp.Application.Teams;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Infrastructure;
using GrifballWebApp.Infrastructure.Teams;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;

namespace GrifballWebApp.Integration.Test;

/// <summary>Bids and sales at the same moment, each on its own connection, as two captains' requests and two workers make them.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class BidDraftRaceTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 29, 20, 0, 0, TimeSpan.Zero));
    private GrifballContext _context = null!;

    [SetUp]
    public async Task SetUp() => _context = await TestDatabase.NewGrifballContext(AppDomainEvents.Interceptor(() => _context));

    [TearDown]
    public async Task TearDown() => await _context.DropDatabaseAndDispose();

    private BidDraftService Bids(GrifballContext context) => new(context, new ContextDatabaseLocks(context), _time);

    /// <summary>Runs <paramref name="work"/> six times at once, each on a context of its own; null for each that was not refused.</summary>
    private async Task<string?[]> AtOnce(Func<BidDraftService, int, Task> work)
        => await Task.WhenAll(Enumerable.Range(0, 6).Select(async i =>
        {
            await using var context = _context.NewContextLike();
            try
            {
                await work(Bids(context), i);
                return null;
            }
            catch (TeamServiceException e)
            {
                return e.Message;
            }
        }));

    private TeamService Teams(GrifballContext context) => new(context, new ContextDatabaseLocks(context), _time);

    /// <summary>A bid draft on: two captains, and a player up who is worth 20.</summary>
    private async Task<(int SeasonID, User CapA, User CapB, User Player)> StartDraft()
    {
        var season = await _context.AddSeason();
        var id = season.SeasonID;
        var capA = await _context.AddUser("capA", "Cap A");
        var capB = await _context.AddUser("capB", "Cap B");
        var player = await _context.AddUser("p", "P");
        foreach (var user in new[] { capA, capB, player })
            await _context.AddSignup(season, user);
        var teams = Teams(_context);
        await Bids(_context).SetSettingsAsync(id, new DraftSettingsDto { DraftType = DraftType.Bid });
        await teams.AddCaptain(new CaptainPlacementDto { SeasonID = id, PersonID = capA.Id, OrderNumber = 1 }, resortOnly: false);
        await teams.AddCaptain(new CaptainPlacementDto { SeasonID = id, PersonID = capB.Id, OrderNumber = 2 }, resortOnly: false);
        await Bids(_context).SetValuesAsync(id, [new PlayerValueDto { PersonID = player.Id, Value = 20 }]);
        await teams.LockCaptains(id, @lock: true);
        return (id, capA, capB, player);
    }

    /// <summary>
    /// A request's context that has the whole draft tracked from before another captain's bid of 150, as a sale that finds no one else
    /// due left it.
    /// </summary>
    private async Task<GrifballContext> ReadBeforeABid((int SeasonID, User CapA, User CapB, User Player) draft)
    {
        var context = _context.NewContextLike();
        await context.BidDraftBoardAsync(draft.SeasonID);
        await context.Seasons.SingleAsync(s => s.SeasonID == draft.SeasonID);
        await using var others = _context.NewContextLike();
        await Bids(others).BidAsync(draft.SeasonID, new PlaceBidDto { PersonID = draft.Player.Id, Amount = 150 }, draft.CapB.Id);
        return context;
    }

    private async Task<BidPlayerDto> Now(int seasonID, int personID)
    {
        await using var fresh = _context.NewContextLike();
        return (await Bids(fresh).BoardAsync(seasonID))!.Players.Single(p => p.PersonID == personID);
    }

    private static async Task<string> Refusal(Func<Task> change) => (await Assert.ThrowsAsync<TeamServiceException>(async () => await change()))!.Message;

    /// <summary>The captains a private message about the player was queued for, in order.</summary>
    private async Task<List<int>> CaptainsTold(int seasonID, int personID)
    {
        var captains = await _context.Teams.AsNoTracking().Where(t => t.SeasonID == seasonID).Select(t => t.Captain.UserID).ToListAsync();
        var groups = await _context.Outbox.AsNoTracking().Where(m => m.Kind == DraftOutbid.Kind).OrderBy(m => m.Id).Select(m => m.GroupKey!).ToListAsync();
        return groups.ConvertAll(g => captains.Single(c => g == DraftOutbid.Group(seasonID, personID, c)));
    }

    [Test]
    public async Task ABidThatBeatsAnother_QueuesAPrivateMessage_ForThatCaptainAlone_InItsOwnTransaction()
    {
        var (id, capA, capB, player) = await StartDraft();
        var bids = Bids(_context);
        Task Bid(User captain, int amount) => bids.BidAsync(id, new PlaceBidDto { PersonID = player.Id, Amount = amount }, captain.Id);

        await Bid(capA, 100);
        var first = await CaptainsTold(id, player.Id);
        await Bid(capB, 110);
        var beaten = await CaptainsTold(id, player.Id);
        var refused = await Refusal(() => Bid(capA, 111));
        var afterARefusal = await CaptainsTold(id, player.Id);
        await bids.RemoveBidAsync(id, player.Id);
        var takenAway = await CaptainsTold(id, player.Id);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(first, Is.Empty, "A first bid beats no one");
            Assert.That(beaten, Is.EqualTo(new List<int> { capA.Id }));
            Assert.That(refused, Does.StartWith("The lowest bid on this player is"));
            Assert.That(afterARefusal, Is.EqualTo(beaten));
            Assert.That(takenAway, Is.EqualTo(beaten), "Staff took the bid away: no message, and none sent yet to set right");
        }
    }

    [Test]
    public async Task ALowerBid_ByAContextThatReadTheBoardBeforeAHigherOne_IsRefused()
    {
        var draft = await StartDraft();
        // As /draft bid does: the board, then the bid, on one context
        await using var command = _context.NewContextLike();
        await Bids(command).BoardAsync(draft.SeasonID);
        await using var tracked = await ReadBeforeABid(draft);
        Task Bid(GrifballContext context) => Bids(context).BidAsync(draft.SeasonID, new PlaceBidDto { PersonID = draft.Player.Id, Amount = 110 }, draft.CapA.Id);

        var refused = new List<string> { await Refusal(() => Bid(command)), await Refusal(() => Bid(tracked)) };

        using (Assert.EnterMultipleScope())
        {
            Assert.That(refused, Is.All.EqualTo("The lowest bid on this player is 160 now"));
            Assert.That((await Now(draft.SeasonID, draft.Player.Id)).HighestBid, Is.EqualTo(150));
        }
    }

    [Test]
    public async Task EndingTheBidding_WithABidTheContextHasNotSeen_IsRefused()
    {
        var draft = await StartDraft();
        await using var context = await ReadBeforeABid(draft);

        Assert.That(await Refusal(() => Bids(context).EndBiddingAsync(draft.SeasonID, ended: true)), Does.StartWith("There are open bids"));
    }

    [Test]
    public async Task Pausing_StopsTheTimeOfABidTheContextHasNotSeen()
    {
        var draft = await StartDraft();
        await using var context = await ReadBeforeABid(draft);

        await Teams(context).LockCaptains(draft.SeasonID, @lock: false);

        var paused = await Now(draft.SeasonID, draft.Player.Id);
        Assert.That((paused.HighestBid, paused.EndsAt), Is.EqualTo(((int?)150, (DateTime?)null)));
    }

    [Test]
    public async Task PlacingAPlayer_WithABidTheContextHasNotSeen_IsRefused()
    {
        var draft = await StartDraft();
        await using var context = await ReadBeforeABid(draft);
        var staff = await context.AddUser("staff", "Staff", commissioner: true);

        var refused = await Refusal(() => Teams(context).AddPlayerToTeam(
            new AddPlayerToTeamRequestDto { SeasonID = draft.SeasonID, CaptainID = draft.CapA.Id, PersonID = draft.Player.Id }, staff.Id));

        Assert.That(refused, Is.EqualTo("There is an open bid on this player"));
    }

    [Test]
    public async Task AMerge_OfAPlayerWithABidTheContextHasNotSeen_KeepsTheBid()
    {
        var draft = await StartDraft();
        var kept = await _context.AddUser("kept", "Kept");
        await using var context = await ReadBeforeABid(draft);

        await new UserMergeService(context, Substitute.For<ICurrentUserService>(), _time, new ContextDatabaseLocks(context)).Merge(kept.Id, draft.Player.Id);

        Assert.That((await Now(draft.SeasonID, kept.Id)).HighestBid, Is.EqualTo(150));
    }

    [Test]
    public async Task ManyBidsAtOnce_EachContextReadingTheBoardFirst_LeaveTheHighestTaken()
    {
        var (id, capA, capB, player) = await StartDraft();
        int[] amounts = [100, 150, 200, 120, 170, 130];

        var refused = await AtOnce(async (service, i) =>
        {
            await service.BoardAsync(id);
            await service.BidAsync(id, new PlaceBidDto { PersonID = player.Id, Amount = amounts[i] }, i % 2 == 0 ? capA.Id : capB.Id);
        });

        var taken = amounts.Where((_, i) => refused[i] is null).ToList();
        Assert.That((await Now(id, player.Id)).HighestBid, Is.EqualTo(taken.Max()));
    }

    [Test]
    public async Task SimultaneousBids_OneIsTheHighest_AndSimultaneousSalesSellThePlayerOnce()
    {
        var (id, capA, capB, player) = await StartDraft();

        // The same bid by both captains at once
        var bids = await AtOnce((service, i) => service.BidAsync(id, new PlaceBidDto { PersonID = player.Id, Amount = 100 }, i % 2 == 0 ? capA.Id : capB.Id));
        _time.Advance(TimeSpan.FromMinutes(5));
        var sales = await AtOnce((service, _) => service.SellDueAsync());

        await using var fresh = _context.NewContextLike();
        var bought = await fresh.Set<TeamPlayer>().Where(p => p.UserID == player.Id).ToListAsync();
        var board = (await Bids(fresh).BoardAsync(id))!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(bids.Count(b => b is null), Is.EqualTo(1), "One bid is the highest");
            Assert.That(sales, Is.All.Null);
            Assert.That(bought.Select(p => p.WinningBid), Is.EqualTo(new List<int?> { 100 }));
            Assert.That(board.Teams.Select(t => t.Spent), Is.EquivalentTo(new List<int> { 100, 0 }));
        }
    }
}
