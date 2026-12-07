using GrifballWebApp.Application.Historical;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Infrastructure.HaloInfinite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Surprenant.Grunt.Core;
using Surprenant.Grunt.Models;
using GruntUser = Surprenant.Grunt.Models.User;

namespace GrifballWebApp.Infrastructure.Test;

/// <summary>GamertagRefreshService on a real (temp-file SQLite) GrifballContext, with Halo substituted and the waits recorded.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class GamertagRefreshServiceTests : SqliteContextFixture
{
    private const long First = 2535400000000001;
    private const long Second = 2535400000000002;
    private readonly IHaloInfiniteClient _halo = Substitute.For<IHaloInfiniteClient>();
    private readonly List<TimeSpan> _waits = [];
    private readonly FakeLogger<GamertagRefreshService> _log = new();
    private static readonly string[] OldName = ["Old Name"];

    private GamertagRefreshService Service(int batchSize = 1) => new(Context, _halo,
        Options.Create(new GamertagRefreshOptions { BatchSize = batchSize, ThrottledAttempts = 2, FailedBatchesInARow = 2 }),
        new FakeTimeProvider(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero)), _log)
    {
        Delay = (wait, _) =>
        {
            _waits.Add(wait);
            return Task.CompletedTask;
        },
    };

    private static HaloApiResultContainer<List<GruntUser>, HaloApiErrorContainer> Users(long xuid, string gamertag)
        => new([new GruntUser { xuid = xuid.ToString(), gamertag = gamertag }], null!);

    private static HaloApiResultContainer<List<GruntUser>, HaloApiErrorContainer> Error(int code)
        => new(null!, new HaloApiErrorContainer { Code = code });

    private void Answers(long xuid, params HaloApiResultContainer<List<GruntUser>, HaloApiErrorContainer>[] answers)
        => _halo.Users(Arg.Is<IEnumerable<string>>(x => x.First() == xuid.ToString())).Returns(answers[0], answers[1..]);

    private async Task AddAccounts()
    {
        Context.XboxUsers.AddRange(XboxUser.FromXbox(First, "Old Name"), XboxUser.FromXbox(Second, "Same"));
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
    }

    private async Task<List<string>> HistoryOf(long xuid)
        => await Context.XboxUsers.Where(x => x.XboxUserID == xuid).SelectMany(x => x.PastGamertags).Select(h => h.Gamertag).ToListAsync();

    [Test]
    public async Task RefreshAll_StoresARename_AndKeepsTheOldGamertag_WaitingBetweenCalls()
    {
        await AddAccounts();
        Answers(First, Users(First, "New Name"));
        Answers(Second, Users(Second, "Same"));

        var report = await Service().RefreshAllAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((report.Checked, report.Renamed.Single().Now), Is.EqualTo((2, "New Name")));
            Assert.That((await Context.XboxUsers.AsNoTracking().SingleAsync(x => x.XboxUserID == First)).Gamertag, Is.EqualTo("New Name"));
            Assert.That(await HistoryOf(First), Is.EqualTo(OldName));
            Assert.That(await HistoryOf(Second), Is.Empty);
            Assert.That(_waits, Is.EqualTo(new[] { TimeSpan.FromSeconds(12) }));
        }
    }

    [Test]
    public async Task RefreshAll_WaitsOutA429_AndCarriesOn()
    {
        await AddAccounts();
        Answers(First, Error(429), Users(First, "New Name"));
        Answers(Second, Users(Second, "Same"));

        var report = await Service().RefreshAllAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Checked, Is.EqualTo(2));
            Assert.That(_waits, Does.Contain(TimeSpan.FromMinutes(5)));
        }
    }

    [Test]
    public async Task RefreshAll_ABatchHaloRefuses_IsSplit_SoOneBadAccountCostsOnlyItself()
    {
        await AddAccounts();
        _halo.Users(Arg.Any<IEnumerable<string>>()).Returns(call =>
        {
            var asked = call.Arg<IEnumerable<string>>().ToList();
            return asked.Contains(First.ToString()) ? Error(400) : Users(Second, "Newer");
        });

        var report = await Service(batchSize: 2).RefreshAllAsync();

        Assert.That((report.Checked, report.Missing), Is.EqualTo((1, 1)));
    }

    [Test]
    public async Task RefreshAll_NeverAsksAboutMadeUpAccounts()
    {
        Context.XboxUsers.Add(XboxUser.FromXbox(-5, "Smoke"));
        await Context.SaveChangesAsync();

        var report = await Service().RefreshAllAsync();

        Assert.That(report.Checked, Is.Zero);
        await _halo.DidNotReceiveWithAnyArgs().Users(default!);
    }

    [Test]
    public async Task RefreshAll_AnUnreachableHalo_CountsAsAFailedBatch()
    {
        await AddAccounts();
        _halo.Users(Arg.Any<IEnumerable<string>>()).Returns<HaloApiResultContainer<List<GruntUser>, HaloApiErrorContainer>>(_ => throw new HttpRequestException("down"));

        var error = await Assert.ThrowsAsync<GamertagRefreshException>(() => Service().RefreshAllAsync());

        Assert.That(error!.Message, Does.StartWith("2 batches"));
    }

    [Test]
    public async Task RefreshAll_ANewSpelling_IsStored_ButIsNoRename()
    {
        await AddAccounts();
        Answers(First, Users(First, "OLD NAME"));
        Answers(Second, Users(Second, "Same"));

        var report = await Service().RefreshAllAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Renamed, Is.Empty);
            Assert.That((await Context.XboxUsers.AsNoTracking().SingleAsync(x => x.XboxUserID == First)).Gamertag, Is.EqualTo("OLD NAME"));
        }
    }

    [Test]
    public async Task Check_AnAccountHaloLeavesOut_SaysSo()
    {
        await AddAccounts();
        _halo.Users(Arg.Any<IEnumerable<string>>()).Returns(new HaloApiResultContainer<List<GruntUser>, HaloApiErrorContainer>([], null!));

        var error = await Assert.ThrowsAsync<GamertagClaimException>(() => Service().CheckAsync("Old Name"));

        Assert.That(error!.Message, Is.EqualTo(GamertagRefreshService.NoGamertag));
    }

    [Test]
    public async Task Check_AGamertagLookupHaloFails_IsNotCalledUnknown()
    {
        await AddAccounts();
        _halo.UserByGamertag("Nobody").Returns(new HaloApiResultContainer<GruntUser, HaloApiErrorContainer>(null!, new HaloApiErrorContainer { Code = 500 }));

        var error = await Assert.ThrowsAsync<GamertagClaimException>(() => Service().CheckAsync("Nobody"));

        Assert.That(error!.Message, Does.StartWith("Halo couldn't be asked"));
    }

    [Test]
    public async Task RefreshAll_ARenameTheDatabaseRefuses_CountsAsAFailedBatch()
    {
        await AddAccounts();
        await Context.Database.ExecuteSqlRawAsync("CREATE TRIGGER refuse_rename BEFORE UPDATE ON \"XboxUsers\" BEGIN SELECT RAISE(ABORT, 'taken'); END");
        Answers(First, Users(First, "New Name"));
        Answers(Second, Users(Second, "Same"));

        var error = await Assert.ThrowsAsync<GamertagRefreshException>(() => Service().RefreshAllAsync());

        Assert.That(error!.Message, Does.StartWith("1 batches"));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task Check_AGamertagLookupThatThrowsOrIsThrottled_SaysSo(bool throws)
    {
        await AddAccounts();
        if (throws)
            _halo.UserByGamertag("Nobody").Returns<HaloApiResultContainer<GruntUser, HaloApiErrorContainer>>(_ => throw new HttpRequestException("down"));
        else
            _halo.UserByGamertag("Nobody").Returns(new HaloApiResultContainer<GruntUser, HaloApiErrorContainer>(null!, new HaloApiErrorContainer { Code = 429 }));

        var error = await Assert.ThrowsAsync<GamertagClaimException>(() => Service().CheckAsync("Nobody"));

        Assert.That(error!.Message, Does.StartWith(throws ? "Halo couldn't be asked" : "Halo is throttling"));
    }

    [Test]
    public async Task RefreshAll_WaitsAsLongAsHaloAsks_WhenThatIsLonger()
    {
        await AddAccounts();
        Answers(First, new HaloApiResultContainer<List<GruntUser>, HaloApiErrorContainer>(null!,
            new HaloApiErrorContainer { Code = 429, RetryAfter = TimeSpan.FromMinutes(30) }), Users(First, "New Name"));
        Answers(Second, Users(Second, "Same"));

        await Service().RefreshAllAsync();

        Assert.That(_waits, Does.Contain(TimeSpan.FromMinutes(30)));
    }

    [TestCase("nothing")]
    [TestCase("unauthorized")]
    [TestCase("forbidden")]
    public async Task RefreshAll_NoUsableAnswer_IsAFailedBatch_NotSplit(string how)
    {
        await AddAccounts();
        _halo.Users(Arg.Any<IEnumerable<string>>()).Returns(_ => how switch
        {
            "unauthorized" => Error(401),
            "forbidden" => Error(403),
            _ => null!,
        });

        var error = await Assert.ThrowsAsync<GamertagRefreshException>(() => Service(batchSize: 2).RefreshAllAsync());

        Assert.That(error!.Message, Does.StartWith("1 batches"));
        await _halo.ReceivedWithAnyArgs(1).Users(default!);
    }

    [Test]
    public async Task RefreshAll_Canceled_StopsWithTheCancellation()
    {
        await AddAccounts();
        using var stop = new CancellationTokenSource();
        _halo.Users(Arg.Any<IEnumerable<string>>()).Returns<HaloApiResultContainer<List<GruntUser>, HaloApiErrorContainer>>(_ =>
        {
            stop.Cancel();
            throw new TaskCanceledException("stopping");
        });

        await Assert.ThrowsAsync<TaskCanceledException>(() => Service().RefreshAllAsync(stop.Token));
    }

    [Test]
    public async Task RefreshAll_AUserWithNoGamertagOrNoXuid_IsMissing()
    {
        await AddAccounts();
        _halo.Users(Arg.Any<IEnumerable<string>>()).Returns(new HaloApiResultContainer<List<GruntUser>, HaloApiErrorContainer>(
            [new GruntUser { xuid = First.ToString(), gamertag = " " }, new GruntUser { xuid = "none", gamertag = "Someone" }], null!));

        var report = await Service(batchSize: 2).RefreshAllAsync();

        Assert.That((report.Checked, report.Missing), Is.EqualTo((0, 2)));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task Check_AGamertagNobodyHolds_IsUnknown(bool answered)
    {
        await AddAccounts();
        _halo.UserByGamertag("Nobody").Returns(answered
            ? new HaloApiResultContainer<GruntUser, HaloApiErrorContainer>(null!, new HaloApiErrorContainer { Code = 404 })
            : null!);

        var error = await Assert.ThrowsAsync<GamertagClaimException>(() => Service().CheckAsync("Nobody"));

        Assert.That(error!.Message, Is.EqualTo(GamertagRefreshService.Unknown));
    }

    [Test]
    public async Task RefreshAll_AnAnswerWithNeitherUsersNorAnError_IsAFailedBatch_AndAnyOtherExceptionIsNotSwallowed()
    {
        await AddAccounts();
        _halo.Users(Arg.Any<IEnumerable<string>>()).Returns(new HaloApiResultContainer<List<GruntUser>, HaloApiErrorContainer>(null!, null!));
        await Assert.ThrowsAsync<GamertagRefreshException>(() => Service(batchSize: 2).RefreshAllAsync());

        _halo.Users(Arg.Any<IEnumerable<string>>()).Returns<HaloApiResultContainer<List<GruntUser>, HaloApiErrorContainer>>(_ => throw new InvalidOperationException("a bug"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(batchSize: 2).RefreshAllAsync());
    }

    [TestCase("2535499999999999")]
    [TestCase("not a number")]
    public async Task Check_AGamertagHeldByAnAccountTheAppDoesNotKnow_IsUnknown(string xuid)
    {
        await AddAccounts();
        _halo.UserByGamertag("Nobody").Returns(new HaloApiResultContainer<GruntUser, HaloApiErrorContainer>(new GruntUser { xuid = xuid, gamertag = "Nobody" }, null!));

        var error = await Assert.ThrowsAsync<GamertagClaimException>(() => Service().CheckAsync("Nobody"));

        Assert.That(error!.Message, Is.EqualTo(GamertagRefreshService.Unknown));
    }

    [TestCase(429)]
    public async Task RefreshAll_ABatchThatCantBeAsked_FailsTheRun_KeepingTheRest(int code)
    {
        await AddAccounts();
        Answers(First, Error(code));
        Answers(Second, Users(Second, "Newer"));

        await Assert.ThrowsAsync<GamertagRefreshException>(() => Service().RefreshAllAsync());

        Assert.That((await Context.XboxUsers.AsNoTracking().SingleAsync(x => x.XboxUserID == Second)).Gamertag, Is.EqualTo("Newer"));
    }

    [TestCase("2535400000000001")]
    [TestCase("Old Name")]
    public async Task Check_AnXuidOrAStoredGamertag_ChecksThatAccount(string account)
    {
        await AddAccounts();
        Answers(First, Users(First, "New Name"));

        var checks = await Service().CheckAsync(account);

        Assert.That(checks.Select(c => (c.XboxUserID, c.Was, c.Now, c.Renamed)), Is.EqualTo(new[] { (First, "Old Name", "New Name", true) }));
    }

    [Test]
    public async Task Check_ANewGamertagOfAKnownAccount_FindsItThroughHalo()
    {
        await AddAccounts();
        _halo.UserByGamertag("New Name").Returns(new HaloApiResultContainer<GruntUser, HaloApiErrorContainer>(new GruntUser { xuid = First.ToString(), gamertag = "New Name" }, null!));
        Answers(First, Users(First, "New Name"));

        var checks = await Service().CheckAsync("New Name");

        Assert.That(checks.Single().Renamed, Is.True);
    }

    [TestCase("Nobody")]
    [TestCase("not:a:gamertag")]
    public async Task Check_SomethingNoStoredAccountIs_SaysSo(string account)
    {
        await AddAccounts();

        var error = await Assert.ThrowsAsync<GamertagClaimException>(() => Service().CheckAsync(account));

        Assert.That(error!.Message, Is.EqualTo(GamertagRefreshService.Unknown));
    }

    [TestCase(429)]
    [TestCase(500)]
    public async Task Check_WhenHaloCantAnswer_SaysWhy(int code)
    {
        await AddAccounts();
        Answers(First, Error(code));

        await Assert.ThrowsAsync<GamertagClaimException>(() => Service().CheckAsync("Old Name"));
    }

    private static readonly DateTime Now = new(2026, 12, 5, 12, 0, 0, DateTimeKind.Utc);

    private async Task<Dictionary<long, DateTime>> Stamps()
        => await Context.XboxUserGamertagChecks.AsNoTracking().ToDictionaryAsync(c => c.XboxUserID, c => c.CheckedAt);

    [Test]
    public async Task RefreshAll_StampsEveryAccountHaloAnswered_ChangedOrNot_AndARenameStillRecordsItsHistory()
    {
        await AddAccounts();
        Answers(First, Users(First, "New Name"));
        Answers(Second, Users(Second, "Same"));

        await Service().RefreshAllAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Stamps(), Is.EqualTo(new Dictionary<long, DateTime> { [First] = Now, [Second] = Now }));
            Assert.That(await HistoryOf(First), Is.EqualTo(OldName));
            Assert.That(await HistoryOf(Second), Is.Empty);
        }
    }

    [Test]
    public async Task RefreshAll_ALaterCheck_UpdatesTheStamp()
    {
        await AddAccounts();
        var earlier = Now.AddDays(-7);
        Context.XboxUserGamertagChecks.Add(XboxUserGamertagCheck.First(First, earlier));
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
        Answers(First, Users(First, "Old Name"));
        Answers(Second, Users(Second, "Same"));

        await Service().RefreshAllAsync();

        Assert.That(await Stamps(), Is.EqualTo(new Dictionary<long, DateTime> { [First] = Now, [Second] = Now }));
    }

    [Test]
    public async Task RefreshAll_ABatchWhoseSaveFails_IsNotStamped_ButTheOthersAre()
    {
        await AddAccounts();
        await Context.Database.ExecuteSqlRawAsync("CREATE TRIGGER refuse_rename BEFORE UPDATE ON \"XboxUsers\" BEGIN SELECT RAISE(ABORT, 'taken'); END");
        Answers(First, Users(First, "New Name"));
        Answers(Second, Users(Second, "Same"));

        await Assert.ThrowsAsync<GamertagRefreshException>(() => Service().RefreshAllAsync());

        Assert.That(await Stamps(), Is.EqualTo(new Dictionary<long, DateTime> { [Second] = Now }));
    }

    [Test]
    public async Task Check_StampsTheAccount_AndARenameStillRecordsItsHistory()
    {
        await AddAccounts();
        Answers(First, Users(First, "New Name"));

        await Service().CheckAsync("Old Name");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Stamps(), Is.EqualTo(new Dictionary<long, DateTime> { [First] = Now }));
            Assert.That(await HistoryOf(First), Is.EqualTo(OldName));
            Assert.That((await Context.XboxUserGamertagChecks.AsNoTracking().Include(c => c.XboxUser).SingleAsync()).XboxUser.Gamertag, Is.EqualTo("New Name"));
        }
    }

    [Test]
    public async Task RefreshAll_DoesNotStampAnAccountHaloLeftOut_OrABatchThatFailed()
    {
        await AddAccounts();
        Answers(First, new HaloApiResultContainer<List<GruntUser>, HaloApiErrorContainer>([], null!));
        Answers(Second, Error(429));

        await Assert.ThrowsAsync<GamertagRefreshException>(() => Service().RefreshAllAsync());

        Assert.That(await Stamps(), Is.Empty);
    }

    [Test]
    public async Task Check_AnAccountHaloLeftOut_IsNotStamped()
    {
        await AddAccounts();
        Answers(First, new HaloApiResultContainer<List<GruntUser>, HaloApiErrorContainer>([], null!));

        await Assert.ThrowsAsync<GamertagClaimException>(() => Service().CheckAsync("Old Name"));

        Assert.That(await Stamps(), Is.Empty);
    }

    private async Task<Dictionary<long, bool>> Flags()
        => await Context.XboxUserGamertagChecks.AsNoTracking().ToDictionaryAsync(c => c.XboxUserID, c => c.NoLongerResolves);

    [TestCase("Unknown")]
    [TestCase(" unknown ")]
    [TestCase("")]
    [TestCase("   ")]
    public async Task RefreshAll_UnknownOrBlank_MarksTheAccountNoLongerResolving_KeepsItsGamertag_AndStamps(string said)
    {
        await AddAccounts();
        Answers(First, Users(First, said));
        Answers(Second, Users(Second, "Same"));

        await Service().RefreshAllAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Flags(), Is.EqualTo(new Dictionary<long, bool> { [First] = true, [Second] = false }));
            Assert.That(await Stamps(), Is.EqualTo(new Dictionary<long, DateTime> { [First] = Now, [Second] = Now }));
            Assert.That((await Context.XboxUsers.AsNoTracking().SingleAsync(x => x.XboxUserID == First)).Gamertag, Is.EqualTo("Old Name"));
            Assert.That(await HistoryOf(First), Is.Empty);
        }
    }

    [Test]
    public async Task RefreshAll_ARealAnswer_ClearsTheFlag_AndRenamesNormally()
    {
        await AddAccounts();
        Context.XboxUserGamertagChecks.Add(XboxUserGamertagCheck.First(First, Now.AddDays(-7), resolved: false));
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
        Answers(First, Users(First, "New Name"));
        Answers(Second, Users(Second, "Same"));

        await Service().RefreshAllAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Flags(), Is.EqualTo(new Dictionary<long, bool> { [First] = false, [Second] = false }));
            Assert.That((await Context.XboxUsers.AsNoTracking().SingleAsync(x => x.XboxUserID == First)).Gamertag, Is.EqualTo("New Name"));
            Assert.That(await HistoryOf(First), Is.EqualTo(OldName));
        }
    }

    [Test]
    public async Task RefreshAll_AFailedBatch_LeavesTheFlagAlone()
    {
        await AddAccounts();
        Context.XboxUserGamertagChecks.AddRange(XboxUserGamertagCheck.First(First, Now.AddDays(-7), resolved: false), XboxUserGamertagCheck.First(Second, Now.AddDays(-7)));
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
        Answers(First, Error(503));
        Answers(Second, Error(429));

        await Assert.ThrowsAsync<GamertagRefreshException>(() => Service().RefreshAllAsync());

        Assert.That(await Flags(), Is.EqualTo(new Dictionary<long, bool> { [First] = true, [Second] = false }));
    }

    [Test]
    public async Task Check_Unknown_MarksTheAccount_KeepsItsGamertag_AndSaysItNoLongerResolves()
    {
        await AddAccounts();
        Answers(First, Users(First, "Unknown"));

        var error = await Assert.ThrowsAsync<GamertagClaimException>(() => Service().CheckAsync("Old Name"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(error!.Message, Is.EqualTo(GamertagRefreshService.NoLongerResolvesOnHalo));
            Assert.That(await Flags(), Is.EqualTo(new Dictionary<long, bool> { [First] = true }));
            Assert.That(await Stamps(), Is.EqualTo(new Dictionary<long, DateTime> { [First] = Now }));
            Assert.That((await Context.XboxUsers.AsNoTracking().SingleAsync(x => x.XboxUserID == First)).Gamertag, Is.EqualTo("Old Name"));
        }
    }

    [Test]
    public async Task Check_ARealAnswer_ClearsTheFlag()
    {
        await AddAccounts();
        Context.XboxUserGamertagChecks.Add(XboxUserGamertagCheck.First(First, Now.AddDays(-7), resolved: false));
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
        Answers(First, Users(First, "Old Name"));

        await Service().CheckAsync("Old Name");

        Assert.That(await Flags(), Is.EqualTo(new Dictionary<long, bool> { [First] = false }));
    }

    private void AssertFailureSaid(GamertagRefreshException error, string reason)
    {
        var said = _log.Collector.GetSnapshot().Where(r => r.Level == LogLevel.Warning).ToList();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(error.Message, Does.Contain("First failure: ").And.Contain(reason));
            Assert.That(said, Is.Not.Empty);
            Assert.That(said[0].Message, Does.Contain(reason).And.Contain("1 accounts").And.Not.Contain(First.ToString()));
        }
    }

    [Test]
    public async Task RefreshAll_ABatchThrottledEveryTime_SaysSoAndHowManyTimes()
    {
        await AddAccounts();
        _halo.Users(Arg.Any<IEnumerable<string>>()).Returns(Error(429));

        var error = await Assert.ThrowsAsync<GamertagRefreshException>(() => Service().RefreshAllAsync());

        AssertFailureSaid(error!, "throttled the profile lookup 2 times");
    }

    [Test]
    public async Task RefreshAll_ABatchHaloAnswersWithAnError_SaysWhatHaloSaid()
    {
        Context.XboxUsers.Add(XboxUser.FromXbox(First, "Old Name"));
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
        _halo.Users(Arg.Any<IEnumerable<string>>()).Returns(new HaloApiResultContainer<List<GruntUser>, HaloApiErrorContainer>(null!, new HaloApiErrorContainer { Code = 503, Message = "gateway down" }));

        var error = await Assert.ThrowsAsync<GamertagRefreshException>(() => Service().RefreshAllAsync());

        AssertFailureSaid(error!, "gateway down");
    }

    [Test]
    public async Task RefreshAll_AnUnreachableHalo_SaysSo()
    {
        await AddAccounts();
        _halo.Users(Arg.Any<IEnumerable<string>>()).Returns<HaloApiResultContainer<List<GruntUser>, HaloApiErrorContainer>>(_ => throw new HttpRequestException("connection refused"));

        var error = await Assert.ThrowsAsync<GamertagRefreshException>(() => Service().RefreshAllAsync());

        AssertFailureSaid(error!, "could not be reached: connection refused");
    }

    [Test]
    public async Task RefreshAll_ASaveThatFails_SaysWhy()
    {
        await AddAccounts();
        await Context.Database.ExecuteSqlRawAsync("CREATE TRIGGER refuse_rename BEFORE UPDATE ON \"XboxUsers\" BEGIN SELECT RAISE(ABORT, 'duplicate key value is (2535400000000001, NEW NAME)'); END");
        Answers(First, Users(First, "New Name"));
        Answers(Second, Users(Second, "Same"));

        var error = await Assert.ThrowsAsync<GamertagRefreshException>(() => Service().RefreshAllAsync());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(error!.Message, Does.Not.Contain("NEW NAME").And.Not.Contain(First.ToString()).And.Not.Contain("duplicate key"));
            Assert.That(_log.Collector.GetSnapshot().Select(r => r.Message), Has.None.Contain("NEW NAME"));
        }
        Assert.That(_log.Collector.GetSnapshot().Select(r => r.Message), Has.None.Contain("NEW NAME"));
    }

    private async Task StampRace(Func<GamertagRefreshService, Task> run, bool failEveryTime = false)
    {
        await AddAccounts();
        Answers(First, Users(First, "New Name"));
        Answers(Second, Users(Second, "Same"));
        if (failEveryTime)
            await Context.Database.ExecuteSqlRawAsync("CREATE TRIGGER refuse_stamp BEFORE INSERT ON \"XboxUserGamertagChecks\" BEGIN SELECT RAISE(ABORT, 'duplicate'); END");
        var raced = false;
        var service = Service();
        service.BeforeSavingStamps = async ct =>
        {
            if (raced || failEveryTime)
                return;
            raced = true;
            // Another writer stamps the account first
            await using var other = CreateContext();
            other.XboxUserGamertagChecks.Add(XboxUserGamertagCheck.First(First, Now.AddDays(-1)));
            await other.SaveChangesAsync(ct);
        };

        await run(service);
    }

    [Test]
    public async Task RefreshAll_AStampThatLosesARace_IsRetried_AndNoRenameIsLost()
    {
        await StampRace(s => s.RefreshAllAsync());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Stamps(), Is.EqualTo(new Dictionary<long, DateTime> { [First] = Now, [Second] = Now }));
            Assert.That((await Context.XboxUsers.AsNoTracking().SingleAsync(x => x.XboxUserID == First)).Gamertag, Is.EqualTo("New Name"));
        }
    }

    [Test]
    public async Task Check_AStampThatLosesARace_DoesNotFailTheCheck()
    {
        await AddAccounts();
        Answers(First, Users(First, "New Name"));
        var raced = false;
        var service = Service();
        service.BeforeSavingStamps = async ct =>
        {
            if (raced)
                return;
            raced = true;
            await using var other = CreateContext();
            other.XboxUserGamertagChecks.Add(XboxUserGamertagCheck.First(First, Now.AddDays(-1)));
            await other.SaveChangesAsync(ct);
        };

        var checks = await service.CheckAsync("Old Name");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(checks.Single().Now, Is.EqualTo("New Name"));
            Assert.That(await Stamps(), Is.EqualTo(new Dictionary<long, DateTime> { [First] = Now }));
        }
    }

    [Test]
    public async Task AStampThatCannotBeSaved_IsGivenUpOn_WithoutFailingTheCheckOrLosingTheRename()
    {
        await StampRace(async s =>
        {
            var report = await s.RefreshAllAsync();
            Assert.That(report.FailedBatches, Is.Zero);
        }, failEveryTime: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Stamps(), Is.Empty);
            Assert.That((await Context.XboxUsers.AsNoTracking().SingleAsync(x => x.XboxUserID == First)).Gamertag, Is.EqualTo("New Name"));
            Assert.That(_log.Collector.GetSnapshot().Count(r => r.Level == LogLevel.Warning), Is.EqualTo(2), "One warning for each account's batch, with the count");
        }
    }

    [Test]
    public async Task Check_AGamertagAFlaggedAccountAndAnotherHave_ChecksTheOneThatHoldsIt()
    {
        const long Third = 2535400000000003;
        await AddAccounts();
        Context.XboxUsers.Add(XboxUser.FromXbox(Third, "Old Name"));
        Context.XboxUserGamertagChecks.Add(XboxUserGamertagCheck.First(First, Now.AddDays(-7), resolved: false));
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
        Answers(Third, Users(Third, "Old Name"));

        var checks = await Service().CheckAsync("Old Name");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(checks.Select(c => c.XboxUserID), Is.EqualTo(new[] { Third }));
            await _halo.DidNotReceive().Users(Arg.Is<IEnumerable<string>>(x => x.Contains(First.ToString())));
        }
    }

    [Test]
    public async Task Check_AGamertagOnlyAFlaggedAccountHas_StillChecksIt()
    {
        await AddAccounts();
        Context.XboxUserGamertagChecks.Add(XboxUserGamertagCheck.First(First, Now.AddDays(-7), resolved: false));
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
        Answers(First, Users(First, "Real Again"));

        var checks = await Service().CheckAsync("Old Name");

        Assert.That(checks.Single().Now, Is.EqualTo("Real Again"));
    }

    private async Task<Dictionary<long, (bool HaloErrors, bool NoLongerResolves, DateTime? Since, DateTime CheckedAt)>> Broken()
        => await Context.XboxUserGamertagChecks.AsNoTracking().ToDictionaryAsync(c => c.XboxUserID, c => (c.HaloErrors, c.NoLongerResolves, c.HaloErrorsSince, c.CheckedAt));

    private async Task StampBroken(long xuid, DateTime at)
    {
        Context.XboxUserGamertagChecks.Add(XboxUserGamertagCheck.FirstBroken(xuid, at));
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
    }

    /// <summary>Halo answers a server error whenever the broken account is asked about, alone or among others.</summary>
    private void FirstIsBroken(int code = 500)
        => _halo.Users(Arg.Any<IEnumerable<string>>()).Returns(call =>
            call.Arg<IEnumerable<string>>().Contains(First.ToString()) ? Error(code) : Users(Second, "Newer"));

    [TestCase(500)]
    [TestCase(503)]
    public async Task RefreshAll_ABatchWithAServerError_IsSplit_AndTheOneAccountItCantAnswerIsMarkedBroken(int code)
    {
        await AddAccounts();
        FirstIsBroken(code);

        var report = await Service(batchSize: 2).RefreshAllAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((report.Checked, report.Broken, report.FailedBatches), Is.EqualTo((1, 1, 0)));
            Assert.That((await Context.XboxUsers.AsNoTracking().SingleAsync(x => x.XboxUserID == Second)).Gamertag, Is.EqualTo("Newer"));
            Assert.That(await Broken(), Is.EqualTo(new Dictionary<long, (bool, bool, DateTime?, DateTime)> { [First] = (true, true, Now, Now), [Second] = (false, false, null, Now) }));
            Assert.That(_waits, Is.EqualTo(Enumerable.Repeat(TimeSpan.FromSeconds(12), 4)), "Every call after the first waits its turn, the proof call too");
        }
        await _halo.ReceivedWithAnyArgs(5).Users(default!);
    }

    [Test]
    public async Task RefreshAll_AFlaggedAccountsNeverDoomsAnotherBatch_OnlyItselfIsLost()
    {
        var names = new Dictionary<string, string> { [First.ToString()] = "Old Name", [Second.ToString()] = "Same", ["2535400000000004"] = "Fourth" };
        const long Third = 2535400000000003;
        const long Fourth = 2535400000000004;
        await AddAccounts();
        Context.XboxUsers.AddRange(XboxUser.FromXbox(Third, "Third"), XboxUser.FromXbox(Fourth, "Fourth"));
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
        _halo.Users(Arg.Any<IEnumerable<string>>()).Returns(call =>
            call.Arg<IEnumerable<string>>().Contains(Third.ToString()) ? Error(500) : new HaloApiResultContainer<List<GruntUser>, HaloApiErrorContainer>(call.Arg<IEnumerable<string>>().Select(x => new GruntUser { xuid = x, gamertag = names[x] }).ToList(), null!));

        var report = await Service(batchSize: 4).RefreshAllAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((report.Checked, report.Broken, report.FailedBatches), Is.EqualTo((3, 1, 0)));
            Assert.That((await Broken()).Where(b => b.Value.HaloErrors).Select(b => b.Key), Is.EqualTo(new[] { Third }));
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task RefreshAll_WhenHaloIsSimplyDown_CostsFewCalls_AndMarksNothing(bool unreachable)
    {
        await AddAccounts();
        Context.XboxUsers.AddRange(XboxUser.FromXbox(2535400000000003, "Third"), XboxUser.FromXbox(2535400000000004, "Fourth"));
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
        _halo.Users(Arg.Any<IEnumerable<string>>()).Returns<HaloApiResultContainer<List<GruntUser>, HaloApiErrorContainer>>(_ =>
            unreachable ? throw new HttpRequestException("down") : Error(503));

        var error = await Assert.ThrowsAsync<GamertagRefreshException>(() => Service(batchSize: 4).RefreshAllAsync());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(error!.Message, Does.StartWith("1 batches"));
            Assert.That(await Broken(), Is.Empty);
            Assert.That(_waits, Is.EqualTo(Enumerable.Repeat(TimeSpan.FromSeconds(12), 4)));
        }
        await _halo.ReceivedWithAnyArgs(5).Users(default!);
    }

    [Test]
    public async Task RefreshAll_AnAccountAskedAloneThatFailsOnlyOnce_IsNotBroken()
    {
        await AddAccounts();
        Answers(First, Error(500), Users(First, "New Name"));
        Answers(Second, Users(Second, "Same"));

        var report = await Service().RefreshAllAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((report.Checked, report.Broken), Is.EqualTo((2, 0)));
            Assert.That((await Broken()).Values.Select(b => b.HaloErrors), Has.All.False);
        }
    }

    [Test]
    public async Task RefreshAll_WithNoAnswerAnywhereYet_AServerErrorAloneIsNotProofOfABrokenAccount()
    {
        Context.XboxUsers.Add(XboxUser.FromXbox(First, "Old Name"));
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
        _halo.Users(Arg.Any<IEnumerable<string>>()).Returns(Error(500));

        await Assert.ThrowsAsync<GamertagRefreshException>(() => Service().RefreshAllAsync());

        Assert.That(await Broken(), Is.Empty);
    }

    [Test]
    public async Task RefreshAll_LeavesOutAccountsWithHaloErrors_UntilAMonthHasPassed()
    {
        await AddAccounts();
        await StampBroken(First, Now.AddDays(-29));
        Answers(Second, Users(Second, "Same"));

        var report = await Service().RefreshAllAsync();

        Assert.That((report.Checked, report.Broken), Is.EqualTo((1, 0)));
        await _halo.DidNotReceive().Users(Arg.Is<IEnumerable<string>>(x => x.Contains(First.ToString())));
    }

    [Test]
    public async Task RefreshAll_AsksABrokenAccountAgainAlone_AfterTheMainLoop_AndARealAnswerClearsBothFlags()
    {
        await AddAccounts();
        await StampBroken(First, Now.AddDays(-31));
        Answers(First, Users(First, "New Name"));
        Answers(Second, Users(Second, "Same"));

        var report = await Service(batchSize: 5).RefreshAllAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((report.Checked, report.Renamed.Count, report.Recovered, report.Broken), Is.EqualTo((2, 1, 1, 0)));
            Assert.That(await Broken(), Is.EqualTo(new Dictionary<long, (bool, bool, DateTime?, DateTime)> { [First] = (false, false, null, Now), [Second] = (false, false, null, Now) }));
            Assert.That((await Context.XboxUsers.AsNoTracking().SingleAsync(x => x.XboxUserID == First)).Gamertag, Is.EqualTo("New Name"));
            Assert.That(await HistoryOf(First), Is.EqualTo(OldName));
            Assert.That(_waits, Is.EqualTo(new[] { TimeSpan.FromSeconds(12) }), "The re-ask waits its turn after the main loop's call");
        }
        var order = _halo.ReceivedCalls().Select(c => ((IEnumerable<string>)c.GetArguments()[0]!).Single()).ToList();
        Assert.That(order, Is.EqualTo(new[] { Second.ToString(), First.ToString() }), "The re-ask comes after the main loop");
    }

    [Test]
    public async Task RefreshAll_ABrokenAccountThatStillErrors_KeepsItsFlags_AndOnlyItsCheckTimeMoves()
    {
        await AddAccounts();
        await StampBroken(First, Now.AddDays(-40));
        Answers(First, Error(503));
        Answers(Second, Users(Second, "Same"));

        var report = await Service(batchSize: 5).RefreshAllAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((report.Broken, report.Recovered, report.FailedBatches), Is.EqualTo((1, 0, 0)));
            Assert.That((await Broken())[First], Is.EqualTo((true, true, (DateTime?)Now.AddDays(-40), Now)));
        }
    }

    [TestCase("throttled")]
    [TestCase("unreachable")]
    public async Task RefreshAll_AThrottleOrAnOutageDuringTheReAsk_ChangesNothing(string how)
    {
        await AddAccounts();
        await StampBroken(First, Now.AddDays(-40));
        Answers(Second, Users(Second, "Same"));
        _halo.Users(Arg.Is<IEnumerable<string>>(x => x.First() == First.ToString()))
            .Returns<HaloApiResultContainer<List<GruntUser>, HaloApiErrorContainer>>(_ => how == "throttled" ? Error(429) : throw new HttpRequestException("down"));

        var report = await Service(batchSize: 5).RefreshAllAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((report.Broken, report.Recovered, report.FailedBatches), Is.EqualTo((0, 0, 0)));
            Assert.That((await Broken())[First], Is.EqualTo((true, true, (DateTime?)Now.AddDays(-40), Now.AddDays(-40))));
        }
    }

    [Test]
    public async Task RefreshAll_WhenTheRunGaveUp_DoesNotReAskBrokenAccounts()
    {
        await AddAccounts();
        Context.XboxUsers.Add(XboxUser.FromXbox(2535400000000003, "Third"));
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
        await StampBroken(First, Now.AddDays(-40));
        _halo.Users(Arg.Any<IEnumerable<string>>()).Returns(Error(429));

        await Assert.ThrowsAsync<GamertagRefreshException>(() => Service().RefreshAllAsync());

        await _halo.DidNotReceive().Users(Arg.Is<IEnumerable<string>>(x => x.Contains(First.ToString())));
    }

    [Test]
    public async Task RefreshAll_LogsCountsOnly_NeverAGamertagOrAnXuid()
    {
        await AddAccounts();
        FirstIsBroken();

        await Service(batchSize: 2).RefreshAllAsync();

        var said = _log.Collector.GetSnapshot().Select(r => r.Message ?? "").ToList();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(said.Any(m => m.Contains("1 accounts") && m.Contains("server error")), Is.True);
            Assert.That(said.Any(m => m.Contains(First.ToString()) || m.Contains(Second.ToString()) || m.Contains("Old Name")), Is.False);
        }
    }

    [Test]
    public async Task Check_AnAccountWithHaloErrors_SaysHaloReturnsAnErrorForIt_AndKeepsTheFlags()
    {
        await AddAccounts();
        await StampBroken(First, Now.AddDays(-40));
        Answers(First, Error(500));

        var error = await Assert.ThrowsAsync<GamertagClaimException>(() => Service().CheckAsync("Old Name"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(error!.Message, Is.EqualTo(GamertagRefreshService.HaloReturnsAnError));
            Assert.That((await Broken())[First], Is.EqualTo((true, true, (DateTime?)Now.AddDays(-40), Now)));
        }
    }

    [Test]
    public async Task Check_AnAccountWithHaloErrorsThatHaloNowAnswers_ClearsTheFlags()
    {
        await AddAccounts();
        await StampBroken(First, Now.AddDays(-2));
        Answers(First, Users(First, "New Name"));

        var checks = await Service().CheckAsync("Old Name");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(checks.Single().Now, Is.EqualTo("New Name"));
            Assert.That((await Broken())[First], Is.EqualTo((false, false, (DateTime?)null, Now)));
        }
    }

    [Test]
    public async Task Check_AnAccountWithHaloErrors_IsAskedAlone_NotAmongTheOthersTheNameFinds()
    {
        const long Third = 2535400000000003;
        // Neither holds the name (Halo no longer resolves either), so a check of it finds both
        Context.XboxUsers.AddRange(XboxUser.FromXbox(First, "Shared"), XboxUser.FromXbox(Third, "Shared"));
        Context.XboxUserGamertagChecks.AddRange(XboxUserGamertagCheck.FirstBroken(First, Now.AddDays(-2)), XboxUserGamertagCheck.First(Third, Now.AddDays(-2), resolved: false));
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
        _halo.Users(Arg.Any<IEnumerable<string>>()).Returns(call =>
            call.Arg<IEnumerable<string>>().Contains(First.ToString()) ? Error(500) : Users(Third, "Shared"));

        var checks = await Service(batchSize: 5).CheckAsync("Shared");

        Assert.That(checks.Select(c => c.XboxUserID), Is.EqualTo(new[] { Third }));
        await _halo.Received().Users(Arg.Is<IEnumerable<string>>(x => x.SequenceEqual(new[] { First.ToString() })));
        await _halo.DidNotReceive().Users(Arg.Is<IEnumerable<string>>(x => x.Count() > 1));
    }

    [Test]
    public async Task RefreshAll_AnAccountAlreadyStampedAsResolved_IsMarkedBroken_ItsStampKept()
    {
        await AddAccounts();
        Context.XboxUserGamertagChecks.Add(XboxUserGamertagCheck.First(First, Now.AddDays(-7)));
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
        FirstIsBroken();

        await Service(batchSize: 2).RefreshAllAsync();

        Assert.That((await Broken())[First], Is.EqualTo((true, true, (DateTime?)Now, Now)));
    }

    [Test]
    public async Task RefreshAll_AnAccountAskedAloneThatErrorsThenIsRefused_IsMissing_NotBroken()
    {
        await AddAccounts();
        Answers(First, Error(500), Error(400));
        Answers(Second, Users(Second, "Same"));

        var report = await Service().RefreshAllAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((report.Checked, report.Missing, report.Broken), Is.EqualTo((1, 1, 0)));
            Assert.That((await Broken()).Values.Select(b => b.HaloErrors), Has.All.False);
        }
    }

    [Test]
    public async Task RefreshAll_WhenOneHalfIsRefusedAndTheOtherErrors_KeepsSplitting_ButMarksNothingWithoutAnAnswer()
    {
        await AddAccounts();
        _halo.Users(Arg.Any<IEnumerable<string>>()).Returns(call =>
            call.Arg<IEnumerable<string>>().SequenceEqual([First.ToString()]) ? Error(400) : Error(503));

        var error = await Assert.ThrowsAsync<GamertagRefreshException>(() => Service(batchSize: 2).RefreshAllAsync());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(error!.Message, Does.StartWith("1 batches"));
            Assert.That((await Broken()).Where(b => b.Value.HaloErrors), Is.Empty);
        }
        await _halo.Received().Users(Arg.Is<IEnumerable<string>>(x => x.SequenceEqual(new[] { Second.ToString() })));
    }

    private async Task AddMany(int count)
    {
        for (var i = 1; i <= count; i++)
            Context.XboxUsers.Add(XboxUser.FromXbox(First + i - 1, "P" + i));
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
    }

    private static HaloApiResultContainer<List<GruntUser>, HaloApiErrorContainer> Everyone(IEnumerable<string> asked)
        => new(asked.Select(x => new GruntUser { xuid = x, gamertag = "P" + (long.Parse(x) - First + 1) }).ToList(), null!);

    [Test]
    public async Task RefreshAll_AnOutageThatStartsMidSplit_MarksNoHealthyAccount_AndTheRunFails()
    {
        await AddMany(4);
        var calls = 0;
        // The first account of the batch is the broken one; after three calls Halo is down for everyone
        _halo.Users(Arg.Any<IEnumerable<string>>()).Returns(call =>
        {
            var asked = call.Arg<IEnumerable<string>>().ToList();
            return ++calls > 3 || asked.Contains(First.ToString()) ? Error(503) : Everyone(asked);
        });

        await Assert.ThrowsAsync<GamertagRefreshException>(() => Service(batchSize: 4).RefreshAllAsync());

        Assert.That((await Broken()).Where(b => b.Value.HaloErrors), Is.Empty);
    }

    [Test]
    public async Task RefreshAll_ALoneBatchThatErrorsTwiceAfterAnEarlierAnswer_IsNotMarked_WhenNothingAnswersAfterIt()
    {
        await AddMany(2);
        var calls = 0;
        _halo.Users(Arg.Any<IEnumerable<string>>()).Returns(call => ++calls == 1 ? Everyone(call.Arg<IEnumerable<string>>()) : Error(503));

        await Assert.ThrowsAsync<GamertagRefreshException>(() => Service().RefreshAllAsync());

        Assert.That((await Broken()).Where(b => b.Value.HaloErrors), Is.Empty);
    }

    [Test]
    public async Task RefreshAll_AnOutageAfterOneHalfAnswered_CostsAFewCalls_NotOneForEveryAccount()
    {
        await AddMany(8);
        var calls = 0;
        _halo.Users(Arg.Any<IEnumerable<string>>()).Returns(call => ++calls == 2 ? Everyone(call.Arg<IEnumerable<string>>()) : Error(503));

        await Assert.ThrowsAsync<GamertagRefreshException>(() => Service(batchSize: 8).RefreshAllAsync());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(calls, Is.EqualTo(7));
            Assert.That((await Broken()).Where(b => b.Value.HaloErrors), Is.Empty);
        }
    }

    [Test]
    public async Task RefreshAll_TwoBrokenAccountsInDifferentHalves_AreBothIsolated()
    {
        await AddMany(4);
        _halo.Users(Arg.Any<IEnumerable<string>>()).Returns(call =>
        {
            var asked = call.Arg<IEnumerable<string>>().ToList();
            return asked.Contains(First.ToString()) || asked.Contains((First + 2).ToString()) ? Error(500) : Everyone(asked);
        });

        var report = await Service(batchSize: 4).RefreshAllAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((report.Checked, report.Broken, report.FailedBatches), Is.EqualTo((2, 2, 0)));
            Assert.That((await Broken()).Where(b => b.Value.HaloErrors).Select(b => b.Key).Order(), Is.EqualTo(new[] { First, First + 2 }));
        }
    }

    [Test]
    public async Task RefreshAll_AReAskAHaloRefuses_MovesTheCheckTime_AndGoesOnWithTheNext()
    {
        const long Third = 2535400000000003;
        await AddAccounts();
        Context.XboxUsers.Add(XboxUser.FromXbox(Third, "Third"));
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
        await StampBroken(First, Now.AddDays(-40));
        await StampBroken(Third, Now.AddDays(-35));
        Answers(First, Error(400));
        Answers(Second, Users(Second, "Same"));
        Answers(Third, Users(Third, "Third"));

        var report = await Service(batchSize: 5).RefreshAllAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((report.Broken, report.Recovered), Is.EqualTo((0, 1)));
            Assert.That((await Broken())[First], Is.EqualTo((true, true, (DateTime?)Now.AddDays(-40), Now)));
            Assert.That((await Broken())[Third].HaloErrors, Is.False);
        }
    }

    [TestCase(401)]
    [TestCase(403)]
    public async Task RefreshAll_AReAskThatIsAboutWhoAsks_EndsTheReAsks(int code)
    {
        const long Third = 2535400000000003;
        await AddAccounts();
        Context.XboxUsers.Add(XboxUser.FromXbox(Third, "Third"));
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
        await StampBroken(First, Now.AddDays(-40));
        await StampBroken(Third, Now.AddDays(-35));
        Answers(First, Error(code));
        Answers(Second, Users(Second, "Same"));

        await Service(batchSize: 5).RefreshAllAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((await Broken())[First].CheckedAt, Is.EqualTo(Now.AddDays(-40)));
            await _halo.DidNotReceive().Users(Arg.Is<IEnumerable<string>>(x => x.Contains(Third.ToString())));
        }
    }

    [Test]
    public async Task RefreshAll_AnAccountThatErrorsAndThenIsRefusedAccess_IsAFailedBatch_NotBroken()
    {
        await AddAccounts();
        Answers(First, Error(500), Error(401));
        Answers(Second, Users(Second, "Same"));

        var error = await Assert.ThrowsAsync<GamertagRefreshException>(() => Service().RefreshAllAsync());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(error!.Message, Does.StartWith("1 batches"));
            Assert.That((await Broken()).Where(b => b.Value.HaloErrors), Is.Empty);
        }
    }
}
