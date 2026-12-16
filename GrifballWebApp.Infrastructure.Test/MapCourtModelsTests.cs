using GrifballWebApp.Domain.Halo;
using GrifballWebApp.Infrastructure.HaloInfinite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Match = GrifballWebApp.Domain.Halo.Match;

namespace GrifballWebApp.Infrastructure.Test;

/// <summary>
/// The courts' 3D models: asked of the render service (a fake here) once for each map a replay with a court names,
/// looked in on until done or failed; over a temp-file SQLite database.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class MapCourtModelsTests : SqliteContextFixture
{
    private static readonly DateTimeOffset Start = new(2026, 12, 16, 2, 0, 0, TimeSpan.Zero);
    private static readonly Guid Asset = Guid.Parse("b529f70d-0989-4d74-b688-baf51ca20f60");
    private static readonly Guid Version = Guid.Parse("f991948d-cf1e-4288-8ae7-7f3e64c88b74");

    private sealed class Maps : IFilmChunkDownloader
    {
        public List<(Guid AssetID, Guid VersionID)> Asked { get; } = [];
        public Func<byte[]> Serve { get; set; } = () => [7, 7, 7];

        public Task<byte[]> DownloadAsync(Uri url, int size, CancellationToken ct) => throw new NotSupportedException();

        public Task<byte[]> DownloadMapAsync(Guid assetID, Guid versionID, int maxBytes, CancellationToken ct)
        {
            Asked.Add((assetID, versionID));
            return Task.FromResult(Serve());
        }
    }

    private sealed class Renderer : ICourtRenderer
    {
        public List<byte[]> Submitted { get; } = [];
        /// <summary>The ID given to the next job; null: there is no court export to ask.</summary>
        public string? NextID { get; set; } = "render-1";
        public Func<string, CourtRenderStatus> Status { get; set; } = _ => new CourtRenderStatus(CourtRenderState.Pending);
        public Func<string, byte[]> File { get; set; } = _ => [0x67, 0x6C, 0x54, 0x46];

        public Task<string?> SubmitAsync(byte[] mapFile, CancellationToken ct)
        {
            if (NextID is not null)
                Submitted.Add(mapFile);
            return Task.FromResult(NextID);
        }

        public Task<CourtRenderStatus> GetAsync(string renderID, CancellationToken ct) => Task.FromResult(Status(renderID));

        public Task<byte[]> FileAsync(string renderID, CancellationToken ct) => Task.FromResult(File(renderID));
    }

    private readonly Maps _maps = new();
    private readonly Renderer _renderer = new();
    private readonly FakeTimeProvider _time = new(Start);
    private readonly MatchFilmsOptions _options = new();

    private MapCourtModelSource Source() =>
        new(Context, _maps, _renderer, Options.Create(_options), _time, NullLogger<MapCourtModelSource>.Instance);

    /// <summary>A match with a decoded replay on the map, with its court when <paramref name="court"/>.</summary>
    private async Task AddReplayAsync(Guid? asset, Guid? version, bool court = true)
    {
        var match = Match.Seed(Guid.NewGuid(), startTime: Start.UtcDateTime.AddDays(-1), duration: TimeSpan.FromMinutes(10));
        match.AddTeam(0, 5, Outcomes.Won);
        Context.Matches.Add(match);
        var film = MatchFilm.Save(match.MatchID, Start.UtcDateTime, new FilmFacts(41, 0, 600_000), [new FilmChunk(0, 1, [1])]);
        film.Decode(Start.UtcDateTime, "film-replay 0.2.0", 1, [9], 10, asset, version);
        if (court)
            film.GiveCourt("""{"format":1,"goals":[]}""");
        Context.MatchFilms.Add(film);
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
    }

    private Task<MapCourtModel> ModelAsync() => Context.MapCourtModels.AsNoTracking().Include(m => m.File).SingleAsync();

    [Test]
    public async Task RunAsync_Should_AskTheRenderServiceOnceForAMap_When_ItsReplaysHaveACourt()
    {
        await AddReplayAsync(Asset, Version);
        await AddReplayAsync(Asset, Version);
        await AddReplayAsync(Guid.NewGuid(), Guid.NewGuid(), court: false);
        await AddReplayAsync(null, null, court: false);

        var report = await Source().RunAsync();
        var again = await Source().RunAsync();

        var model = await ModelAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((report.Requested, report.Finished, report.Failed, report.NoRenderer), Is.EqualTo((1, 0, 0, false)));
            Assert.That(_maps.Asked, Is.EqualTo(new[] { (Asset, Version) }), "One map with a court, fetched once");
            Assert.That(_renderer.Submitted.Single(), Is.EqualTo(new byte[] { 7, 7, 7 }));
            Assert.That((model.MapAssetID, model.MapVersionID, model.State, model.RenderID, model.RequestedAt),
                Is.EqualTo((Asset, Version, MapCourtModelState.Rendering, "render-1", Start.UtcDateTime)));
            Assert.That((again.Requested, again.Finished), Is.EqualTo((0, 0)), "Still being rendered: not asked for twice");
        }
    }

    [Test]
    public async Task RunAsync_Should_KeepTheModel_When_TheRenderIsDone()
    {
        await AddReplayAsync(Asset, Version);
        await Source().RunAsync();
        _renderer.Status = _ => new CourtRenderStatus(CourtRenderState.Done, Placed: 169, Skipped: 12);
        _time.Advance(TimeSpan.FromMinutes(5));

        var report = await Source().RunAsync();
        var idle = await Source().RunAsync();

        var model = await ModelAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((report.Finished, report.Requested), Is.EqualTo((1, 0)));
            Assert.That((model.State, model.Placed, model.Skipped, model.RenderedAt),
                Is.EqualTo((MapCourtModelState.Done, 169, 12, (DateTime?)Start.UtcDateTime.AddMinutes(5))));
            Assert.That(model.File!.Content, Is.EqualTo(new byte[] { 0x67, 0x6C, 0x54, 0x46 }));
            Assert.That((idle.Requested, idle.Finished, idle.Failed), Is.EqualTo((0, 0, 0)), "Nothing left to do");
            Assert.That(_renderer.Submitted, Has.Count.EqualTo(1));
        }
    }

    [TestCase(CourtRenderState.Failed, "no models of this map", "no models of this map")]
    [TestCase(CourtRenderState.Failed, null, "the render failed")]
    [TestCase(CourtRenderState.Unknown, null, "the render service no longer knows the job")]
    public async Task RunAsync_Should_FailTheModelAndAskAgainLater_When_TheRenderDidNotFinish(CourtRenderState state, string? error, string expected)
    {
        await AddReplayAsync(Asset, Version);
        await Source().RunAsync();
        _renderer.Status = _ => new CourtRenderStatus(state, Error: error);

        var failed = await Source().RunAsync();
        var why = (await ModelAsync()).Error;
        var tooSoon = await Source().RunAsync();
        _time.Advance(_options.CourtModelRetryAfter + TimeSpan.FromMinutes(1));
        _renderer.NextID = "render-2";
        _renderer.Status = _ => new CourtRenderStatus(CourtRenderState.Pending);
        var retried = await Source().RunAsync();

        var model = await ModelAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((failed.Failed, failed.Requested), Is.EqualTo((1, 0)));
            Assert.That(why, Is.EqualTo(expected));
            Assert.That(tooSoon.Requested, Is.Zero, "Waits for its retry time");
            Assert.That(retried.Requested, Is.EqualTo(1));
            Assert.That((model.State, model.RenderID, model.Error), Is.EqualTo((MapCourtModelState.Rendering, "render-2", (string?)null)));
            Assert.That(_maps.Asked, Has.Count.EqualTo(2), "The map's file is fetched again for the new job");
        }
    }

    [Test]
    public async Task RunAsync_Should_FailAModelThatTakesTooLong_When_TheRenderServiceNeverFinishes()
    {
        await AddReplayAsync(Asset, Version);
        await Source().RunAsync();
        _time.Advance(_options.CourtModelTimeout + TimeSpan.FromMinutes(1));

        var report = await Source().RunAsync();

        var model = await ModelAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Failed, Is.EqualTo(1));
            Assert.That((model.State, model.Error), Is.EqualTo((MapCourtModelState.Failed, $"the render took longer than {_options.CourtModelTimeout}")));
            Assert.That(model.RetryAfter, Is.EqualTo(_time.GetUtcNow().UtcDateTime + _options.CourtModelRetryAfter));
        }
    }

    [Test]
    public async Task RunAsync_Should_RecordNothing_When_TheRenderServiceHasNoCourtExportOrDoesNotAnswer()
    {
        await AddReplayAsync(Asset, Version);
        _renderer.NextID = null;

        var none = await Source().RunAsync();
        _renderer.NextID = "render-1";
        await Source().RunAsync();
        _renderer.Status = _ => throw new HttpRequestException("connection refused");
        var noAnswer = await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((none.NoRenderer, none.Requested), Is.EqualTo((true, 0)));
            Assert.That((noAnswer.NoRenderer, noAnswer.Failed, noAnswer.Requested), Is.EqualTo((true, 0, 0)), "Looked in on again next run");
            Assert.That((await ModelAsync()).State, Is.EqualTo(MapCourtModelState.Rendering));
        }
    }

    [Test]
    public async Task RunAsync_Should_LeaveAMapForLater_When_ItsFileCannotBeFetched()
    {
        await AddReplayAsync(Asset, Version);
        _maps.Serve = () => throw new InvalidOperationException("The map's address answered 404");

        var notThere = await Source().RunAsync();
        _maps.Serve = () => throw new HttpRequestException("connection reset");
        var noAnswer = await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((notThere.Failed, noAnswer.Failed), Is.EqualTo((1, 1)));
            Assert.That(_renderer.Submitted, Is.Empty);
            Assert.That(await Context.MapCourtModels.AnyAsync(), Is.False);
        }
    }

    [Test]
    public async Task RunAsync_Should_DoNothing_When_TheModelsOrTheJobAreTurnedOff()
    {
        await AddReplayAsync(Asset, Version);
        _options.CourtModels = false;
        var modelsOff = await Source().RunAsync();
        _options.CourtModels = true;
        _options.Enabled = false;
        var jobOff = await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((modelsOff.Requested, jobOff.Requested), Is.EqualTo((0, 0)));
            Assert.That(_maps.Asked, Is.Empty);
        }
    }

    [Test]
    public async Task NoCourtRenderer_Should_HaveNothingToAsk()
    {
        var none = new NoCourtRenderer();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await none.SubmitAsync([1], CancellationToken.None), Is.Null);
            Assert.That((await none.GetAsync("x", CancellationToken.None)).State, Is.EqualTo(CourtRenderState.Unknown));
            Assert.That(() => none.FileAsync("x", CancellationToken.None), Throws.InvalidOperationException);
        }
    }

    [Test]
    public void Report_Should_SayWhatBecameOfTheCourtModels_When_ARunTouchedThem()
    {
        var both = MatchFilmJob.Report(new MatchFilmsReport { Fetched = 1, Saved = 1 }, new MapCourtModelsReport { Requested = 1, Finished = 2, Failed = 0 });
        var only = MatchFilmJob.Report(new MatchFilmsReport(), new MapCourtModelsReport { Failed = 1 });
        var none = MatchFilmJob.Report(new MatchFilmsReport(), new MapCourtModelsReport());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(both.Summary, Is.EqualTo("1 films saved, 0 not at Halo, 0 to try again; court models: 1 asked for, 2 kept, 0 failed"));
            Assert.That(only.Summary, Does.EndWith("court models: 0 asked for, 0 kept, 1 failed"));
            Assert.That(none.Summary, Is.EqualTo("Every league match has its film and replay"));
        }
    }
}
