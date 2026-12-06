using GrifballWebApp.Domain.Players;
using GrifballWebApp.Infrastructure.HaloInfinite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Quartz;
using Surprenant.Grunt.Core;
using Surprenant.Grunt.Models;
using XboxUser = GrifballWebApp.Domain.Players.XboxUser;

namespace GrifballWebApp.Infrastructure.Test;

[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class GamertagRefreshJobTests : SqliteContextFixture
{
    [Test]
    public async Task Execute_ARename_IsCounted()
    {
        Context.XboxUsers.Add(XboxUser.FromXbox(2535400000000001, "Old Name"));
        await Context.SaveChangesAsync();
        var halo = Substitute.For<IHaloInfiniteClient>();
        halo.Users(Arg.Any<IEnumerable<string>>()).Returns(new HaloApiResultContainer<List<Surprenant.Grunt.Models.User>, HaloApiErrorContainer>(
            [new Surprenant.Grunt.Models.User { xuid = "2535400000000001", gamertag = "New Name" }], null!));
        var options = Options.Create(new GamertagRefreshOptions());
        var run = Substitute.For<IJobExecutionContext>();

        await new GamertagRefreshJob(new GamertagRefreshService(Context, halo, options, TimeProvider.System), options, NullLogger<GamertagRefreshJob>.Instance)
            .Execute(run, CancellationToken.None);

        Assert.That(run.Result, Is.EqualTo("1 accounts checked, 1 renamed, 0 with no gamertag given"));
    }

    [TestCase(true, "0 accounts checked, 0 renamed, 0 with no gamertag given")]
    [TestCase(false, "Off (GamertagRefresh:Enabled)")]
    public async Task Execute_SaysWhatItDid(bool enabled, string result)
    {
        var options = Options.Create(new GamertagRefreshOptions { Enabled = enabled });
        var service = new GamertagRefreshService(Context, Substitute.For<IHaloInfiniteClient>(), options, TimeProvider.System);
        var run = Substitute.For<IJobExecutionContext>();

        await new GamertagRefreshJob(service, options, NullLogger<GamertagRefreshJob>.Instance).Execute(run, CancellationToken.None);

        Assert.That(run.Result, Is.EqualTo(result));
    }

    [Test]
    public async Task Execute_AccountsHaloErrorsFor_AreCountedAsBroken_AndTheJobSucceeds()
    {
        Context.XboxUsers.AddRange(XboxUser.FromXbox(2535400000000001, "Broken"), XboxUser.FromXbox(2535400000000002, "Fine"));
        await Context.SaveChangesAsync();
        var halo = Substitute.For<IHaloInfiniteClient>();
        halo.Users(Arg.Any<IEnumerable<string>>()).Returns(call => call.Arg<IEnumerable<string>>().Contains("2535400000000001")
            ? new HaloApiResultContainer<List<Surprenant.Grunt.Models.User>, HaloApiErrorContainer>(null!, new HaloApiErrorContainer { Code = 500 })
            : new HaloApiResultContainer<List<Surprenant.Grunt.Models.User>, HaloApiErrorContainer>([new Surprenant.Grunt.Models.User { xuid = "2535400000000002", gamertag = "Fine" }], null!));
        var options = Options.Create(new GamertagRefreshOptions { CallsPerMinute = 60000 });
        var run = Substitute.For<IJobExecutionContext>();

        await new GamertagRefreshJob(new GamertagRefreshService(Context, halo, options, TimeProvider.System), options, NullLogger<GamertagRefreshJob>.Instance)
            .Execute(run, CancellationToken.None);

        Assert.That(run.Result, Is.EqualTo("1 accounts checked, 0 renamed, 0 with no gamertag given, 1 broken (Halo returns an error for them alone), 0 no longer broken"));
    }

    [Test]
    public async Task Execute_AnAccountHaloAnswersForAgain_IsCountedAsNoLongerBroken()
    {
        Context.XboxUsers.Add(XboxUser.FromXbox(2535400000000001, "Back"));
        Context.XboxUserGamertagChecks.Add(XboxUserGamertagCheck.FirstBroken(2535400000000001, DateTime.UtcNow.AddDays(-40)));
        await Context.SaveChangesAsync();
        var halo = Substitute.For<IHaloInfiniteClient>();
        halo.Users(Arg.Any<IEnumerable<string>>()).Returns(new HaloApiResultContainer<List<Surprenant.Grunt.Models.User>, HaloApiErrorContainer>(
            [new Surprenant.Grunt.Models.User { xuid = "2535400000000001", gamertag = "Back" }], null!));
        var options = Options.Create(new GamertagRefreshOptions());
        var run = Substitute.For<IJobExecutionContext>();

        await new GamertagRefreshJob(new GamertagRefreshService(Context, halo, options, TimeProvider.System), options, NullLogger<GamertagRefreshJob>.Instance)
            .Execute(run, CancellationToken.None);

        Assert.That(run.Result, Is.EqualTo("1 accounts checked, 0 renamed, 0 with no gamertag given, 0 broken (Halo returns an error for them alone), 1 no longer broken"));
    }
}
