using GrifballWebApp.Application.Draft;
using GrifballWebApp.Application.Teams;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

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

    [Test]
    public async Task SimultaneousBids_OneIsTheHighest_AndSimultaneousSalesSellThePlayerOnce()
    {
        var season = await _context.AddSeason();
        var id = season.SeasonID;
        var capA = await _context.AddUser("capA", "Cap A");
        var capB = await _context.AddUser("capB", "Cap B");
        var player = await _context.AddUser("p", "P");
        foreach (var user in new[] { capA, capB, player })
            await _context.AddSignup(season, user);
        var teams = new TeamService(_context, new ContextDatabaseLocks(_context), _time);
        await Bids(_context).SetSettingsAsync(id, new DraftSettingsDto { DraftType = DraftType.Bid });
        await teams.AddCaptain(new CaptainPlacementDto { SeasonID = id, PersonID = capA.Id, OrderNumber = 1 }, resortOnly: false);
        await teams.AddCaptain(new CaptainPlacementDto { SeasonID = id, PersonID = capB.Id, OrderNumber = 2 }, resortOnly: false);
        await teams.LockCaptains(id, @lock: true);

        // The same bid by both captains at once
        var bids = await AtOnce((service, i) => service.BidAsync(id, new PlaceBidDto { PersonID = player.Id, Amount = 100 }, i % 2 == 0 ? capA.Id : capB.Id));
        _time.Advance(TimeSpan.FromSeconds(60));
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
