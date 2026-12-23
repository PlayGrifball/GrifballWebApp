using GrifballWebApp.Application.CourtModels;
using GrifballWebApp.Domain.Halo;
using GrifballWebApp.Server.CourtModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Match = GrifballWebApp.Domain.Halo.Match;

namespace GrifballWebApp.Server.Test;

/// <summary>StaffCourtModelsController's authorization: no database, host, file or network.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class StaffCourtModelsControllerUnitTests
{
    [Test]
    public void Controller_RequiresCommissionerOrSysadmin()
        => Assert.That(ControllerTestHelpers.ClassAuthorize(typeof(StaffCourtModelsController))!.Roles, Is.EqualTo("Commissioner,Sysadmin"));

    [TestCase(nameof(StaffCourtModelsController.List))]
    [TestCase(nameof(StaffCourtModelsController.RenderNext))]
    [TestCase(nameof(StaffCourtModelsController.RenderAgain))]
    [TestCase(nameof(StaffCourtModelsController.CancelRenderNext))]
    public void Action_KeepsTheControllersRoles_AndNeverAllowsAnonymous(string action)
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(ControllerTestHelpers.ActionAuthorize(typeof(StaffCourtModelsController), action), Is.Null, "No action widens the staff-only check of its controller");
            Assert.That(ControllerTestHelpers.ActionAllowsAnonymous(typeof(StaffCourtModelsController), action), Is.False);
        }
    }

    // Reading the queue and ordering the film job's own work never merges, signs anyone out, or touches roles or an
    // account: normal staff writes, like dismissing a stat flag
    [TestCase(nameof(StaffCourtModelsController.List))]
    [TestCase(nameof(StaffCourtModelsController.RenderNext))]
    [TestCase(nameof(StaffCourtModelsController.RenderAgain))]
    [TestCase(nameof(StaffCourtModelsController.CancelRenderNext))]
    public void Action_AllowsAnAccessToken(string action)
        => Assert.That(ControllerTestHelpers.ActionAllowsAccessToken(typeof(StaffCourtModelsController), action), Is.True);
}

/// <summary>StaffCourtModelsController's database-backed unit tests: a real GrifballContext (temp-file SQLite).</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class StaffCourtModelsControllerDatabaseUnitTests : SqliteGrifballContextFixture
{
    private static readonly DateTime Now = new(2026, 12, 23, 2, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Asset = Guid.Parse("b529f70d-0989-4d74-b688-baf51ca20f60");
    private static readonly Guid Other = Guid.Parse("c529f70d-0989-4d74-b688-baf51ca20f60");
    private static readonly Guid Version = Guid.Parse("f991948d-cf1e-4288-8ae7-7f3e64c88b74");

    private const string Recipe = "v7 radius 1000";

    private StaffCourtModelsController Controller()
    {
        var recipe = Substitute.For<ICourtModelRecipe>();
        recipe.Current.Returns(Recipe);
        return new StaffCourtModelsController(new CourtModelQueueService(Db, recipe));
    }

    /// <summary>Decoded replays with a court on the map's version.</summary>
    private async Task AddReplaysAsync(Guid asset, int games = 1)
    {
        for (var game = 0; game < games; game++)
        {
            var match = Match.Seed(Guid.NewGuid(), startTime: Now.AddDays(-1), duration: TimeSpan.FromMinutes(10));
            match.AddTeam(0, 5, Outcomes.Won);
            Db.Matches.Add(match);
            var film = MatchFilm.Save(match.MatchID, Now, new FilmFacts(41, 0, 600_000), [new FilmChunk(0, 1, [1])]);
            film.Decode(Now, "film-replay 0.2.0", 1, [9], 10, asset, Version);
            film.GiveCourt("""{"format":1,"goals":[]}""");
            Db.MatchFilms.Add(film);
        }
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();
    }

    [Test]
    public async Task List_GivesTheMostPlayedMapFirst()
    {
        await AddReplaysAsync(Asset);
        await AddReplaysAsync(Other, games: 2);

        var list = await Controller().List(CancellationToken.None);

        Assert.That(list.Select(m => (m.MapAssetID, m.Games, m.QueuePosition)), Is.EqualTo(new[] { (Other, 2, (int?)1), (Asset, 1, (int?)2) }));
    }

    [Test]
    public async Task RenderNext_PutsTheMapAtTheFront_AndReturnsNoContent()
    {
        await AddReplaysAsync(Asset);
        await AddReplaysAsync(Other, games: 2);

        var result = await Controller().RenderNext(Asset, Version, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.InstanceOf<NoContentResult>());
            Assert.That((await Controller().List(CancellationToken.None)).Select(m => m.MapAssetID), Is.EqualTo(new[] { Asset, Other }));
        }
    }

    [Test]
    public async Task RenderAgain_QueuesAFinishedModel_AndReturnsNoContent()
    {
        await AddReplaysAsync(Asset);
        var model = MapCourtModel.Request(Asset, Version, Now, "render-1", Recipe);
        model.Finish(Now.AddMinutes(5), [1, 2, 3], 169, 12);
        Db.MapCourtModels.Add(model);
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();

        var result = await Controller().RenderAgain(Asset, Version, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.InstanceOf<NoContentResult>());
            Assert.That(await Db.MapCourtModelPriorities.AsNoTracking().Select(p => p.MapAssetID).ToListAsync(), Is.EqualTo(new[] { Asset }));
            Assert.That(async () => await Controller().RenderNext(Asset, Version, CancellationToken.None), Throws.InstanceOf<MapCourtModelPriorityException>(), "Finished: only made again when that is asked");
        }
    }

    [Test]
    public void RenderNext_OfAMapNoReplayWasPlayedOn_ThrowsNotFound()
        => Assert.That(async () => await Controller().RenderNext(Asset, Version, CancellationToken.None), Throws.InstanceOf<CourtModelNotFoundException>());

    [Test]
    public async Task CancelRenderNext_TakesTheAskBack_AndReturnsNoContent_AlsoWhenThereIsNone()
    {
        await AddReplaysAsync(Asset);
        await Controller().RenderNext(Asset, Version, CancellationToken.None);

        var result = await Controller().CancelRenderNext(Asset, Version, CancellationToken.None);
        var again = await Controller().CancelRenderNext(Asset, Version, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(new[] { result, again }, Is.All.InstanceOf<NoContentResult>());
            Assert.That(await Db.MapCourtModelPriorities.CountAsync(), Is.Zero);
        }
    }
}
