using GrifballWebApp.Domain.Halo;

namespace GrifballWebApp.Domain.Test;

/// <summary>
/// A weapon class's Spartan clips and their file as one aggregate: asked of the render service, then kept, checked again
/// or put off, through its methods alone, which refuse the moves no set of clips makes.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class SpartanClipsAggregateTests
{
    private static readonly DateTime Now = new(2026, 12, 17, 2, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan Day = TimeSpan.FromDays(1);
    private static readonly string[] Classes = ["hammer", "sword", "ball"];

    private static SpartanClips Kept(int version = 1)
    {
        var clips = SpartanClips.Ask("hammer");
        clips.Finish(Now, version, [1, 2, 3], "abc", "\"tag\"");
        return clips;
    }

    [Test]
    public void Ask_Should_BeWaiting_When_AWeaponClassHasNoClips()
    {
        var clips = SpartanClips.Ask("sword");

        using (Assert.EnterMultipleScope())
        {
            Assert.That((clips.WeaponClass, clips.State, clips.File, clips.FetchedAt, clips.CheckedAt, clips.RetryAfter, clips.Error),
                Is.EqualTo(("sword", SpartanClipsState.Waiting, (SpartanClipsFile?)null, (DateTime?)null, (DateTime?)null, (DateTime?)null, (string?)null)));
            Assert.That(() => SpartanClips.Ask("rifle"), Throws.ArgumentException, "Not a class there are clips for");
            Assert.That(SpartanClips.WeaponClasses, Is.EquivalentTo(Classes));
            Assert.That(SpartanClips.Keys, Is.EquivalentTo([.. Classes, "fp-hammer", "fp-sword", "fp-ball", "ball-model", "thruster-model", "sounds", "medals", "shared"]),
                "The first-person clips and the ball model are kept beside the clips");
            Assert.That(SpartanClips.Ask(SpartanClips.FirstPersonKey("sword")).WeaponClass, Is.EqualTo("fp-sword"));
            Assert.That(SpartanClips.Keys.Max(k => k.Length), Is.LessThanOrEqualTo(SpartanClips.MaxWeaponClassLength), "Every key fits its column");
            Assert.That(SpartanClips.Ask(SpartanClips.BallModel).WeaponClass, Is.EqualTo("ball-model"));
        }
    }

    [Test]
    public void Finish_Should_KeepTheFileAndWhatNamesIt_When_TheRenderServiceGaveIt()
    {
        var clips = Kept(2);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((clips.State, clips.Version, clips.ContentHash, clips.RendererETag, clips.FetchedAt, clips.CheckedAt),
                Is.EqualTo((SpartanClipsState.Done, 2, "abc", "\"tag\"", (DateTime?)Now, (DateTime?)Now)));
            Assert.That(clips.File!.Content, Is.EqualTo(new byte[] { 1, 2, 3 }));
            Assert.That((clips.File.WeaponClass, clips.File.Clips), Is.EqualTo(("hammer", clips)));
        }
    }

    [Test]
    public void Finish_Should_ReplaceTheFileAndClearAFailure_When_ClipsAreFetchedAgain()
    {
        var clips = SpartanClips.Ask("ball");
        clips.Fail("the render service has none", Now.AddHours(1));
        clips.Finish(Now.AddHours(2), 1, [1], "a", null);
        var file = clips.File;

        clips.Finish(Now.AddDays(1), 2, [9, 9], "b", "\"t\"");

        using (Assert.EnterMultipleScope())
        {
            Assert.That((clips.State, clips.Error, clips.RetryAfter, clips.ContentHash, clips.RendererETag, clips.Version), Is.EqualTo((SpartanClipsState.Done, (string?)null, (DateTime?)null, "b", "\"t\"", 2)));
            Assert.That(clips.File, Is.SameAs(file), "The file's row stays");
            Assert.That(clips.File!.Content, Is.EqualTo(new byte[] { 9, 9 }));
        }
    }

    [Test]
    public void Finish_Should_Throw_When_ThereIsNoFileOrNoName()
    {
        var clips = SpartanClips.Ask("hammer");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => clips.Finish(Now, 1, [], "a", null), Throws.ArgumentException);
            Assert.That(() => clips.Finish(Now, 1, null!, "a", null), Throws.ArgumentNullException);
            Assert.That(() => clips.Finish(Now, 1, [1], " ", null), Throws.ArgumentException);
            Assert.That(() => clips.Finish(Now, 1, [1], new string('a', SpartanClips.MaxHashLength + 1), null), Throws.ArgumentException);
            Assert.That(() => clips.Finish(Now, 1, [1], "a", new string('t', SpartanClips.MaxETagLength + 1)), Throws.ArgumentException);
            Assert.That(clips.State, Is.EqualTo(SpartanClipsState.Waiting), "Left as it was");
        }
    }

    [Test]
    public void Confirm_Should_OnlyNoteTheCheck_When_TheKeptFileIsStillTheRenderServices()
    {
        var clips = Kept();
        clips.NotReady(Now.AddMinutes(5));

        clips.Confirm(Now.AddDays(1));

        using (Assert.EnterMultipleScope())
        {
            Assert.That((clips.CheckedAt, clips.FetchedAt, clips.RetryAfter, clips.State), Is.EqualTo(((DateTime?)Now.AddDays(1), (DateTime?)Now, (DateTime?)null, SpartanClipsState.Done)));
            Assert.That(() => SpartanClips.Ask("ball").Confirm(Now), Throws.InvalidOperationException, "Nothing kept to confirm");
        }
    }

    [Test]
    public void NotReady_Should_Wait_When_TheRenderServiceIsStillMakingTheClips()
    {
        var clips = SpartanClips.Ask("hammer");

        clips.NotReady(Now.AddSeconds(30));

        using (Assert.EnterMultipleScope())
        {
            Assert.That((clips.State, clips.RetryAfter, clips.Error), Is.EqualTo((SpartanClipsState.Waiting, (DateTime?)Now.AddSeconds(30), (string?)null)));
            Assert.That(clips.IsDue(Now.AddSeconds(29), 1, Day), Is.False);
            Assert.That(clips.IsDue(Now.AddSeconds(30), 1, Day), Is.True);
        }
    }

    [Test]
    public void NotReady_Should_KeepTheFileAndItsState_When_AFileIsKept()
    {
        var clips = Kept();

        clips.NotReady(Now.AddDays(1).AddMinutes(1));

        using (Assert.EnterMultipleScope())
        {
            Assert.That((clips.State, clips.File!.Content.Length, clips.Error), Is.EqualTo((SpartanClipsState.Done, 3, (string?)null)));
            Assert.That(clips.IsDue(Now.AddDays(1), 1, Day), Is.False, "Put off");
            Assert.That(clips.IsDue(Now.AddDays(1).AddMinutes(1), 1, Day), Is.True);
        }
    }

    [Test]
    public void Fail_Should_SayWhy_When_TheRenderServiceRefusedAndNothingIsKept()
    {
        var clips = SpartanClips.Ask("hammer");

        clips.Fail(new string('e', SpartanClips.MaxErrorLength + 10), Now.AddHours(1));

        using (Assert.EnterMultipleScope())
        {
            Assert.That((clips.State, clips.RetryAfter), Is.EqualTo((SpartanClipsState.Failed, (DateTime?)Now.AddHours(1))));
            Assert.That(clips.Error, Has.Length.EqualTo(SpartanClips.MaxErrorLength));
            Assert.That(clips.IsDue(Now.AddHours(1), 1, Day), Is.True);
            Assert.That(() => clips.Fail(" ", Now), Throws.ArgumentException);
        }
    }

    [Test]
    public void Fail_Should_NotMarkAKeptFileFailed_When_ARefreshIsRefused()
    {
        var clips = Kept();

        clips.Fail("gone", Now.AddDays(1).AddHours(1));

        using (Assert.EnterMultipleScope())
        {
            Assert.That((clips.State, clips.Error, clips.RetryAfter), Is.EqualTo((SpartanClipsState.Done, (string?)null, (DateTime?)Now.AddDays(1).AddHours(1))));
            Assert.That(clips.File, Is.Not.Null, "Still served");
        }
    }

    [Test]
    public void IsDue_Should_BeTrue_When_NothingIsKeptOrItIsOldOrMadeByAnOlderVersion()
    {
        var clips = Kept(1);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(SpartanClips.Ask("ball").IsDue(Now, 1, Day), Is.True, "Never fetched");
            Assert.That(clips.IsDue(Now.AddHours(23), 1, Day), Is.False, "Checked lately");
            Assert.That(clips.IsDue(Now.AddDays(1), 1, Day), Is.True, "Checked a day ago");
            Assert.That(clips.IsDue(Now, 2, Day), Is.True, "Fetched by an older version of the app");
            Assert.That(clips.NeedsWholeFile(1), Is.False);
            Assert.That(clips.NeedsWholeFile(2), Is.True);
            Assert.That(SpartanClips.Ask("ball").NeedsWholeFile(1), Is.True);
        }
    }
}
