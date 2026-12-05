using Microsoft.Extensions.Logging.Testing;
using GrifballWebApp.Application.Historical;
using GrifballWebApp.Domain.Archive;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Infrastructure.Historical;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Surprenant.Grunt.Core;
using Surprenant.Grunt.Models;
using GruntUser = Surprenant.Grunt.Models.User;
using User = GrifballWebApp.Domain.Players.User;

namespace GrifballWebApp.Infrastructure.Test;

/// <summary>
/// XuidLookupWorker.RunUntilDoneAsync: batch after batch of placeholders looked up, each in a scope of its own, until a
/// batch comes back short; between two lookups of a batch, the throttle's wait. On a real (temp-file SQLite)
/// GrifballContext behind a small DI container, with Halo substituted and the throttle recorded instead of waited.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class XuidLookupWorkerTests : SqliteContextFixture
{
    private readonly IHaloInfiniteClient _halo = Substitute.For<IHaloInfiniteClient>();
    private readonly List<TimeSpan> _waits = [];
    private ServiceProvider _provider = null!;
    private readonly FakeLogger<XuidLookupWorker> _log = new();
    private static readonly string[] BatchLines = ["XUID lookups: 2 found, 0 not found, 0 failed, 2 claims", "XUID lookups: 1 found, 0 not found, 0 failed, 1 claims"];
    private static readonly string[] SkippedThenFoundLines = ["XUID lookups: 2 names that can't be gamertags skipped", "XUID lookups: 1 found, 0 not found, 0 failed, 1 claims"];

    private XuidLookupWorker Worker(int batchSize, int lookupsPerMinute = 6000, bool enabled = true)
    {
        var options = Options.Create(new XuidLookupOptions { BatchSize = batchSize, LookupsPerMinute = lookupsPerMinute, Enabled = enabled });
        var services = new ServiceCollection();
        services.AddDbContext<GrifballContext>(o => o.UseGrifballDatabase(DatabaseProvider.Sqlite, ConnectionString));
        services.AddScoped(sp => new XuidLookupService(sp.GetRequiredService<GrifballContext>(), _halo, new GamertagMatching(sp.GetRequiredService<GrifballContext>()),
            options, new FakeTimeProvider(new DateTimeOffset(2026, 11, 13, 12, 0, 0, TimeSpan.Zero)))
        {
            Delay = (wait, _) =>
            {
                lock (_waits)
                    _waits.Add(wait);
                return Task.CompletedTask;
            },
        });
        _provider = services.BuildServiceProvider();
        return new XuidLookupWorker(_provider.GetRequiredService<IServiceScopeFactory>(), new XuidLookupSignal(), options, _log);
    }

    [TearDown]
    public async Task DisposeProvider()
    {
        if (_provider is not null)
            await _provider.DisposeAsync();
    }

    private async Task AddPlaceholdersAsync(params string[] gamertags)
    {
        foreach (var gamertag in gamertags)
        {
            Context.Users.Add(User.ImportPlaceholder($"historical:{gamertag}", gamertag, null));
            _halo.UserByGamertag(gamertag).Returns(new HaloApiResultContainer<GruntUser, HaloApiErrorContainer>(
                new GruntUser { xuid = $"{100 + gamertags.ToList().IndexOf(gamertag)}", gamertag = gamertag }, null!));
        }
        await Context.SaveChangesAsync();
    }

    [Test]
    public async Task RunUntilDone_WhileAnImportIsPending_LooksUpNothing()
    {
        await AddPlaceholdersAsync("Alpha");
        Context.HistoricalImportJobs.Add(HistoricalImportJob.Upload("{}"));
        await Context.SaveChangesAsync();
        using var worker = Worker(batchSize: 2);

        var looked = await worker.RunUntilDoneAsync(CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(looked, Is.Zero);
            Assert.That(await Context.XuidLookups.AnyAsync(), Is.False, "still due once the import ends");
        }
        await _halo.DidNotReceiveWithAnyArgs().UserByGamertag(default!);
    }

    private async Task AddJob(HistoricalImportJob job, bool? finished, bool running = false)
    {
        Context.HistoricalImportJobs.Add(job);
        await Context.SaveChangesAsync();
        if (finished is null && !running)
            return;
        var now = new DateTime(2026, 11, 13, 12, 0, 0, DateTimeKind.Utc);
        var claim = await HistoricalImportJob.ClaimAsync(Context.HistoricalImportJobs, job.HistoricalImportJobID, now);
        if (finished is bool succeeded)
            await HistoricalImportJob.FinishAsync(Context.HistoricalImportJobs, job.HistoricalImportJobID, claim!.Value, succeeded, null, null, now.AddMinutes(1));
    }

    [Test]
    public async Task RunUntilDone_WhileAnImportRuns_LooksUpNothing()
    {
        await AddPlaceholdersAsync("Alpha");
        await AddJob(HistoricalImportJob.Upload("{}"), finished: null, running: true);
        using var worker = Worker(batchSize: 2);

        Assert.That(await worker.RunUntilDoneAsync(CancellationToken.None), Is.Zero);
    }

    [TestCase("finished import")]
    [TestCase("failed import")]
    [TestCase("queued refresh")]
    [TestCase("queued preview")]
    public async Task RunUntilDone_LooksUpBesideAJobThatLinksNothing(string which)
    {
        await AddPlaceholdersAsync("Alpha");
        await AddJob(which switch
        {
            "queued refresh" => HistoricalImportJob.Refresh(),
            "queued preview" => HistoricalImportJob.Preview(),
            _ => HistoricalImportJob.Upload("{}"),
        }, finished: which switch { "finished import" => true, "failed import" => false, _ => null });
        using var worker = Worker(batchSize: 2);

        Assert.That(await worker.RunUntilDoneAsync(CancellationToken.None), Is.EqualTo(1));
    }

    [Test]
    public async Task RunUntilDone_Disabled_StillSettles_AndReopensWhenTheLinkIsTakenAway()
    {
        Context.XboxUsers.Add(XboxUser.FromXbox(100, "Alpha"));
        var placeholder = User.ImportPlaceholder("historical:Alpha", "Alpha", 100);
        Context.Users.Add(placeholder);
        await Context.SaveChangesAsync();
        Context.GamertagClaims.Add(GamertagClaim.FromXuidLookup(100, "Alpha", "ALPHA", placeholder.Id, "Alpha", DateTime.UtcNow));
        await Context.SaveChangesAsync();
        using var worker = Worker(batchSize: 2, enabled: false);

        await worker.RunUntilDoneAsync(CancellationToken.None);
        Context.ChangeTracker.Clear();
        var settled = (await Context.GamertagClaims.AsNoTracking().SingleAsync()).Status;
        // A sysadmin takes the account off it again, its sign-in with it
        await Context.UserLogins.Where(l => l.UserId == placeholder.Id).ExecuteDeleteAsync();
        var untied = await Context.Users.SingleAsync(u => u.Id == placeholder.Id);
        untied.UntieXbox();
        await Context.SaveChangesAsync();
        await worker.RunUntilDoneAsync(CancellationToken.None);

        Context.ChangeTracker.Clear();
        Assert.That((settled, (await Context.GamertagClaims.AsNoTracking().SingleAsync()).Status),
            Is.EqualTo((GamertagClaimStatus.Approved, GamertagClaimStatus.Pending)));
    }

    [Test]
    public async Task RunUntilDone_SettlesThePendingLookupClaimsOfPlaceholdersLinkedSince()
    {
        Context.XboxUsers.AddRange(XboxUser.FromXbox(100, "Alpha"), XboxUser.FromXbox(200, "Bravo"), XboxUser.FromXbox(300, "Other"));
        var same = User.ImportPlaceholder("historical:Alpha", "Alpha", 100);
        var other = User.ImportPlaceholder("historical:Bravo", "Bravo", 300);
        Context.Users.AddRange(same, other);
        await Context.SaveChangesAsync();
        Context.GamertagClaims.AddRange(GamertagClaim.FromXuidLookup(100, "Alpha", "ALPHA", same.Id, "Alpha", DateTime.UtcNow),
            GamertagClaim.FromXuidLookup(200, "Bravo", "BRAVO", other.Id, "Bravo", DateTime.UtcNow));
        await Context.SaveChangesAsync();
        using var worker = Worker(batchSize: 2);

        await worker.RunUntilDoneAsync(CancellationToken.None);

        Context.ChangeTracker.Clear();
        var claims = await Context.GamertagClaims.AsNoTracking().OrderBy(c => c.XboxUserID).Select(c => c.Status).ToListAsync();
        Assert.That(claims, Is.EqualTo(new[] { GamertagClaimStatus.Approved, GamertagClaimStatus.Rejected }));
    }

    [Test]
    public async Task RunUntilDone_BatchAfterBatch_UntilNoneIsDue()
    {
        await AddPlaceholdersAsync("Alpha", "Bravo", "Charlie");
        using var worker = Worker(batchSize: 2);

        var looked = await worker.RunUntilDoneAsync(CancellationToken.None);

        Context.ChangeTracker.Clear();
        var lookups = await Context.XuidLookups.AsNoTracking().Select(l => l.Status).ToListAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(looked, Is.EqualTo(3));
            Assert.That(lookups, Has.Count.EqualTo(3).And.All.EqualTo(XuidLookupStatus.Found));
            // Two batches (2, then 1): one wait between the first batch's two lookups
            Assert.That(_waits, Is.EqualTo(new[] { TimeSpan.FromMinutes(1) / 6000 }));
            Assert.That(_log.At(Microsoft.Extensions.Logging.LogLevel.Information),
                Is.EqualTo(BatchLines), "a line a batch");
        }
        await _halo.Received(3).UserByGamertag(Arg.Any<string>());
    }

    [Test]
    public async Task RunUntilDone_Disabled_LooksUpNothing_AndLeavesThemDue()
    {
        await AddPlaceholdersAsync("Alpha", "Bravo");
        using var worker = Worker(batchSize: 2, enabled: false);

        var looked = await worker.RunUntilDoneAsync(CancellationToken.None);

        Context.ChangeTracker.Clear();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(looked, Is.Zero);
            Assert.That(await Context.XuidLookups.AnyAsync(), Is.False, "nothing recorded: still due when enabled again");
        }
        await _halo.DidNotReceiveWithAnyArgs().UserByGamertag(default!);
    }

    [Test]
    public async Task RunUntilDone_Throttled_StopsAtOnce_AndPausesForTheRetryAfter()
    {
        await AddPlaceholdersAsync("Alpha", "Bravo", "Charlie");
        _halo.UserByGamertag("Bravo").Returns(new HaloApiResultContainer<GruntUser, HaloApiErrorContainer>(null!,
            new HaloApiErrorContainer { Code = 429, RetryAfter = TimeSpan.FromMinutes(5) }));
        using var worker = Worker(batchSize: 2);

        var looked = await worker.RunUntilDoneAsync(CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(looked, Is.EqualTo(1), "Alpha; Bravo was turned away and nothing after it asked");
            Assert.That(worker.PausedFor, Is.EqualTo(TimeSpan.FromMinutes(5)));
        }
        await _halo.DidNotReceive().UserByGamertag("Charlie");
    }

    [Test]
    public async Task RunUntilDone_NotThrottled_DoesNotPause()
    {
        await AddPlaceholdersAsync("Alpha");
        using var worker = Worker(batchSize: 2);

        await worker.RunUntilDoneAsync(CancellationToken.None);

        Assert.That(worker.PausedFor, Is.Null);
    }

    [TestCase(5, 5, TestName = "WaitForNextRun_AfterAThrottledRun_WaitsItsRetryAfter")]
    [TestCase(0.25, 1, TestName = "WaitForNextRun_AfterAThrottledRun_WaitsAtLeastThePollInterval")]
    public async Task WaitForNextRun_AfterAThrottledRun(double retryAfterMinutes, double waitedMinutes)
    {
        await AddPlaceholdersAsync("Alpha");
        _halo.UserByGamertag("Alpha").Returns(new HaloApiResultContainer<GruntUser, HaloApiErrorContainer>(null!,
            new HaloApiErrorContainer { Code = 429, RetryAfter = TimeSpan.FromMinutes(retryAfterMinutes) }));
        using var worker = Worker(batchSize: 2);
        var delays = new List<TimeSpan>();
        worker.Delay = (wait, _) => { delays.Add(wait); return Task.CompletedTask; };

        await worker.RunUntilDoneAsync(CancellationToken.None);
        await worker.WaitForNextRunAsync(CancellationToken.None);

        Assert.That(delays, Is.EqualTo(new[] { TimeSpan.FromMinutes(waitedMinutes) }), "the default PollInterval is a minute");
    }

    [Test]
    public async Task WaitForNextRun_AfterAnUnthrottledRun_WaitsForTheSignalOrPollInterval_NotTheDelay()
    {
        using var worker = Worker(batchSize: 2);
        var delayed = false;
        worker.Delay = (_, _) => { delayed = true; return Task.CompletedTask; };
        await worker.RunUntilDoneAsync(CancellationToken.None);

        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
        using (Assert.EnterMultipleScope())
        {
            await Assert.CatchAsync<OperationCanceledException>(async () => await worker.WaitForNextRunAsync(cancel.Token), "waits on the signal, up to PollInterval");
            Assert.That(delayed, Is.False);
        }
    }

    [Test]
    public async Task RunUntilDone_NothingDue_LooksUpNothing()
    {
        using var worker = Worker(batchSize: 2);

        Assert.That(await worker.RunUntilDoneAsync(CancellationToken.None), Is.Zero);
        await _halo.DidNotReceiveWithAnyArgs().UserByGamertag(default!);
    }

    [Test]
    public async Task RunUntilDone_AFullLastBatch_LooksOnceMore_ThenStops()
    {
        await AddPlaceholdersAsync("Alpha", "Bravo");
        using var worker = Worker(batchSize: 1, lookupsPerMinute: 60);

        var looked = await worker.RunUntilDoneAsync(CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(looked, Is.EqualTo(2));
            Assert.That(_waits, Is.Empty, "one lookup a batch: nothing to wait between");
        }
    }

    [Test]
    public async Task RunUntilDone_ABatchOfNamesThatAreNotGamertags_GoesOnToTheNextBatch()
    {
        // Ordered by id: the first batch is both names that can't be gamertags, the real one comes after
        await AddPlaceholdersAsync("Bowdery(1)(G)", "Blubun(G)", "Alpha");
        using var worker = Worker(batchSize: 2);

        var looked = await worker.RunUntilDoneAsync(CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(looked, Is.EqualTo(1), "only Alpha was asked about");
            Assert.That(_log.At(Microsoft.Extensions.Logging.LogLevel.Information), Is.EqualTo(SkippedThenFoundLines));
        }
        await _halo.Received(1).UserByGamertag("Alpha");
        await _halo.DidNotReceive().UserByGamertag("Bowdery(1)(G)");
    }
}
