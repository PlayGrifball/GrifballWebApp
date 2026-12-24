using SpartanCatalog = GrifballWebApp.Application.Spartan.SpartanCatalog;
using GrifballWebApp.Application.Spartan;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Infrastructure;
using GrifballWebApp.Infrastructure.HaloInfinite;
using GrifballWebApp.Infrastructure.Spartan;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using PlayGrifball.InfiniteSpartanRender.Client;

namespace GrifballWebApp.Integration.Test;

/// <summary>What the render job finds waiting on each database after a restart cut an earlier run off.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class SpartanRenderCutOffTests
{
    private GrifballContext _context = null!;

    [SetUp]
    public async Task SetUp() => _context = await TestDatabase.NewGrifballContext();

    [TearDown]
    public async Task TearDown() => await _context.DropDatabaseAndDispose();

    [Test]
    public async Task RunAsync_Should_TakeUpTheRenderAnEarlierRunWasCutOffFrom_AndLeaveTheFinishedOnes()
    {
        var now = DateTime.UtcNow;
        var states = new[] { UserSpartanRenderState.Rendering, UserSpartanRenderState.Done, UserSpartanRenderState.Failed };
        foreach (var (state, n) in states.Select((state, n) => (state, n)))
        {
            var user = User.Seed(userName: $"cut{n}", displayName: $"Player {n}", xboxUser: XboxUser.FromXbox(9100 + n, $"gt{n}"));
            _context.Users.Add(user);
            await _context.SaveChangesAsync();
            _context.UserSpartanRenders.Add(new UserSpartanRender { UserId = user.Id, State = state, RequestedAt = now.AddMinutes(-5) });
        }
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        // The render service is away: what waits is counted, and waits on
        var catalogs = Substitute.For<ISpartanCatalogSource>();
        catalogs.Get(Arg.Any<CancellationToken>()).Returns((SpartanCatalog?)null);
        using var http = new HttpClient();
        var source = new SpartanRenderSource(_context, null!, catalogs, new InfiniteSpartanRenderClient(http), Options.Create(new SpartanRenderOptions()),
            TimeProvider.System, new XboxArmorThrottle(), NullLogger<SpartanRenderSource>.Instance, new SpartanRenderProgress(), new SpartanPictureStore(_context, TimeProvider.System));

        var report = await source.RunAsync();

        Assert.That((report.CatalogUnavailable, report.Waiting), Is.EqualTo((true, 1)));
    }
}
