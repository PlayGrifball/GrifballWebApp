using GrifballWebApp.Domain.Halo;

namespace GrifballWebApp.Domain.Test;

/// <summary>
/// The staff's ask for a map's court model next: made, made once more to go ahead of the newer asks, and refused for a
/// model there is nothing to ask for.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class MapCourtModelPriorityAggregateTests
{
    private static readonly DateTime Now = new(2026, 12, 23, 2, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Asset = Guid.Parse("b529f70d-0989-4d74-b688-baf51ca20f60");
    private static readonly Guid Version = Guid.Parse("f991948d-cf1e-4288-8ae7-7f3e64c88b74");

    private const string Recipe = "v1 radius 1000";

    private static MapCourtModel Rendering() => MapCourtModel.Request(Asset, Version, Now, "render-1", Recipe);

    private static MapCourtModel Done(string recipe = Recipe)
    {
        var model = MapCourtModel.Request(Asset, Version, Now, "render-1", recipe);
        model.Finish(Now.AddMinutes(5), [1, 2, 3], 169, 12);
        return model;
    }

    private static MapCourtModel Failed()
    {
        var model = Rendering();
        model.Fail(Now.AddHours(2), "the render failed", Now.AddHours(8));
        return model;
    }

    [Test]
    public void Ask_Should_NameTheMapsVersionAndWhen_AndRefuseOneWithoutAMap()
    {
        var ask = MapCourtModelPriority.Ask(Asset, Version, Now);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((ask.MapAssetID, ask.MapVersionID, ask.AskedAt), Is.EqualTo((Asset, Version, Now)));
            Assert.That(() => MapCourtModelPriority.Ask(Guid.Empty, Version, Now), Throws.ArgumentException);
            Assert.That(() => MapCourtModelPriority.Ask(Asset, Guid.Empty, Now), Throws.ArgumentException);
        }
    }

    [Test]
    public void AskAgain_Should_MoveTheAskAheadOfTheNewerOnes_AndNeverBack()
    {
        var ask = MapCourtModelPriority.Ask(Asset, Version, Now);

        ask.AskAgain(Now.AddMinutes(10));
        var moved = ask.AskedAt;
        ask.AskAgain(Now.AddMinutes(5));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(moved, Is.EqualTo(Now.AddMinutes(10)));
            Assert.That(ask.AskedAt, Is.EqualTo(Now.AddMinutes(10)), "An older clock does not move it back");
        }
    }

    [Test]
    public void Require_Should_AllowAskingNext_ForAMapWithNoModel_AFailedOne_OrAnOutdatedOne()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => MapCourtModelPriority.Require(null, Recipe, again: false), Throws.Nothing);
            Assert.That(() => MapCourtModelPriority.Require(Failed(), Recipe, again: false), Throws.Nothing);
            Assert.That(() => MapCourtModelPriority.Require(Done("v0 radius 40"), Recipe, again: false), Throws.Nothing);
        }
    }

    [Test]
    public void Require_Should_RefuseAskingNext_ForOneBeingRendered_OrFinished()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => MapCourtModelPriority.Require(Rendering(), Recipe, again: false),
                Throws.InstanceOf<MapCourtModelPriorityException>().With.Message.Contains("being rendered"));
            Assert.That(() => MapCourtModelPriority.Require(Done(), Recipe, again: false),
                Throws.InstanceOf<MapCourtModelPriorityException>().With.Message.Contains("rendered again"));
        }
    }

    [Test]
    public void Require_Should_AllowRenderingAgain_OnlyForAFinishedOne()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => MapCourtModelPriority.Require(Done(), Recipe, again: true), Throws.Nothing);
            Assert.That(() => MapCourtModelPriority.Require(Done("v0 radius 40"), Recipe, again: true), Throws.Nothing);
            Assert.That(() => MapCourtModelPriority.Require(null, Recipe, again: true), Throws.InstanceOf<MapCourtModelPriorityException>());
            Assert.That(() => MapCourtModelPriority.Require(Failed(), Recipe, again: true), Throws.InstanceOf<MapCourtModelPriorityException>());
            Assert.That(() => MapCourtModelPriority.Require(Rendering(), Recipe, again: true),
                Throws.InstanceOf<MapCourtModelPriorityException>().With.Message.Contains("being rendered"));
        }
    }
}
