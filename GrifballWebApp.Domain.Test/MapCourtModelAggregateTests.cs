using GrifballWebApp.Domain.Halo;

namespace GrifballWebApp.Domain.Test;

/// <summary>
/// A map's court model and its file as one aggregate: asked of the render service, then finished with its file or
/// failed and asked for again, through its methods alone, which refuse the moves no model makes.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class MapCourtModelAggregateTests
{
    private static readonly DateTime Now = new(2026, 12, 16, 2, 0, 0, DateTimeKind.Utc);

    private static MapCourtModel Requested() => MapCourtModel.Request(Guid.NewGuid(), Guid.NewGuid(), Now, "render-1");

    [Test]
    public void Request_Should_RecordTheRenderAskedFor_When_AMapHasNoModel()
    {
        var (asset, version) = (Guid.NewGuid(), Guid.NewGuid());

        var model = MapCourtModel.Request(asset, version, Now, "render-1");

        using (Assert.EnterMultipleScope())
        {
            Assert.That((model.MapAssetID, model.MapVersionID, model.State, model.RenderID, model.RequestedAt),
                Is.EqualTo((asset, version, MapCourtModelState.Rendering, "render-1", Now)));
            Assert.That((model.File, model.RenderedAt, model.RetryAfter, model.Error), Is.EqualTo(((MapCourtModelFile?)null, (DateTime?)null, (DateTime?)null, (string?)null)));
            Assert.That(() => MapCourtModel.Request(asset, version, Now, " "), Throws.ArgumentException);
            Assert.That(() => MapCourtModel.Request(asset, version, Now, new string('r', MapCourtModel.MaxRenderIDLength + 1)), Throws.ArgumentException);
        }
    }

    [Test]
    public void Finish_Should_KeepTheFileAndItsCounts_When_TheRenderIsDone()
    {
        var model = Requested();

        model.Finish(Now.AddMinutes(1), [1, 2, 3], 169, 12);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((model.State, model.RenderedAt, model.Placed, model.Skipped), Is.EqualTo((MapCourtModelState.Done, (DateTime?)Now.AddMinutes(1), 169, 12)));
            Assert.That(model.File, Is.Not.Null);
            Assert.That((model.File!.MapAssetID, model.File.MapVersionID, model.File.Content.Length), Is.EqualTo((model.MapAssetID, model.MapVersionID, 3)));
            Assert.That(model.File.Model, Is.SameAs(model));
            Assert.That(() => model.Finish(Now, [1], 1, 0), Throws.InvalidOperationException, "Done already");
            Assert.That(() => model.Fail(Now, "x", Now), Throws.InvalidOperationException);
        }
    }

    [Test]
    public void Finish_Should_Throw_When_TheModelIsNotOne()
    {
        var model = Requested();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => model.Finish(Now, [], 1, 0), Throws.ArgumentException, "An empty file");
            Assert.That(() => model.Finish(Now, null!, 1, 0), Throws.ArgumentNullException);
            Assert.That(() => model.Finish(Now, [1], -1, 0), Throws.InstanceOf<ArgumentOutOfRangeException>());
            Assert.That(() => model.Finish(Now, [1], 1, -1), Throws.InstanceOf<ArgumentOutOfRangeException>());
            Assert.That(model.State, Is.EqualTo(MapCourtModelState.Rendering), "Left as it was");
        }
    }

    [Test]
    public void Fail_Should_KeepTheReasonAndWhenToAskAgain_When_TheRenderFailed()
    {
        var model = Requested();

        model.Fail(Now.AddHours(2), new string('e', MapCourtModel.MaxErrorLength + 9), Now.AddHours(8));

        using (Assert.EnterMultipleScope())
        {
            Assert.That((model.State, model.RetryAfter), Is.EqualTo((MapCourtModelState.Failed, (DateTime?)Now.AddHours(8))));
            Assert.That(model.Error, Has.Length.EqualTo(MapCourtModel.MaxErrorLength));
            Assert.That(() => Requested().Fail(Now, " ", Now), Throws.ArgumentException, "A failure has a reason");
        }
    }

    [Test]
    public void RequestAgain_Should_StartOver_When_TheModelFailed()
    {
        var model = Requested();
        model.Fail(Now.AddHours(2), "the render failed", Now.AddHours(8));

        model.RequestAgain(Now.AddHours(8), "render-2");
        model.Finish(Now.AddHours(9), [9, 9], 170, 11);
        var first = model.File;

        using (Assert.EnterMultipleScope())
        {
            Assert.That((model.State, model.RenderID, model.Error, model.RetryAfter), Is.EqualTo((MapCourtModelState.Done, "render-2", (string?)null, (DateTime?)null)));
            Assert.That(first!.Content, Has.Length.EqualTo(2));
            Assert.That(() => model.RequestAgain(Now, "render-3"), Throws.InvalidOperationException, "Only a failed one is asked for again");
            Assert.That(() => Requested().RequestAgain(Now, "render-3"), Throws.InvalidOperationException);
        }
    }
}
