using GrifballWebApp.Infrastructure.HaloInfinite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Quartz;
using Surprenant.Grunt.Core;

namespace GrifballWebApp.Infrastructure.Test;

[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class GamertagRefreshJobTests : SqliteContextFixture
{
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
}
