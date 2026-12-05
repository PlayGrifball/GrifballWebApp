using GrifballWebApp.Application.Historical;
using GrifballWebApp.Infrastructure.HaloInfinite;
using GrifballWebApp.Server.Historical;
using Microsoft.Extensions.Options;
using NSubstitute;
using Surprenant.Grunt.Core;

namespace GrifballWebApp.Server.Test;

[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class GamertagCheckControllerTests : SqliteGrifballContextFixture
{
    [Test]
    public async Task CheckGamertag_AsksTheRefreshService()
    {
        var refresh = new GamertagRefreshService(Db, Substitute.For<IHaloInfiniteClient>(), Options.Create(new GamertagRefreshOptions()), TimeProvider.System);
        var controller = new GamertagClaimsController(null!, null!, null!, refresh: refresh);

        var error = await Assert.ThrowsAsync<GamertagClaimException>(() => controller.CheckGamertag(new CheckGamertagRequest { Account = "not:a:gamertag" }, CancellationToken.None));

        Assert.That(error!.Message, Is.EqualTo(GamertagRefreshService.Unknown));
    }
}
