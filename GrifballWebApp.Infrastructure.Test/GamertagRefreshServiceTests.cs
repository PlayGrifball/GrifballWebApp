using GrifballWebApp.Application.Historical;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Infrastructure.HaloInfinite;
using Microsoft.EntityFrameworkCore;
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
    private static readonly string[] OldName = ["Old Name"];

    private GamertagRefreshService Service(int batchSize = 1) => new(Context, _halo,
        Options.Create(new GamertagRefreshOptions { BatchSize = batchSize, ThrottledAttempts = 2, FailedBatchesInARow = 2 }),
        new FakeTimeProvider(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero)))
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

    [TestCase(429)]
    [TestCase(500)]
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
}
