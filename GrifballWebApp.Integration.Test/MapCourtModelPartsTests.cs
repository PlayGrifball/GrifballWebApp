using GrifballWebApp.Domain.Halo;
using GrifballWebApp.Infrastructure;
using GrifballWebApp.Infrastructure.HaloInfinite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace GrifballWebApp.Integration.Test;

/// <summary>A court model's file is added to its row in parts, in each database's own words: the whole file must come back.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class MapCourtModelPartsTests
{
    private GrifballContext _context;

    [SetUp]
    public async Task Setup() => _context = await TestDatabase.NewGrifballContext();

    [TearDown]
    public async Task TearDown() => await _context.DropDatabaseAndDispose();

    /// <summary>Bytes of every kind, zeros and ones that are no text among them.</summary>
    private static byte[] Bytes(int length, int step) => [.. Enumerable.Range(0, length).Select(i => (byte)(i * step))];

    // Parts below and above 8000 bytes, the most SQL Server takes as a plain varbinary
    [TestCase(1000)]
    [TestCase(20_000)]
    public async Task RunAsync_Should_KeepTheWholeModelAndItsPhoneCopy_When_TheyComeInParts(int partBytes)
    {
        var (court, phone) = (Bytes(50_123, 7), Bytes(30_321, 251));
        var model = MapCourtModel.Request(Guid.NewGuid(), Guid.NewGuid(), DateTime.UtcNow, "render-1", MapCourtModelSource.RecipeOf(new MatchFilmsOptions()));
        _context.MapCourtModels.Add(model);
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
        var renderer = Substitute.For<ICourtRenderer>();
        renderer.GetAsync("render-1", Arg.Any<CancellationToken>()).Returns(new CourtRenderStatus(CourtRenderState.Done, 5, 1));
        renderer.FileAsync("render-1", Arg.Any<Stream>(), Arg.Any<CancellationToken>()).Returns(call => call.Arg<Stream>().WriteAsync(court).AsTask());
        renderer.PhoneFileAsync("render-1", Arg.Any<Stream>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            await call.Arg<Stream>().WriteAsync(phone);
            return true;
        });
        var source = new MapCourtModelSource(_context, new MapFiles(_context, Substitute.For<IFilmChunkDownloader>(), TimeProvider.System, NullLogger<MapFiles>.Instance),
            renderer, new CourtWaits(), Options.Create(new MatchFilmsOptions()), TimeProvider.System, NullLogger<MapCourtModelSource>.Instance)
        {
            PartBytes = partBytes,
        };

        var report = await source.RunAsync();

        var kept = await _context.MapCourtModels.AsNoTracking().Include(m => m.File).SingleAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((report.Finished, kept.State, kept.Placed, kept.Skipped), Is.EqualTo((1, MapCourtModelState.Done, 5, 1)));
            Assert.That(kept.File!.Content, Is.EqualTo(court));
            Assert.That(kept.File.PhoneContent, Is.EqualTo(phone));
        }
    }
}
