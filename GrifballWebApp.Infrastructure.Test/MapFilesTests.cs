using GrifballWebApp.Domain.Halo;
using GrifballWebApp.Infrastructure.HaloInfinite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace GrifballWebApp.Infrastructure.Test;

/// <summary>
/// The map files Halo's map storage gives (map.mvar), kept the first time one is fetched: a court is read and its model
/// made from it again, and Halo may stop serving it. Over a temp-file SQLite database.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class MapFilesTests : SqliteContextFixture
{
    private static readonly DateTimeOffset Start = new(2026, 12, 21, 8, 0, 0, TimeSpan.Zero);
    private static readonly Guid Asset = Guid.Parse("b529f70d-0989-4d74-b688-baf51ca20f60");
    private static readonly Guid Version = Guid.Parse("f991948d-cf1e-4288-8ae7-7f3e64c88b74");

    private sealed class Storage : IFilmChunkDownloader
    {
        public List<(Guid AssetID, Guid VersionID, int MaxBytes)> Asked { get; } = [];
        /// <summary>What Halo serves; null: it no longer has the map (the download throws, as the real one does).</summary>
        public byte[]? Serves { get; set; } = [1, 2, 3];

        public Task<byte[]> DownloadAsync(Uri url, int size, CancellationToken ct) => throw new NotSupportedException();

        public Task<byte[]> DownloadMapAsync(Guid assetID, Guid versionID, int maxBytes, CancellationToken ct)
        {
            Asked.Add((assetID, versionID, maxBytes));
            return Serves is { } bytes ? Task.FromResult(bytes) : throw new InvalidOperationException("Halo answered 404");
        }

        public Task<byte[]?> DownloadLightProbesAsync(Guid assetID, Guid versionID, int maxBytes, CancellationToken ct) => throw new NotSupportedException();
    }

    private readonly Storage _storage = new();
    private readonly FakeTimeProvider _time = new(Start);

    private MapFiles Maps() => new(Context, _storage, _time, Microsoft.Extensions.Logging.Abstractions.NullLogger<MapFiles>.Instance);

    [Test]
    public async Task GetAsync_Should_KeepTheMap_When_ItIsFetchedTheFirstTime()
    {
        var bytes = await Maps().GetAsync(Asset, Version, 100, CancellationToken.None);

        var kept = await Context.MapFiles.AsNoTracking().SingleAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(bytes, Is.EqualTo(new byte[] { 1, 2, 3 }));
            Assert.That(_storage.Asked, Is.EqualTo(new[] { (Asset, Version, 100) }));
            Assert.That((kept.MapAssetID, kept.MapVersionID, kept.Content, kept.KeptAt), Is.EqualTo((Asset, Version, new byte[] { 1, 2, 3 }, Start.UtcDateTime)));
        }
    }

    [Test]
    public async Task GetAsync_Should_GiveTheKeptMap_When_HaloNoLongerServesIt()
    {
        await Maps().GetAsync(Asset, Version, 100, CancellationToken.None);
        _storage.Serves = null;
        _storage.Asked.Clear();

        var bytes = await Maps().GetAsync(Asset, Version, 100, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(bytes, Is.EqualTo(new byte[] { 1, 2, 3 }));
            Assert.That(_storage.Asked, Is.Empty, "a kept map is not fetched again");
        }
    }

    [Test]
    public async Task GetAsync_Should_KeepEachVersionApart()
    {
        var other = Guid.Parse("5b0cda1a-79a0-4021-908a-0dd75d85392a");
        await Maps().GetAsync(Asset, Version, 100, CancellationToken.None);
        _storage.Serves = [9];

        var bytes = await Maps().GetAsync(Asset, other, 100, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(bytes, Is.EqualTo(new byte[] { 9 }));
            Assert.That(await Context.MapFiles.CountAsync(), Is.EqualTo(2));
        }
    }

    [Test]
    public void GetAsync_Should_FailAsTheDownloadDoes_When_TheMapWasNeverKeptAndHaloHasItNot()
    {
        _storage.Serves = null;

        Assert.That(() => Maps().GetAsync(Asset, Version, 100, CancellationToken.None), Throws.InvalidOperationException);
        Assert.That(Context.MapFiles.Count(), Is.Zero);
    }

    [Test]
    public async Task GetAsync_Should_LeaveTheContextFree_When_ItKeptAMap()
    {
        // A map is megabytes: once kept, the job's context does not hold it for the rest of the run
        await Maps().GetAsync(Asset, Version, 100, CancellationToken.None);

        Assert.That(Context.ChangeTracker.Entries<MapFile>(), Is.Empty);
    }

    [Test]
    public async Task GetAsync_Should_GiveTheMap_When_AnotherRunKeptItMeanwhile()
    {
        // Two jobs fetch the same new map at once: the second to save finds it kept, and still gives the map
        var racing = new MapFiles(Context, new RacingStorage(this), _time, Microsoft.Extensions.Logging.Abstractions.NullLogger<MapFiles>.Instance);

        var bytes = await racing.GetAsync(Asset, Version, 100, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(bytes, Is.EqualTo(new byte[] { 4, 5 }));
            Assert.That(await Context.MapFiles.AsNoTracking().Select(f => f.Content).SingleAsync(), Is.EqualTo(new byte[] { 4, 5 }));
        }
    }

    [Test]
    public async Task GetAsync_Should_GiveTheDownloadedMap_When_KeepingItFails()
    {
        // Keeping is a cache: a database that will not take the file does not stop the court being read or made
        using var failing = new GrifballContext(new DbContextOptionsBuilder<GrifballContext>()
            .UseGrifballDatabase(DatabaseProvider.Sqlite, ConnectionString).AddInterceptors(new FailingSave()).Options);
        var maps = new MapFiles(failing, _storage, _time, Microsoft.Extensions.Logging.Abstractions.NullLogger<MapFiles>.Instance);

        var bytes = await maps.GetAsync(Asset, Version, 100, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(bytes, Is.EqualTo(new byte[] { 1, 2, 3 }));
            Assert.That(await Context.MapFiles.CountAsync(), Is.Zero);
            Assert.That(failing.ChangeTracker.Entries<MapFile>(), Is.Empty);
        }
    }

    [Test]
    public async Task ForgetAsync_Should_HaveTheMapFetchedAgain()
    {
        // A file the decoder reads no court from, or the render service refuses, may be a bad download: it is not kept
        await Maps().GetAsync(Asset, Version, 100, CancellationToken.None);
        _storage.Serves = [8, 8];

        await Maps().ForgetAsync(Asset, Version, CancellationToken.None);
        var bytes = await Maps().GetAsync(Asset, Version, 100, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(bytes, Is.EqualTo(new byte[] { 8, 8 }));
            Assert.That(_storage.Asked, Has.Count.EqualTo(2));
            Assert.That(await Context.MapFiles.AsNoTracking().Select(f => f.Content).SingleAsync(), Is.EqualTo(new byte[] { 8, 8 }));
        }
    }

    [Test]
    public async Task GetAsync_Should_RefuseAKeptMap_When_ItIsLargerThanTheLimitNow()
    {
        // The limit is lowered after a file was kept: the kept one is held to it as a download is
        await Maps().GetAsync(Asset, Version, 100, CancellationToken.None);

        Assert.That(() => Maps().GetAsync(Asset, Version, 2, CancellationToken.None), Throws.InvalidOperationException.With.Message.Contains("larger than"));
    }

    /// <summary>A database that refuses every save.</summary>
    private sealed class FailingSave : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
    {
        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> SavingChangesAsync(
            Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData, Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            throw new DbUpdateException("the database is down");
    }

    /// <summary>Halo's storage, slow: while it answers, another run keeps the same map.</summary>
    private sealed class RacingStorage(MapFilesTests test) : IFilmChunkDownloader
    {
        public Task<byte[]> DownloadAsync(Uri url, int size, CancellationToken ct) => throw new NotSupportedException();

        public async Task<byte[]> DownloadMapAsync(Guid assetID, Guid versionID, int maxBytes, CancellationToken ct)
        {
            using var other = test.CreateContext();
            other.MapFiles.Add(MapFile.Keep(assetID, versionID, [4, 5], Start.UtcDateTime));
            await other.SaveChangesAsync(ct);
            return [4, 5];
        }

        public Task<byte[]?> DownloadLightProbesAsync(Guid assetID, Guid versionID, int maxBytes, CancellationToken ct) => throw new NotSupportedException();
    }
}
