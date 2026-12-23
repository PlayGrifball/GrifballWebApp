using GrifballWebApp.Application.CourtModels;
using GrifballWebApp.Application.Test.TestDoubles;
using GrifballWebApp.Domain.Halo;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Match = GrifballWebApp.Domain.Halo.Match;

namespace GrifballWebApp.Application.Test;

/// <summary>CourtModelQueueService: the staff's court models page (the film job's queue in its order, with where each
/// model stands) and putting a map's version at its front, on the fake IApplicationDbContext.</summary>
[TestFixture]
internal sealed class CourtModelQueueServiceUnitTests : ApplicationDbContextTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 23, 2, 0, 0, TimeSpan.Zero);
    private static readonly DateTime Now = Start.UtcDateTime;
    private static readonly Guid Version = Guid.Parse("f991948d-cf1e-4288-8ae7-7f3e64c88b74");

    private const string Recipe = "v7 radius 1000";

    private FakeTimeProvider _time = null!;
    private CourtModelQueueService _queue = null!;

    [SetUp]
    public void SetUp()
    {
        _time = new FakeTimeProvider(Start);
        var recipe = Substitute.For<ICourtModelRecipe>();
        recipe.Current.Returns(Recipe);
        _queue = new CourtModelQueueService(Context, recipe, _time);
    }

    private static Guid Map(char digit) => Guid.Parse(new string(digit, 8) + "-0000-0000-0000-000000000000");

    /// <summary>Decoded replays on the map's version, with their court when <paramref name="court"/>.</summary>
    private void AddReplays(Guid asset, int games = 1, bool court = true)
    {
        for (var game = 0; game < games; game++)
        {
            var match = Match.Seed(Guid.NewGuid(), startTime: Now.AddDays(-1), duration: TimeSpan.FromMinutes(10));
            Context.Matches.Add(match);
            var film = MatchFilm.Save(match.MatchID, Now, new FilmFacts(41, 0, 600_000), [new FilmChunk(0, 1, [1])]);
            film.Decode(Now, "film-replay 0.2.0", 1, [9], 10, asset, Version);
            if (court)
                film.GiveCourt("""{"format":1,"goals":[]}""");
            Context.MatchFilms.Add(film);
        }
    }

    private MapCourtModel AddModel(Guid asset, string recipe = Recipe)
    {
        var model = MapCourtModel.Request(asset, Version, Now.AddHours(-3), "render-1", recipe);
        Context.MapCourtModels.Add(model);
        return model;
    }

    private Task<List<DateTime>> AsksAsync(Guid asset)
        => Context.MapCourtModelPriorities.AsNoTracking().Where(p => p.MapAssetID == asset).Select(p => p.AskedAt).ToListAsync();

    [Test]
    public async Task ListAsync_Should_GiveTheQueueInTheJobsOrder_WithWhereEachModelStands()
    {
        var (waiting, mostPlayed, rendering, done, failed, outdated, asked, unplayed) = (Map('1'), Map('2'), Map('3'), Map('4'), Map('5'), Map('6'), Map('7'), Map('8'));
        AddReplays(waiting);
        AddReplays(mostPlayed, games: 3);
        AddReplays(rendering, games: 9);
        AddReplays(done, games: 8);
        AddReplays(failed, games: 7);
        AddReplays(outdated, games: 2);
        AddReplays(asked);
        AddReplays(unplayed, court: false);
        AddModel(rendering);
        AddModel(done).Finish(Now.AddHours(-2), [1], 169, 12);
        AddModel(failed).Fail(Now.AddHours(-1), "out of memory", Now.AddHours(5));
        AddModel(outdated, "v6 radius 1000").Finish(Now.AddHours(-2), [1], 20, 1);
        Context.MapCourtModelPriorities.Add(MapCourtModelPriority.Ask(asked, Version, Now.AddMinutes(-5)));
        Context.MapInfos.Add(MapInfo.Read(mostPlayed, Version, Now, "Sigma Stadium", null, null, null));
        await Context.SaveChangesAsync();

        var list = await _queue.ListAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(list.Select(m => (m.MapAssetID, m.State, m.QueuePosition, m.Games)), Is.EqualTo(new (Guid, CourtModelQueueState, int?, int)[]
            {
                (asked, CourtModelQueueState.Waiting, 1, 1),
                (mostPlayed, CourtModelQueueState.Waiting, 2, 3),
                (outdated, CourtModelQueueState.Outdated, 3, 2),
                (waiting, CourtModelQueueState.Waiting, 4, 1),
                (rendering, CourtModelQueueState.Rendering, null, 9),
                (done, CourtModelQueueState.Done, null, 8),
                (failed, CourtModelQueueState.Failed, null, 7),
            }), "What the staff asked for, then the most played; then the ones with nothing to ask for. A map without a court is not there");
            Assert.That(list.Select(m => m.MapName), Is.EqualTo(new[] { null, "Sigma Stadium", null, null, null, null, null }));
            Assert.That(list.All(m => m.MapVersionID == Version), Is.True);
            Assert.That(list[0].AskedNextAt, Is.EqualTo(Now.AddMinutes(-5)));
            Assert.That((list[1].RequestedAt, list[1].RenderedAt, list[1].Error), Is.EqualTo(((DateTime?)null, (DateTime?)null, (string?)null)), "Never asked of the render service");
            Assert.That((list[5].RequestedAt, list[5].RenderedAt), Is.EqualTo(((DateTime?)Now.AddHours(-3), (DateTime?)Now.AddHours(-2))));
            Assert.That((list[6].Error, list[6].RetryAfter), Is.EqualTo(("out of memory", (DateTime?)Now.AddHours(5))));
        }
    }

    [Test]
    public async Task ListAsync_Should_QueueAFailedModel_OnceItsRetryIsDue()
    {
        var failed = Map('1');
        AddReplays(failed);
        AddModel(failed).Fail(Now.AddHours(-1), "out of memory", Now.AddHours(5));
        await Context.SaveChangesAsync();

        var early = (await _queue.ListAsync()).Single().QueuePosition;
        _time.Advance(TimeSpan.FromHours(5));
        var due = (await _queue.ListAsync()).Single().QueuePosition;

        Assert.That((early, due), Is.EqualTo(((int?)null, (int?)1)));
    }

    [Test]
    public async Task RenderNextAsync_Should_PutTheMapAtTheFront_AheadOfTheOnesAskedBefore()
    {
        var (mostPlayed, first, second) = (Map('1'), Map('2'), Map('3'));
        AddReplays(mostPlayed, games: 3);
        AddReplays(first);
        AddReplays(second);
        await Context.SaveChangesAsync();

        await _queue.RenderNextAsync(first, Version, again: false);
        _time.Advance(TimeSpan.FromMinutes(1));
        await _queue.RenderNextAsync(second, Version, again: false);
        var order = (await _queue.ListAsync()).Select(m => m.MapAssetID).ToList();
        // Asked once more, the first goes ahead again
        _time.Advance(TimeSpan.FromMinutes(1));
        await _queue.RenderNextAsync(first, Version, again: false);
        var reordered = (await _queue.ListAsync()).Select(m => m.MapAssetID).ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(order, Is.EqualTo(new[] { second, first, mostPlayed }));
            Assert.That(reordered, Is.EqualTo(new[] { first, second, mostPlayed }));
            Assert.That(await AsksAsync(first), Is.EqualTo(new[] { Now.AddMinutes(2) }), "One ask a map, moved");
        }
    }

    [Test]
    public async Task RenderNextAsync_Should_QueueAFinishedModel_OnlyWhenAskedAgain()
    {
        var done = Map('1');
        AddReplays(done);
        AddModel(done).Finish(Now.AddHours(-2), [1], 169, 12);
        await Context.SaveChangesAsync();

        Assert.That(async () => await _queue.RenderNextAsync(done, Version, again: false), Throws.InstanceOf<MapCourtModelPriorityException>());
        var refused = await AsksAsync(done);
        await _queue.RenderNextAsync(done, Version, again: true);
        var item = (await _queue.ListAsync()).Single();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(refused, Is.Empty);
            Assert.That((item.State, item.QueuePosition, item.AskedNextAt), Is.EqualTo((CourtModelQueueState.Done, (int?)1, (DateTime?)Now)), "Still served, and next in the queue");
        }
    }

    [Test]
    public async Task RenderNextAsync_Should_Refuse_AModelBeingRendered_AndRenderingAgainOneNotFinished()
    {
        var (rendering, waiting) = (Map('1'), Map('2'));
        AddReplays(rendering);
        AddReplays(waiting);
        AddModel(rendering);
        await Context.SaveChangesAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(async () => await _queue.RenderNextAsync(rendering, Version, again: false), Throws.InstanceOf<MapCourtModelPriorityException>());
            Assert.That(async () => await _queue.RenderNextAsync(waiting, Version, again: true), Throws.InstanceOf<MapCourtModelPriorityException>());
            Assert.That(await Context.MapCourtModelPriorities.CountAsync(), Is.Zero);
        }
    }

    [Test]
    public async Task RenderNextAsync_Should_NotFindAMap_NoReplayWithACourtWasPlayedOn()
    {
        var withoutCourt = Map('1');
        AddReplays(withoutCourt, court: false);
        await Context.SaveChangesAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(async () => await _queue.RenderNextAsync(withoutCourt, Version, again: false), Throws.InstanceOf<CourtModelNotFoundException>());
            Assert.That(async () => await _queue.RenderNextAsync(Map('9'), Version, again: false),
                Throws.InstanceOf<CourtModelNotFoundException>().With.Message.Contains("99999999-0000-0000-0000-000000000000"));
        }
    }

    [Test]
    public async Task CancelAsync_Should_TakeTheAskBack_AndDoNothingForAMapNotAskedFor()
    {
        var (mostPlayed, asked) = (Map('1'), Map('2'));
        AddReplays(mostPlayed, games: 3);
        AddReplays(asked);
        await Context.SaveChangesAsync();
        await _queue.RenderNextAsync(asked, Version, again: false);

        await _queue.CancelAsync(asked, Version);
        await _queue.CancelAsync(mostPlayed, Version);
        var list = await _queue.ListAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(list.Select(m => (m.MapAssetID, m.AskedNextAt)), Is.EqualTo(new[] { (mostPlayed, (DateTime?)null), (asked, (DateTime?)null) }), "Its own turn again: after the most played");
            Assert.That(await Context.MapCourtModelPriorities.CountAsync(), Is.Zero);
        }
    }
}
