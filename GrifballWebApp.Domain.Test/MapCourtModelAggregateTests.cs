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

    private const string Recipe = "v1 radius 1000";

    private static MapCourtModel Requested() => MapCourtModel.Request(Guid.NewGuid(), Guid.NewGuid(), Now, "render-1", Recipe);

    [Test]
    public void Request_Should_RecordTheRenderAskedFor_When_AMapHasNoModel()
    {
        var (asset, version) = (Guid.NewGuid(), Guid.NewGuid());

        var model = MapCourtModel.Request(asset, version, Now, "render-1", Recipe);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((model.MapAssetID, model.MapVersionID, model.State, model.RenderID, model.RequestedAt),
                Is.EqualTo((asset, version, MapCourtModelState.Rendering, "render-1", Now)));
            Assert.That((model.File, model.RenderedAt, model.RetryAfter, model.Error), Is.EqualTo(((MapCourtModelFile?)null, (DateTime?)null, (DateTime?)null, (string?)null)));
            Assert.That(model.Recipe, Is.EqualTo(Recipe), "What it was asked with is kept");
            Assert.That(() => MapCourtModel.Request(asset, version, Now, " ", Recipe), Throws.ArgumentException);
            Assert.That(() => MapCourtModel.Request(asset, version, Now, new string('r', MapCourtModel.MaxRenderIDLength + 1), Recipe), Throws.ArgumentException);
            Assert.That(() => MapCourtModel.Request(asset, version, Now, "render-1", " "), Throws.ArgumentException);
            Assert.That(() => MapCourtModel.Request(asset, version, Now, "render-1", new string('r', MapCourtModel.MaxRecipeLength + 1)), Throws.ArgumentException);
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
    public void Finish_Should_KeepThePhoneCopy_AndAModelMadeAgainWithoutOneHasNone()
    {
        var model = Requested();

        model.Finish(Now.AddMinutes(1), [1, 2, 3], 169, 12, [9]);
        var phone = model.File!.PhoneContent;
        model.RequestAgain(Now.AddDays(1), "render-2", "v9 radius 1");
        model.Finish(Now.AddDays(1), [4, 5], 169, 12);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(phone, Is.EqualTo(new byte[] { 9 }));
            Assert.That((model.File.Content, model.File.PhoneContent), Is.EqualTo((new byte[] { 4, 5 }, (byte[]?)null)), "no stale copy of the old model");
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
            Assert.That(() => model.Finish(Now, [1], 1, 0, []), Throws.ArgumentException, "An empty phone copy");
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

        model.RequestAgain(Now.AddHours(8), "render-2", Recipe);
        model.Finish(Now.AddHours(9), [9, 9], 170, 11);
        var first = model.File;

        using (Assert.EnterMultipleScope())
        {
            Assert.That((model.State, model.RenderID, model.Error, model.RetryAfter), Is.EqualTo((MapCourtModelState.Done, "render-2", (string?)null, (DateTime?)null)));
            Assert.That(first!.Content, Has.Length.EqualTo(2));
            Assert.That(() => model.RequestAgain(Now, "render-3", Recipe), Throws.InvalidOperationException, "Done, and asked the way models now are: not asked for again");
            Assert.That(() => Requested().RequestAgain(Now, "render-3", Recipe), Throws.InvalidOperationException);
            Assert.That(() => Requested().RequestAgain(Now, "render-3", "v2 radius 1000"), Throws.InvalidOperationException, "Still being made: not asked for twice");
        }
    }

    [Test]
    public void RequestAgain_Should_KeepTheFileUntilTheNewOneIsDone_When_ADoneModelWasAskedAnotherWay()
    {
        var model = MapCourtModel.Request(Guid.NewGuid(), Guid.NewGuid(), Now, "render-1", "v1 radius 40");
        model.Finish(Now.AddMinutes(5), [1, 2, 3], 20, 1);
        var file = model.File;
        var (same, other) = (model.IsOutdated("v1 radius 40"), model.IsOutdated(Recipe));

        model.RequestAgain(Now.AddDays(1), "render-2", Recipe);
        var (state, kept, renderedAt, outdated) = (model.State, model.File!.Content, model.RenderedAt, model.IsOutdated("v9 radius 5"));
        model.Finish(Now.AddDays(1).AddMinutes(5), [4, 5, 6, 7], 169, 12);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((same, other), Is.EqualTo((false, true)));
            Assert.That((state, model.RenderID, model.Recipe), Is.EqualTo((MapCourtModelState.Rendering, "render-2", Recipe)));
            Assert.That((kept, renderedAt), Is.EqualTo((new byte[] { 1, 2, 3 }, (DateTime?)Now.AddMinutes(5))), "The old file is there, and served, while the new one is made");
            Assert.That(outdated, Is.False, "One being made is not asked for again, whatever it was asked with");
            Assert.That(model.File, Is.SameAs(file), "The file's row is kept: only what is in it changes");
            Assert.That((model.File.Content, model.RenderedAt, model.Placed), Is.EqualTo((new byte[] { 4, 5, 6, 7 }, (DateTime?)Now.AddDays(1).AddMinutes(5), 169)));
        }
    }
    [Test]
    public void RequestAgain_Should_MakeADoneModelOnceMore_KeepingItsFile_When_TheStaffAsked()
    {
        var model = Requested();
        model.Finish(Now.AddMinutes(5), [1, 2, 3], 169, 12);

        model.RequestAgain(Now.AddDays(1), "render-2", Recipe, staffAsked: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((model.State, model.RenderID, model.RequestedAt), Is.EqualTo((MapCourtModelState.Rendering, "render-2", Now.AddDays(1))));
            Assert.That((model.File!.Content, model.RenderedAt), Is.EqualTo((new byte[] { 1, 2, 3 }, (DateTime?)Now.AddMinutes(5))), "The model it has is served until the new one is done");
            Assert.That(() => model.RequestAgain(Now.AddDays(1), "render-3", Recipe, staffAsked: true), Throws.InvalidOperationException, "Being made: not asked for twice, whoever asks");
        }
    }

    [Test]
    public void IsDue_Should_SayWhetherTheJobAsksAgainByItself()
    {
        var failed = Requested();
        failed.Fail(Now.AddHours(2), "the render failed", Now.AddHours(8));
        var done = Requested();
        done.Finish(Now.AddMinutes(5), [1], 1, 0);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Requested().IsDue(Now.AddDays(9), "v9 radius 5"), Is.False, "Being made");
            Assert.That((failed.IsDue(Now.AddHours(7), Recipe), failed.IsDue(Now.AddHours(8), Recipe)), Is.EqualTo((false, true)), "A failed one, once its retry has come");
            Assert.That((done.IsDue(Now.AddDays(9), Recipe), done.IsDue(Now, "v9 radius 5")), Is.EqualTo((false, true)), "A done one, when models are asked another way now");
        }
    }
}
