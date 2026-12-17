using GrifballWebApp.Application.Jobs;
using GrifballWebApp.Application.MatchDetails;
using GrifballWebApp.Domain.Halo;
using GrifballWebApp.Infrastructure.HaloInfinite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Quartz;

namespace GrifballWebApp.Infrastructure.Test;

/// <summary>
/// The Spartan clips kept in the database: asked of the render service (a fake here) for each weapon class, put off while
/// it builds them, checked again daily; over a temp-file SQLite database.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class SpartanClipsTests : SqliteContextFixture
{
    private static readonly DateTimeOffset Start = new(2026, 12, 17, 2, 0, 0, TimeSpan.Zero);
    /// <summary>The files the job keeps: one a key (each weapon class's clips and first-person clips, and the ball model).</summary>
    private static readonly int Kept = SpartanClips.Keys.Count;

    private sealed class Renderer : ISpartanAnimations
    {
        public List<(string WeaponClass, string? IfNoneMatch)> Asked { get; } = [];
        public Func<string, string?, SpartanAnimationsAnswer> Answer { get; set; } = (_, _) => Of(1);

        public Task<SpartanAnimationsAnswer> FetchAsync(string weaponClass, string? ifNoneMatch, CancellationToken ct)
        {
            Asked.Add((weaponClass, ifNoneMatch));
            return Task.FromResult(Answer(weaponClass, ifNoneMatch));
        }
    }

    private static readonly byte[] Pair = [1, 1];

    private static SpartanAnimationsAnswer Of(byte content, string? etag = "\"v1\"") => new(SpartanAnimationsOutcome.File, [content, content], etag);

    private readonly Renderer _renderer = new();
    private readonly FakeTimeProvider _time = new(Start);
    private readonly SpartanClipsOptions _options = new();

    private SpartanClipsSource Source() => new(Context, _renderer, Options.Create(_options), _time, NullLogger<SpartanClipsSource>.Instance);

    private async Task<Dictionary<string, SpartanClips>> RowsAsync()
    {
        Context.ChangeTracker.Clear();
        return await Context.SpartanClips.AsNoTracking().Include(c => c.File).ToDictionaryAsync(c => c.WeaponClass);
    }

    [Test]
    public async Task RunAsync_Should_KeepEveryClassesFile_When_NoneIsKept()
    {
        var report = await Source().RunAsync();

        var rows = await RowsAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((report.Asked, report.Kept, report.Unchanged, report.NotReady, report.Refused, report.Unreachable), Is.EqualTo((Kept, Kept, 0, 0, 0, false)));
            Assert.That(rows.Keys, Is.EquivalentTo(SpartanClips.Keys));
            Assert.That(rows.Values.All(c => c.State == SpartanClipsState.Done && c.Version == SpartanClipsSource.Version
                && c.RendererETag == "\"v1\"" && c.File!.Content.SequenceEqual(Pair) && c.FetchedAt == Start.UtcDateTime && c.ContentHash.Length == 32), Is.True);
            Assert.That(_renderer.Asked.Select(a => a.IfNoneMatch), Has.All.Null, "Nothing kept to ask about");
        }
    }

    [Test]
    public async Task RunAsync_Should_AskNothing_When_EveryFileIsKeptAndCheckedLately()
    {
        await Source().RunAsync();
        _renderer.Asked.Clear();
        _time.Advance(TimeSpan.FromHours(23));

        var report = await Source().RunAsync();

        Assert.That((report.Asked, _renderer.Asked), Is.EqualTo((0, new List<(string, string?)>())));
    }

    [Test]
    public async Task RunAsync_Should_TryAgainAtTheRetryAfter_When_TheRenderServiceIsStillBuilding()
    {
        _renderer.Answer = (_, _) => new SpartanAnimationsAnswer(SpartanAnimationsOutcome.NotReady, RetryAfter: TimeSpan.FromSeconds(45));

        var report = await Source().RunAsync();
        var rows = await RowsAsync();
        _renderer.Asked.Clear();
        _time.Advance(TimeSpan.FromSeconds(44));
        var early = await Source().RunAsync();
        _time.Advance(TimeSpan.FromSeconds(1));
        _renderer.Answer = (_, _) => Of(2);
        var later = await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((report.NotReady, report.Kept, early.Asked, later.Kept), Is.EqualTo((Kept, 0, 0, Kept)));
            Assert.That(rows.Values.All(c => c.State == SpartanClipsState.Waiting && c.Error == null && c.RetryAfter == Start.UtcDateTime.AddSeconds(45) && c.File == null), Is.True);
            Assert.That((await RowsAsync()).Values.All(c => c.State == SpartanClipsState.Done), Is.True);
        }
    }

    [Test]
    public async Task RunAsync_Should_KeepTheWaitWithinReason_When_TheRenderServiceNamesNoneOrAnOddOne()
    {
        // Four odd waits, then (for the other keys) none named
        var waits = new Queue<TimeSpan?>([null, TimeSpan.Zero, TimeSpan.FromDays(1), TimeSpan.FromSeconds(30), .. Enumerable.Repeat<TimeSpan?>(null, Kept - 4)]);
        _renderer.Answer = (_, _) => new SpartanAnimationsAnswer(SpartanAnimationsOutcome.NotReady, RetryAfter: waits.Dequeue());

        await Source().RunAsync();

        var retries = (await RowsAsync()).OrderBy(r => r.Key).Select(r => r.Value.RetryAfter - Start.UtcDateTime).ToList();
        TimeSpan?[] expected = [TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(10), .. Enumerable.Repeat<TimeSpan?>(TimeSpan.FromMinutes(1), Kept - 4)];
        Assert.That(retries, Is.EquivalentTo(expected));
    }

    [Test]
    public async Task RunAsync_Should_NotCallItAFailure_When_TheRenderServiceIsBuilding()
    {
        _renderer.Answer = (_, _) => new SpartanAnimationsAnswer(SpartanAnimationsOutcome.NotReady);

        await Source().RunAsync();

        Assert.That((await RowsAsync()).Values.All(c => c.State == SpartanClipsState.Waiting && c.Error == null), Is.True);
    }

    [Test]
    public async Task RunAsync_Should_RecordAFailure_When_TheRenderServiceRefusesAndTryAgainAfterAnHour()
    {
        _renderer.Answer = (_, _) => new SpartanAnimationsAnswer(SpartanAnimationsOutcome.Refused, Error: "the render service answered 404");

        var report = await Source().RunAsync();
        var rows = await RowsAsync();
        _renderer.Asked.Clear();
        _time.Advance(TimeSpan.FromMinutes(59));
        var early = await Source().RunAsync();
        _time.Advance(TimeSpan.FromMinutes(1));
        var due = await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((report.Refused, early.Asked, due.Asked), Is.EqualTo((Kept, 0, Kept)));
            Assert.That(rows.Values.All(c => c.State == SpartanClipsState.Failed && c.Error == "the render service answered 404"), Is.True);
        }
    }

    [Test]
    public async Task RunAsync_Should_StopAndKeepNothing_When_TheRenderServiceDoesNotAnswer()
    {
        _renderer.Answer = (_, _) => new SpartanAnimationsAnswer(SpartanAnimationsOutcome.Unreachable);

        var report = await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((report.Unreachable, report.Asked, _renderer.Asked.Count), Is.EqualTo((true, 1, 1)), "The other classes would not answer either");
            Assert.That(await RowsAsync(), Is.Empty, "No error row: it is asked again next run");
        }
    }

    [Test]
    public async Task RunAsync_Should_KeepServingTheFile_When_TheDailyCheckFindsTheRenderServiceDown()
    {
        await Source().RunAsync();
        _time.Advance(TimeSpan.FromDays(1));
        _renderer.Answer = (_, _) => new SpartanAnimationsAnswer(SpartanAnimationsOutcome.Unreachable);

        var report = await Source().RunAsync();

        var rows = await RowsAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Unreachable, Is.True);
            Assert.That(rows.Values.All(c => c.State == SpartanClipsState.Done && c.Error == null && c.File!.Content.Length == 2), Is.True);
        }
    }

    [Test]
    public async Task RunAsync_Should_AskWithTheETagAndKeepTheFile_When_TheRenderServiceSaysNotModified()
    {
        await Source().RunAsync();
        _renderer.Asked.Clear();
        _time.Advance(TimeSpan.FromDays(1));
        _renderer.Answer = (_, _) => new SpartanAnimationsAnswer(SpartanAnimationsOutcome.NotModified);

        var report = await Source().RunAsync();

        var rows = await RowsAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((report.Unchanged, report.Kept), Is.EqualTo((Kept, 0)));
            Assert.That(_renderer.Asked.Select(a => a.IfNoneMatch), Is.EqualTo(Enumerable.Repeat("\"v1\"", Kept)));
            Assert.That(rows.Values.All(c => c.CheckedAt == Start.UtcDateTime.AddDays(1) && c.FetchedAt == Start.UtcDateTime), Is.True);
        }
    }

    [Test]
    public async Task RunAsync_Should_ReplaceTheFile_When_TheRenderServiceGivesANewerOne()
    {
        await Source().RunAsync();
        var before = (await RowsAsync())["hammer"].ContentHash;
        _time.Advance(TimeSpan.FromDays(1));
        _renderer.Answer = (_, _) => Of(9, "\"v2\"");

        var report = await Source().RunAsync();

        var rows = await RowsAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Kept, Is.EqualTo(Kept));
            Assert.That(rows["hammer"].File!.Content, Is.EqualTo(new byte[] { 9, 9 }));
            Assert.That((rows["hammer"].ContentHash, rows["hammer"].RendererETag, rows["hammer"].FetchedAt), Is.EqualTo((rows["hammer"].ContentHash, "\"v2\"", (DateTime?)Start.UtcDateTime.AddDays(1))));
            Assert.That(rows["hammer"].ContentHash, Is.Not.EqualTo(before));
            Assert.That(await Context.Set<SpartanClipsFile>().CountAsync(), Is.EqualTo(Kept), "One file's row a class");
        }
    }

    [Test]
    public async Task RunAsync_Should_OnlyCheck_When_TheRenderServiceSendsNoETagAndTheFileIsTheSame()
    {
        _renderer.Answer = (_, _) => Of(1, null);
        await Source().RunAsync();
        _renderer.Asked.Clear();
        _time.Advance(TimeSpan.FromDays(1));

        var report = await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((report.Kept, report.Unchanged), Is.EqualTo((0, Kept)));
            Assert.That(_renderer.Asked.Select(a => a.IfNoneMatch), Has.All.Null, "It sent no ETag to ask with");
            Assert.That((await RowsAsync()).Values.All(c => c.CheckedAt == Start.UtcDateTime.AddDays(1)), Is.True);
        }
    }

    [Test]
    public async Task RunAsync_Should_FetchWholeAgain_When_ItWasFetchedByAnOlderVersionOfTheApp()
    {
        await Source().RunAsync();
        Context.ChangeTracker.Clear();
        await Context.SpartanClips.ExecuteUpdateAsync(s => s.SetProperty(c => c.Version, SpartanClipsSource.Version - 1));
        _renderer.Asked.Clear();
        _renderer.Answer = (_, _) => Of(5);

        var report = await Source().RunAsync();

        var rows = await RowsAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Kept, Is.EqualTo(Kept));
            Assert.That(_renderer.Asked.Select(a => a.IfNoneMatch), Has.All.Null, "Not asked about: the new version wants the file");
            Assert.That(rows.Values.All(c => c.Version == SpartanClipsSource.Version && c.File!.Content[0] == 5), Is.True);
        }
    }

    [Test]
    public async Task RunAsync_Should_KeepTheFileAndTryLater_When_ARefreshIsRefusedOrNotReady()
    {
        await Source().RunAsync();
        _time.Advance(TimeSpan.FromDays(1));
        _renderer.Answer = (cls, _) => cls == "hammer"
            ? new SpartanAnimationsAnswer(SpartanAnimationsOutcome.NotReady, RetryAfter: TimeSpan.FromMinutes(2))
            : new SpartanAnimationsAnswer(SpartanAnimationsOutcome.Refused, Error: "gone");

        await Source().RunAsync();
        _renderer.Asked.Clear();
        var soon = await Source().RunAsync();

        var rows = await RowsAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(soon.Asked, Is.Zero, "Put off");
            Assert.That(rows.Values.All(c => c.State == SpartanClipsState.Done && c.Error == null && c.File!.Content.Length == 2), Is.True);
            Assert.That(rows["hammer"].RetryAfter, Is.EqualTo(Start.UtcDateTime.AddDays(1).AddMinutes(2)));
            Assert.That(rows["ball"].RetryAfter, Is.EqualTo(Start.UtcDateTime.AddDays(1).AddHours(1)));
        }
    }

    [Test]
    public async Task RunAsync_Should_AskForNothing_When_TurnedOff()
    {
        _options.Enabled = false;

        var report = await Source().RunAsync();

        Assert.That((report.Disabled, _renderer.Asked), Is.EqualTo((true, new List<(string, string?)>())));
    }

    [Test]
    public void Report_Should_SayWhatTheRunDid()
    {
        var idle = SpartanClipsJob.Report(new SpartanClipsReport());
        var off = SpartanClipsJob.Report(new SpartanClipsReport { Disabled = true });
        var done = SpartanClipsJob.Report(new SpartanClipsReport { Asked = 3, Kept = 3 });
        var building = SpartanClipsJob.Report(new SpartanClipsReport { Asked = 3, NotReady = 3 });
        var down = SpartanClipsJob.Report(new SpartanClipsReport { Asked = 1, Unreachable = true });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(idle.Summary, Does.Contain("kept and checked"));
            Assert.That(off.Summary, Does.Contain("SpartanClips:Enabled"));
            Assert.That(done.Summary, Does.StartWith("3 files kept"));
            Assert.That(down.Summary, Does.Contain("did not answer"));
            Assert.That(new[] { idle.Result, off.Result, done.Result, building.Result, down.Result },
                Is.EqualTo(new[] { JobRunResult.Skipped, JobRunResult.Skipped, JobRunResult.Succeeded, JobRunResult.Succeeded, JobRunResult.Failed }));
        }
    }

    [Test]
    public async Task Execute_Should_GiveTheRunsReportToTheJobsPage()
    {
        var context = Substitute.For<IJobExecutionContext>();

        await new SpartanClipsJob(Source()).Execute(context);

        var report = (JobRunReport)context.Result!;
        Assert.That((report.Result, report.Summary), Is.EqualTo((JobRunResult.Succeeded, $"{Kept} files kept, 0 unchanged, 0 not ready at the render service, 0 refused")));
    }

    [Test]
    public async Task RunAsync_Should_SayWhyInGeneral_When_TheRenderServiceRefusesWithoutSayingWhy()
    {
        _renderer.Answer = (_, _) => new SpartanAnimationsAnswer(SpartanAnimationsOutcome.Refused);

        await Source().RunAsync();

        Assert.That((await RowsAsync()).Values.All(c => c.Error == "the render service gave no clips"), Is.True);
    }

    [Test]
    public void Definition_Should_RunEveryMinute()
    {
        var trigger = SpartanClipsJob.Definition.DefaultTrigger(Start);

        Assert.That((trigger.Key.Name, ((ISimpleTrigger)trigger).RepeatInterval), Is.EqualTo(("spartan-clips", TimeSpan.FromMinutes(1))));
    }

    [Test]
    public async Task Files_Should_ServeTheKeptFileAndItsVersion_AndNothingBeforeOne()
    {
        var files = new SpartanClipFiles(Context);
        var (earlyVersion, early) = (await files.VersionAsync("hammer", CancellationToken.None), await files.OpenAsync("hammer", CancellationToken.None));
        _renderer.Answer = (cls, _) => cls == "ball" ? new SpartanAnimationsAnswer(SpartanAnimationsOutcome.NotReady) : Of(4);
        await Source().RunAsync();

        var version = await files.VersionAsync("hammer", CancellationToken.None);
        await using var file = await files.OpenAsync("hammer", CancellationToken.None);
        using var read = new MemoryStream();
        await file!.Content.CopyToAsync(read);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((earlyVersion, early), Is.EqualTo(((string?)null, (CourtModelContent?)null)));
            Assert.That(version, Has.Length.EqualTo(32));
            Assert.That(read.ToArray(), Is.EqualTo(new byte[] { 4, 4 }));
            Assert.That(await files.VersionAsync("ball", CancellationToken.None), Is.Null, "Waiting: nothing to serve");
        }
    }

    [Test]
    public async Task Files_Should_ServeTheBallModelUnderItsOwnKey_AndNotAsAWeaponClassesClips()
    {
        _renderer.Answer = (cls, _) => Of(cls == SpartanClips.BallModel ? (byte)7 : (byte)4);
        await Source().RunAsync();
        var files = new SpartanClipFiles(Context);

        await using var file = await files.OpenAsync(SpartanClips.BallModel, CancellationToken.None);
        using var read = new MemoryStream();
        await file!.Content.CopyToAsync(read);

        Assert.That(read.ToArray(), Is.EqualTo(new byte[] { 7, 7 }));
    }

    private static (SpartanClipsNudge Nudge, IJobControl Control, FakeTimeProvider Time) NudgeOf()
    {
        var control = Substitute.For<IJobControl>();
        var services = new ServiceCollection().AddSingleton(control).BuildServiceProvider();
        var time = new FakeTimeProvider(Start);
        return (new SpartanClipsNudge(services.GetRequiredService<IServiceScopeFactory>(), time, NullLogger<SpartanClipsNudge>.Instance), control, time);
    }

    [Test]
    public async Task Nudge_Should_RunTheJobNow_AtMostOnceInAWhile()
    {
        var (nudge, control, time) = NudgeOf();

        await nudge.NudgeAsync(CancellationToken.None);
        await nudge.NudgeAsync(CancellationToken.None);
        time.Advance(SpartanClipsNudge.Gap);
        await nudge.NudgeAsync(CancellationToken.None);

        await control.Received(2).RunNow("recurring", "spartan-clips", null, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Nudge_Should_NotFail_When_TheJobCannotBeStarted()
    {
        var (nudge, control, _) = NudgeOf();
        control.RunNow(default!, default!, default, default).ReturnsForAnyArgs<Task<JobControlResult>>(_ => throw new InvalidOperationException("no scheduler"));

        Assert.That(async () => await nudge.NudgeAsync(CancellationToken.None), Throws.Nothing);
    }
}
