using GrifballWebApp.Domain.Halo;
using GrifballWebApp.Infrastructure.HaloInfinite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using System.Net;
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

        /// <summary>The map's light probes: none by default (its author baked none).</summary>
        public Func<byte[]?> ServeLightProbes { get; set; } = () => null;

        public Task<byte[]?> DownloadLightProbesAsync(Guid assetID, Guid versionID, int maxBytes, CancellationToken ct) => Task.FromResult(ServeLightProbes());
    }

    private sealed class Renderer : ICourtRenderer
    {
        public List<byte[]> Submitted { get; } = [];
        public List<byte[]?> LightProbes { get; } = [];
        /// <summary>The ID given to the next job; null: there is no court export to ask.</summary>
        public string? NextID { get; set; } = "render-1";
        public Func<string, CourtRenderStatus> Status { get; set; } = _ => new CourtRenderStatus(CourtRenderState.Pending);
        public Func<string, byte[]> File { get; set; } = _ => [0x67, 0x6C, 0x54, 0x46];
        /// <summary>The phone copy of a job's model: none by default (a service older than the copies).</summary>
        public Func<string, byte[]?> PhoneFile { get; set; } = _ => null;

        /// <summary>Set: the render service refuses the map file.</summary>
        public string? Refuses { get; set; }

        public Task<string?> SubmitAsync(byte[] mapFile, byte[]? lightProbes, CancellationToken ct)
        {
            if (Refuses is not null)
                throw new InvalidOperationException(Refuses);
            if (NextID is not null)
            {
                Submitted.Add(mapFile);
                LightProbes.Add(lightProbes);
            }
            return Task.FromResult(NextID);
        }

        public Task<CourtRenderStatus> GetAsync(string renderID, CancellationToken ct) => Task.FromResult(Status(renderID));

        public async Task FileAsync(string renderID, Stream into, CancellationToken ct) => await into.WriteAsync(File(renderID), ct);

        public async Task<bool> PhoneFileAsync(string renderID, Stream into, CancellationToken ct)
        {
            if (PhoneFile(renderID) is not { } copy)
                return false;
            await into.WriteAsync(copy, ct);
            return true;
        }
    }

    private readonly Maps _maps = new();
    private readonly Renderer _renderer = new();
    private readonly FakeTimeProvider _time = new(Start);
    private readonly MatchFilmsOptions _options = new();
    private readonly CourtWaits _waits = new();

    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"grif-courts-{Guid.NewGuid():N}");

    [TearDown]
    public void DeleteFolder()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    private MapCourtModelSource Source(int partBytes = 4 * 1024 * 1024, string? folder = null) =>
        new(Context, new MapFiles(Context, _maps, _time, Microsoft.Extensions.Logging.Abstractions.NullLogger<MapFiles>.Instance), _renderer, _waits, Options.Create(_options), _time, NullLogger<MapCourtModelSource>.Instance)
        {
            PartBytes = partBytes,
            TemporaryFolder = folder ?? _folder,
        };

    /// <summary>What an <see cref="ICourtRenderer"/> writes for a model.</summary>
    private static async Task<byte[]> WrittenAsync(Func<Stream, Task> write)
    {
        using var into = new MemoryStream();
        await write(into);
        return into.ToArray();
    }

    /// <summary>A file of bytes of every kind (zeros, and ones that are no text), not a whole number of parts long.</summary>
    private static byte[] Bytes(int length, int step) => [.. Enumerable.Range(0, length).Select(i => (byte)(i * step))];

    [Test]
    public async Task RunAsync_Should_KeepAWholeModelAndItsPhoneCopy_When_TheyAreSavedInParts()
    {
        await AddReplayAsync(Asset, Version);
        await Source().RunAsync();
        var (court, phone) = (Bytes(1000, 7), Bytes(333, 251));
        _renderer.Status = _ => new CourtRenderStatus(CourtRenderState.Done, 5);
        _renderer.File = _ => court;
        _renderer.PhoneFile = _ => phone;

        var report = await Source(partBytes: 64).RunAsync();

        var model = await ModelAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((report.Finished, model.State, model.Placed), Is.EqualTo((1, MapCourtModelState.Done, 5)));
            Assert.That(model.File!.Content, Is.EqualTo(court));
            Assert.That(model.File.PhoneContent, Is.EqualTo(phone));
        }
    }

    [Test]
    public async Task RunAsync_Should_KeepNoPhoneCopy_When_ItIsTheCourtItselfInParts()
    {
        await AddReplayAsync(Asset, Version);
        await Source().RunAsync();
        _renderer.Status = _ => new CourtRenderStatus(CourtRenderState.Done);
        _renderer.File = _ => Bytes(200, 3);
        _renderer.PhoneFile = _ => Bytes(200, 3);

        await Source(partBytes: 64).RunAsync();

        Assert.That((await ModelAsync()).File!.PhoneContent, Is.Null);
    }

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
            Assert.That(model.Recipe, Is.EqualTo($"v{MapCourtModelSource.ModelVersion} radius 1000"), "What it was asked with: the whole map, by this version of the app's way");
            Assert.That((again.Requested, again.Finished), Is.EqualTo((0, 0)), "Still being rendered: not asked for twice");
        }
    }

    [Test]
    public async Task RunAsync_Should_SendTheMapsLightProbesWithIt_When_ItHasThem()
    {
        await AddReplayAsync(Asset, Version);
        _maps.ServeLightProbes = () => [5, 6];

        await Source().RunAsync();

        Assert.That(_renderer.LightProbes.Single(), Is.EqualTo(new byte[] { 5, 6 }));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task RunAsync_Should_AskForTheCourtWithoutLightProbes_When_TheyCannotBeFetched(bool answered)
    {
        await AddReplayAsync(Asset, Version);
        _maps.ServeLightProbes = () => throw (answered ? new InvalidOperationException("The light probe's address answered 503") : new HttpRequestException("reset"));

        var report = await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((report.Requested, report.Failed), Is.EqualTo((1, 0)));
            Assert.That(_renderer.LightProbes.Single(), Is.Null);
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

    [Test]
    public async Task RunAsync_Should_KeepThePhoneCopy_AndAPhoneIsGivenIt_When_TheRenderServiceMadeOne()
    {
        await AddReplayAsync(Asset, Version);
        await Source().RunAsync();
        _renderer.Status = _ => new CourtRenderStatus(CourtRenderState.Done, Placed: 169, Skipped: 12);
        _renderer.PhoneFile = _ => [0x67, 0x6C, 0x54, 0x46, 0x50];

        await Source().RunAsync();

        var files = new CourtModelFiles(Context);
        using (Assert.EnterMultipleScope())
        {
            Assert.That((await ModelAsync()).File!.PhoneContent, Is.EqualTo(new byte[] { 0x67, 0x6C, 0x54, 0x46, 0x50 }));
            Assert.That(await ReadAsync(files, phone: true), Is.EqualTo(new byte[] { 0x67, 0x6C, 0x54, 0x46, 0x50 }));
            Assert.That(await ReadAsync(files, phone: false), Is.EqualTo(new byte[] { 0x67, 0x6C, 0x54, 0x46 }));
        }
    }

    [Test]
    public async Task RunAsync_Should_GiveAPhoneTheModelItself_When_ThereIsNoCopyOrTheCopyIsTheModelOrItCannotBeFetched()
    {
        foreach (var (phone, why) in new (Func<string, byte[]?>, string)[]
        {
            (_ => null, "none made"),
            // A service older than the copies gives the court itself: not kept twice
            (_ => [0x67, 0x6C, 0x54, 0x46], "the court itself"),
            (_ => throw new HttpRequestException("down"), "the copy could not be fetched: the model is still kept"),
            (_ => throw new IOException("the body was cut short"), "the copy's download broke off: the model is still kept"),
            (_ => throw new OperationCanceledException("the download's own limit"), "the copy took too long: the model is still kept"),
        })
        {
            var asset = Guid.NewGuid();
            await AddReplayAsync(asset, Version);
            _renderer.Status = _ => new CourtRenderStatus(CourtRenderState.Pending);
            await Source().RunAsync();
            _renderer.Status = _ => new CourtRenderStatus(CourtRenderState.Done);
            _renderer.PhoneFile = phone;

            await Source().RunAsync();

            var model = await Context.MapCourtModels.AsNoTracking().Include(m => m.File).SingleAsync(m => m.MapAssetID == asset);
            var served = await ReadAsync(new CourtModelFiles(Context), phone: true, asset);
            using (Assert.EnterMultipleScope())
            {
                Assert.That((model.State, model.File!.PhoneContent), Is.EqualTo((MapCourtModelState.Done, (byte[]?)null)), why);
                Assert.That(served, Is.EqualTo(new byte[] { 0x67, 0x6C, 0x54, 0x46 }), why);
            }
        }
    }

    private static async Task<byte[]?> ReadAsync(CourtModelFiles files, bool phone, Guid? asset = null)
    {
        await using var model = await files.OpenAsync(asset ?? Asset, Version, phone, CancellationToken.None);
        if (model is null)
            return null;
        using var copy = new MemoryStream();
        await model.Content.CopyToAsync(copy);
        return copy.ToArray();
    }

    [Test]
    public async Task RunAsync_Should_AskAgainForADoneModel_KeepingItsFileMeanwhile_When_ItWasAskedAnotherWay()
    {
        await AddReplayAsync(Asset, Version);
        // Made when models reached 40 units around the court
        _options.CourtModelRadius = 40;
        await Source().RunAsync();
        _renderer.Status = _ => new CourtRenderStatus(CourtRenderState.Done, Placed: 20, Skipped: 1);
        await Source().RunAsync();
        var small = await ModelAsync();

        // Now they are the whole map
        _options.CourtModelRadius = 1000;
        _renderer.NextID = "render-2";
        _renderer.Status = id => new CourtRenderStatus(id == "render-2" ? CourtRenderState.Pending : CourtRenderState.Done);
        _time.Advance(TimeSpan.FromDays(1));
        var asked = await Source().RunAsync();
        var meanwhile = await ModelAsync();
        _renderer.Status = _ => new CourtRenderStatus(CourtRenderState.Done, Placed: 169, Skipped: 12);
        _renderer.File = _ => [0x67, 0x6C, 0x54, 0x46, 2];
        _time.Advance(TimeSpan.FromMinutes(5));
        var finished = await Source().RunAsync();
        var idle = await Source().RunAsync();

        var whole = await ModelAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((small.State, small.Recipe), Is.EqualTo((MapCourtModelState.Done, $"v{MapCourtModelSource.ModelVersion} radius 40")));
            Assert.That((asked.Requested, asked.Finished), Is.EqualTo((1, 0)));
            Assert.That((meanwhile.State, meanwhile.RenderID, meanwhile.Recipe), Is.EqualTo((MapCourtModelState.Rendering, "render-2", $"v{MapCourtModelSource.ModelVersion} radius 1000")));
            Assert.That(meanwhile.File!.Content, Is.EqualTo(new byte[] { 0x67, 0x6C, 0x54, 0x46 }), "The old model is served until the new one is done");
            Assert.That((finished.Finished, whole.State, whole.Placed), Is.EqualTo((1, MapCourtModelState.Done, 169)));
            Assert.That(whole.File!.Content, Is.EqualTo(new byte[] { 0x67, 0x6C, 0x54, 0x46, 2 }));
            Assert.That(whole.RenderedAt, Is.GreaterThan(small.RenderedAt!.Value));
            Assert.That((idle.Requested, _renderer.Submitted.Count), Is.EqualTo((0, 2)), "Asked the way models now are: left alone");
        }
    }

    [Test]
    public async Task RunAsync_Should_GiveEveryModelItsNewFile_When_SeveralAreMadeAgainAtOnce()
    {
        var (otherAsset, otherVersion) = (Guid.NewGuid(), Guid.NewGuid());
        await AddReplayAsync(Asset, Version);
        await AddReplayAsync(otherAsset, otherVersion);
        await Source().RunAsync();
        _renderer.Status = _ => new CourtRenderStatus(CourtRenderState.Done);
        _renderer.File = _ => [1, 1, 1, 1];
        await Source().RunAsync();

        // Both asked another way: each is rendering again, with its old file still kept
        _options.CourtModelRadius = 40;
        _renderer.NextID = "render-2";
        _renderer.Status = id => new CourtRenderStatus(id == "render-2" ? CourtRenderState.Pending : CourtRenderState.Done);
        var asked = await Source().RunAsync();
        var meanwhile = await Context.MapCourtModels.AsNoTracking().Include(m => m.File).ToListAsync();
        _renderer.Status = _ => new CourtRenderStatus(CourtRenderState.Done, Placed: 3, Skipped: 1);
        _renderer.File = _ => [2, 2, 2, 2];
        var finished = await Source().RunAsync();

        var models = await Context.MapCourtModels.AsNoTracking().Include(m => m.File).ToListAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(asked.Requested, Is.EqualTo(2));
            Assert.That(meanwhile.Select(m => (m.State, m.File!.Content[0])), Is.All.EqualTo((MapCourtModelState.Rendering, (byte)1)), "The old files are kept meanwhile");
            Assert.That(finished.Finished, Is.EqualTo(2));
            Assert.That(models.Select(m => (m.State, m.Placed, m.File!.Content[0])), Is.All.EqualTo((MapCourtModelState.Done, 3, (byte)2)));
            Assert.That(await Context.Set<MapCourtModelFile>().CountAsync(), Is.EqualTo(2), "One file each, none left over");
        }
    }

    [Test]
    public async Task RecipeOf_Should_NameTheVersionAndTheRadius_TheSameInEveryCulture()
    {
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            Assert.That(MapCourtModelSource.RecipeOf(new MatchFilmsOptions { CourtModelRadius = 35.5 }), Is.EqualTo($"v{MapCourtModelSource.ModelVersion} radius 35.5"));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = culture;
        }
        await Task.CompletedTask;
    }

    [Test]
    public async Task CourtModelFiles_Should_OpenTheKeptFileToRead_AndGiveNoneForAMapWithout()
    {
        await AddReplayAsync(Asset, Version);
        await Source().RunAsync();
        var files = new CourtModelFiles(Context);
        var rendering = await files.OpenAsync(Asset, Version, false, CancellationToken.None);
        _renderer.Status = _ => new CourtRenderStatus(CourtRenderState.Done);
        _renderer.File = _ => [.. Enumerable.Range(0, 100_000).Select(i => (byte)i)];
        await Source().RunAsync();

        byte[] read;
        await using (var model = await files.OpenAsync(Asset, Version, false, CancellationToken.None))
        {
            using var copy = new MemoryStream();
            await model!.Content.CopyToAsync(copy);
            read = copy.ToArray();
        }
        var other = await files.OpenAsync(Guid.NewGuid(), Version, false, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(rendering, Is.Null, "Still being made");
            Assert.That(read, Has.Length.EqualTo(100_000));
            Assert.That(read[..300], Is.EqualTo(Enumerable.Range(0, 300).Select(i => (byte)i).ToArray()));
            Assert.That(other, Is.Null);
            Assert.That(await Context.MapCourtModels.CountAsync(), Is.EqualTo(1), "The database is free for the next question once the file is let go of");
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
            Assert.That(_maps.Asked, Has.Count.EqualTo(1), "The new job sends the map's kept file: Halo is not asked again");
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
        // It is not sent a map file every run to find out again
        _renderer.NextID = "render-1";
        var tooSoon = await Source().RunAsync();
        var askedTooSoon = _maps.Asked.Count;
        _time.Advance(_options.RetryFailedAfter + TimeSpan.FromMinutes(1));
        await Source().RunAsync();
        _renderer.Status = _ => throw new HttpRequestException("connection refused");
        var noAnswer = await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((none.NoRenderer, none.Requested), Is.EqualTo((true, 0)));
            Assert.That((tooSoon.NoRenderer, tooSoon.Requested, askedTooSoon), Is.EqualTo((true, 0, 1)));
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
        var tooSoon = await Source().RunAsync();
        var askedTooSoon = _maps.Asked.Count;
        _time.Advance(_options.RetryFailedAfter + TimeSpan.FromMinutes(1));
        _maps.Serve = () => throw new HttpRequestException("connection reset");
        var noAnswer = await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((notThere.Failed, noAnswer.Failed), Is.EqualTo((1, 1)));
            Assert.That((tooSoon.Failed, askedTooSoon), Is.EqualTo((0, 1)), "Not fetched again every run");
            Assert.That(_renderer.Submitted, Is.Empty);
            Assert.That(await Context.MapCourtModels.AnyAsync(), Is.False);
        }
    }

    [Test]
    public async Task RunAsync_Should_FailADoneRenderWhoseFileNeverComes_OnlyOnceItHasTakenTooLong()
    {
        await AddReplayAsync(Asset, Version);
        await Source().RunAsync();
        _renderer.Status = _ => new CourtRenderStatus(CourtRenderState.Done, 5, 0);
        _renderer.File = _ => throw new HttpRequestException("404");

        var early = await Source().RunAsync();
        var waiting = (await ModelAsync()).State;
        _time.Advance(_options.CourtModelTimeout + TimeSpan.FromMinutes(1));
        var late = await Source().RunAsync();

        var model = await ModelAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((early.NoRenderer, early.Failed, waiting), Is.EqualTo((true, 0, MapCourtModelState.Rendering)));
            Assert.That((late.NoRenderer, late.Failed), Is.EqualTo((false, 1)), "The other maps are no longer held up");
            Assert.That((model.State, model.Error), Is.EqualTo((MapCourtModelState.Failed, $"the render service gave no model in {_options.CourtModelTimeout}")));
        }
    }

    [Test]
    public async Task RunAsync_Should_GoOn_When_TheRenderServiceAnswersWhatCannotBeRead()
    {
        await AddReplayAsync(Asset, Version);
        await Source().RunAsync();
        _renderer.Status = _ => throw new System.Text.Json.JsonException("not JSON");

        var unread = await Source().RunAsync();
        _renderer.Status = _ => new CourtRenderStatus(CourtRenderState.Failed, Error: "  ");
        var blank = await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((unread.NoRenderer, unread.Failed), Is.EqualTo((true, 0)));
            Assert.That(blank.Failed, Is.EqualTo(1));
            Assert.That((await ModelAsync()).Error, Is.EqualTo("the render failed"));
        }
    }

    [Test]
    public void CourtWaits_Should_LeaveAMapAloneUntilItsTime_AndTheRendererUntilItsOwn()
    {
        var waits = new CourtWaits();
        var now = Start.UtcDateTime;

        waits.Wait(Version, now.AddHours(1));
        waits.RendererDue = now.AddHours(2);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(waits.Waiting(now), Is.EqualTo(new List<Guid> { Version }));
            Assert.That(waits.Waiting(now.AddHours(1)), Is.Empty);
            Assert.That(waits.RendererDue, Is.EqualTo(now.AddHours(2)));
            Assert.That(new CourtWaits().RendererDue, Is.LessThan(now));
        }
    }

    [Test]
    public void HttpCourtRenderer_Should_GiveUp_When_TheModelStallsAfterItsHeaders()
    {
        var renderer = new HttpCourtRenderer(
            new HttpClient(new Server(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new Never()) }))
            {
                BaseAddress = new Uri("http://render.test/"),
                Timeout = TimeSpan.FromMilliseconds(200),
            },
            Options.Create(_options), NullLogger<HttpCourtRenderer>.Instance);

        Assert.That(() => renderer.FileAsync("a", Stream.Null, CancellationToken.None), Throws.InstanceOf<OperationCanceledException>());
    }

    [Test]
    public async Task RunAsync_Should_FailAModelAtOnce_When_ItIsTooLarge()
    {
        await AddReplayAsync(Asset, Version);
        await Source().RunAsync();
        _renderer.Status = _ => new CourtRenderStatus(CourtRenderState.Done);
        _renderer.File = _ => throw new CourtModelTooLargeException("too large");

        var report = await Source().RunAsync();

        var model = await ModelAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((report.Failed, report.NoRenderer), Is.EqualTo((1, false)), "The other maps do not wait for it");
            Assert.That((model.State, model.Error), Is.EqualTo((MapCourtModelState.Failed, "too large")));
        }
    }

    [Test]
    public async Task RunAsync_Should_GoOnAndGiveUpInTheEnd_When_TheDatabaseDoesNotTakeTheFile()
    {
        await AddReplayAsync(Asset, Version);
        await Source().RunAsync();
        _renderer.Status = _ => new CourtRenderStatus(CourtRenderState.Done);
        _renderer.File = _ => Bytes(200, 3);
        // The first part is saved with the model; what writes the rest is refused
        await Context.Database.ExecuteSqlRawAsync("""CREATE TRIGGER full BEFORE UPDATE ON "MapCourtModelFiles" BEGIN SELECT RAISE(ABORT, 'full'); END""");

        var report = await Source(partBytes: 64).RunAsync();
        var waiting = await ModelAsync();
        _time.Advance(_options.CourtModelTimeout + TimeSpan.FromMinutes(1));
        var last = await Source(partBytes: 64).RunAsync();

        var model = await ModelAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((report.Finished, report.Failed, waiting.State, waiting.File), Is.EqualTo((0, 0, MapCourtModelState.Rendering, (MapCourtModelFile?)null)), "Nothing of it is kept, and it is tried again");
            Assert.That((last.Failed, model.State, model.File), Is.EqualTo((1, MapCourtModelState.Failed, (MapCourtModelFile?)null)));
        }
    }

    [Test]
    public async Task RunAsync_Should_KeepNothing_When_TheRowIsGoneBeforeTheWholeFileIsIn()
    {
        await AddReplayAsync(Asset, Version);
        await Source().RunAsync();
        _renderer.Status = _ => new CourtRenderStatus(CourtRenderState.Done);
        _renderer.File = _ => Bytes(200, 3);
        await Context.Database.ExecuteSqlRawAsync("""CREATE TRIGGER gone AFTER INSERT ON "MapCourtModelFiles" BEGIN DELETE FROM "MapCourtModelFiles"; END""");

        var report = await Source(partBytes: 64).RunAsync();

        Assert.That((report.Finished, (await ModelAsync()).State), Is.EqualTo((0, MapCourtModelState.Rendering)), "Not done with a part of its file");
    }

    [Test]
    public async Task RunAsync_Should_TryAgainLater_When_ThereIsNowhereToPutTheFile()
    {
        await AddReplayAsync(Asset, Version);
        await Source().RunAsync();
        _renderer.Status = _ => new CourtRenderStatus(CourtRenderState.Done);

        // A file stands where its folder would
        Directory.CreateDirectory(_folder);
        var file = Path.Combine(_folder, "file");
        await System.IO.File.WriteAllTextAsync(file, "");

        var report = await Source(folder: Path.Combine(file, "courts")).RunAsync();

        Assert.That((report.Finished, report.NoRenderer, (await ModelAsync()).State), Is.EqualTo((0, true, MapCourtModelState.Rendering)));
    }

    [Test]
    public async Task RunAsync_Should_DeleteWhatAKilledRunLeftBehind_When_AModelIsOnItsWay()
    {
        Directory.CreateDirectory(_folder);
        var left = Path.Combine(_folder, $"grif-court-{Guid.NewGuid():N}");
        await System.IO.File.WriteAllTextAsync(left, "half a court");
        System.IO.File.SetLastWriteTimeUtc(left, Start.UtcDateTime.AddHours(-2));
        await AddReplayAsync(Asset, Version);
        await Source().RunAsync();

        await Source().RunAsync();

        Assert.That(System.IO.File.Exists(left), Is.False);
    }

    [Test]
    public async Task RunAsync_Should_KeepAPhoneCopyAsLongAsTheCourt_When_ItsBytesAreOthers()
    {
        await AddReplayAsync(Asset, Version);
        await Source().RunAsync();
        _renderer.Status = _ => new CourtRenderStatus(CourtRenderState.Done);
        _renderer.File = _ => Bytes(200, 3);
        _renderer.PhoneFile = _ => Bytes(200, 5);

        await Source(partBytes: 64).RunAsync();

        Assert.That((await ModelAsync()).File!.PhoneContent, Is.EqualTo(Bytes(200, 5)));
    }

    [Test]
    public void HttpCourtRenderer_Should_StopReading_When_AModelThatSaysNoLengthPassesTheLimit()
    {
        var body = new Endless();
        var renderer = Http(new Server(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(body) }));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => renderer.FileAsync("a", Stream.Null, CancellationToken.None), Throws.TypeOf<CourtModelTooLargeException>());
            Assert.That(body.Given, Is.InRange(HttpCourtRenderer.MaxModelBytes + 1L, HttpCourtRenderer.MaxModelBytes + 1_000_000L), "No more is read than the limit and a piece");
        }
    }

    /// <summary>A body that goes on and on, and can't say how long it is.</summary>
    private sealed class Endless : Stream
    {
        public long Given { get; private set; }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => Given; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            Given += count;
            return count;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Given += buffer.Length;
            return ValueTask.FromResult(buffer.Length);
        }

        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>A body that never comes.</summary>
    private sealed class Never : MemoryStream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }

        public override async Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken)
            => await Task.Delay(Timeout.Infinite, cancellationToken);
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
    public async Task RunAsync_Should_FailOnlyThatMap_When_TheRenderServiceRefusesItsFile()
    {
        await AddReplayAsync(Asset, Version);
        _renderer.Refuses = "the render service refused the map file (400)";

        var refused = await Source().RunAsync();
        // Not asked again until the retry is due, and then it is a job like any other
        _renderer.Refuses = null;
        var early = await Source().RunAsync();
        _time.Advance(_options.CourtModelRetryAfter + TimeSpan.FromMinutes(1));
        var later = await Source().RunAsync();

        var model = await Context.MapCourtModels.AsNoTracking().SingleAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((refused.Failed, refused.Requested, refused.NoRenderer), Is.EqualTo((1, 0, false)));
            // The refused file may be a bad download: it is not kept, and the retry fetches it again
            Assert.That(_maps.Asked, Has.Count.EqualTo(2));
            Assert.That(early.Requested, Is.Zero);
            Assert.That(later.Requested, Is.EqualTo(1));
            Assert.That((model.State, model.RenderID), Is.EqualTo((MapCourtModelState.Rendering, "render-1")));
        }
    }

    private sealed class Server(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Path, string? Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request.Method, request.RequestUri!.PathAndQuery, request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken)));
            return answer(request);
        }
    }

    private HttpCourtRenderer Http(Server server) =>
        new(new HttpClient(server) { BaseAddress = new Uri("http://render.test/") }, Options.Create(_options), NullLogger<HttpCourtRenderer>.Instance);

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };

    [Test]
    public async Task HttpCourtRenderer_Should_PostTheMapAndGiveTheJobsID_When_TheRenderServiceTakesIt()
    {
        var server = new Server(_ => Json("""{"id":"abc123","state":"queued"}""", HttpStatusCode.Accepted));
        _options.CourtModelRadius = 35;

        var id = await Http(server).SubmitAsync([1, 2, 3], null, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(id, Is.EqualTo("abc123"));
            Assert.That(server.Requests.Single().Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(server.Requests.Single().Path, Is.EqualTo("/courts"));
            Assert.That(server.Requests.Single().Body, Is.EqualTo("""{"map":"AQID","radius":35}"""));
        }
    }

    [TestCase(HttpStatusCode.NotFound, TestName = "HttpCourtRenderer_Should_HaveNothingToAsk_When_TheRenderServiceHasNoCourtRoutes")]
    [TestCase(HttpStatusCode.ServiceUnavailable, TestName = "HttpCourtRenderer_Should_HaveNothingToAsk_When_TheRenderServiceIsBusyOrHasNoForgeData")]
    [TestCase(HttpStatusCode.Unauthorized, TestName = "HttpCourtRenderer_Should_HaveNothingToAsk_When_TheRenderServiceTurnsTheKeyAway")]
    public async Task HttpCourtRenderer_Should_HaveNothingToAsk(HttpStatusCode status)
    {
        var id = await Http(new Server(_ => new HttpResponseMessage(status))).SubmitAsync([1], null, CancellationToken.None);

        Assert.That(id, Is.Null);
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(49_152)]
    [TestCase(49_153)]
    [TestCase(200_000)]
    public async Task CourtJobContent_Should_BeTheJsonWithTheWholeMapInBase64_AtItsOwnLength_ForAnySizeOfMap(int size)
    {
        var map = new byte[size];
        new Random(size).NextBytes(map);
        using var content = new CourtJobContent(map, null, 35.5);
        using var lit = new CourtJobContent([1, 2, 3], map, 35.5);

        var body = await content.ReadAsStringAsync();
        var litBody = await lit.ReadAsStringAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(body, Is.EqualTo($$"""{"map":"{{Convert.ToBase64String(map)}}","radius":35.5}"""));
            Assert.That(content.Headers.ContentLength, Is.EqualTo(System.Text.Encoding.UTF8.GetByteCount(body)));
            Assert.That(litBody, Is.EqualTo($$"""{"map":"AQID","lightProbes":"{{Convert.ToBase64String(map)}}","radius":35.5}"""), "the light probes beside the map");
            Assert.That(lit.Headers.ContentLength, Is.EqualTo(System.Text.Encoding.UTF8.GetByteCount(litBody)));
            Assert.That(content.Headers.ContentType!.ToString(), Is.EqualTo("application/json; charset=utf-8"));
        }
    }

    [Test]
    public async Task HttpCourtRenderer_Should_HaveNothingToAsk_When_TheRenderServiceDoesNotAnswerOrAnswersNoID()
    {
        var down = await Http(new Server(_ => throw new HttpRequestException("refused"))).SubmitAsync([1], null, CancellationToken.None);
        var slow = await Http(new Server(_ => throw new TaskCanceledException("timed out"))).SubmitAsync([1], null, CancellationToken.None);
        var nothing = await Http(new Server(_ => Json("{}"))).SubmitAsync([1], null, CancellationToken.None);
        var notJson = await Http(new Server(_ => Json("<html>"))).SubmitAsync([1], null, CancellationToken.None);

        Assert.That(new[] { down, slow, nothing, notJson }, Is.All.Null);
    }

    [TestCase(HttpStatusCode.BadRequest)]
    [TestCase(HttpStatusCode.RequestEntityTooLarge)]
    public void HttpCourtRenderer_Should_SayTheMapWasRefused_When_TheRenderServiceWillNotTakeTheFile(HttpStatusCode status)
    {
        var renderer = Http(new Server(_ => new HttpResponseMessage(status)));

        Assert.That(() => renderer.SubmitAsync([1], null, CancellationToken.None),
            Throws.InvalidOperationException.With.Message.EqualTo($"the render service refused the map file ({(int)status})"));
    }

    [Test]
    public void HttpCourtRenderer_Should_StopWithTheCaller_When_TheCallerCancels()
    {
        using var stopped = new CancellationTokenSource();
        stopped.Cancel();
        var renderer = Http(new Server(_ => throw new OperationCanceledException(stopped.Token)));

        Assert.That(() => renderer.SubmitAsync([1], null, stopped.Token), Throws.InstanceOf<OperationCanceledException>());
    }

    [TestCase("""{"id":"a","state":"queued"}""", CourtRenderState.Pending)]
    [TestCase("""{"id":"a","state":"running"}""", CourtRenderState.Pending)]
    [TestCase("""{"id":"a","state":"done","placed":169,"skipped":4}""", CourtRenderState.Done)]
    [TestCase("""{"id":"a","state":"failed","error":"no objects"}""", CourtRenderState.Failed)]
    [TestCase("""{"id":"a","state":"something new"}""", CourtRenderState.Unknown)]
    public async Task HttpCourtRenderer_Should_SayWhereTheJobStands(string answer, CourtRenderState expected)
    {
        var server = new Server(_ => Json(answer));

        var status = await Http(server).GetAsync("a b", CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(status.State, Is.EqualTo(expected));
            Assert.That(server.Requests.Single().Path, Is.EqualTo("/courts/a%20b"));
            if (expected == CourtRenderState.Done)
                Assert.That((status.Placed, status.Skipped), Is.EqualTo((169, 4)));
            if (expected == CourtRenderState.Failed)
                Assert.That(status.Error, Is.EqualTo("no objects"));
        }
    }

    [Test]
    public async Task HttpCourtRenderer_Should_NotKnowTheJob_When_TheRenderServiceForgotIt()
    {
        var status = await Http(new Server(_ => new HttpResponseMessage(HttpStatusCode.NotFound))).GetAsync("gone", CancellationToken.None);

        Assert.That(status.State, Is.EqualTo(CourtRenderState.Unknown));
    }

    [Test]
    public void HttpCourtRenderer_Should_Throw_When_TheRenderServiceFailsToSayWhereAJobStands()
    {
        var renderer = Http(new Server(_ => new HttpResponseMessage(HttpStatusCode.BadGateway)));

        Assert.That(() => renderer.GetAsync("a", CancellationToken.None), Throws.InstanceOf<HttpRequestException>());
    }

    [Test]
    public async Task HttpCourtRenderer_Should_GiveTheModel_When_TheJobIsDone()
    {
        var server = new Server(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([0x67, 0x6C, 0x54, 0x46]) });

        var bytes = await WrittenAsync(into => Http(server).FileAsync("abc", into, CancellationToken.None));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Convert.ToHexString(bytes), Is.EqualTo("676C5446"));
            Assert.That(server.Requests.Single().Path, Is.EqualTo("/courts/abc/file"));
        }
    }

    [Test]
    public async Task HttpCourtRenderer_Should_AskForThePhoneCopy_ByTheFilesPhoneQuery()
    {
        var server = new Server(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([0x67, 0x6C, 0x54, 0x46, 0x50]) });

        var there = false;
        var bytes = await WrittenAsync(async into => there = await Http(server).PhoneFileAsync("abc", into, CancellationToken.None));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(there, Is.True);
            Assert.That(Convert.ToHexString(bytes), Is.EqualTo("676C544650"));
            Assert.That(server.Requests.Single().Path, Is.EqualTo("/courts/abc/file?phone=true"));
        }
    }

    [Test]
    public async Task HttpCourtRenderer_Should_GiveNoPhoneCopy_When_TheRenderServiceHasNone()
    {
        var server = new Server(_ => new HttpResponseMessage(HttpStatusCode.NotFound));

        Assert.That(await Http(server).PhoneFileAsync("abc", Stream.Null, CancellationToken.None), Is.False);
    }

    [Test]
    public void HttpCourtRenderer_Should_RefuseTheModel_When_ItIsEmptyTooLargeOrMissing()
    {
        var empty = Http(new Server(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([]) }));
        var huge = new ByteArrayContent([1]);
        huge.Headers.ContentLength = HttpCourtRenderer.MaxModelBytes + 1L;
        var tooLarge = Http(new Server(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = huge }));
        var missing = Http(new Server(_ => new HttpResponseMessage(HttpStatusCode.NotFound)));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => empty.FileAsync("a", Stream.Null, CancellationToken.None), Throws.InvalidOperationException);
            Assert.That(() => tooLarge.FileAsync("a", Stream.Null, CancellationToken.None), Throws.TypeOf<CourtModelTooLargeException>());
            Assert.That(() => missing.FileAsync("a", Stream.Null, CancellationToken.None), Throws.InstanceOf<HttpRequestException>());
        }
    }

    [Test]
    public void Configure_Should_PointAtTheRenderServiceWithThisAppsKey()
    {
        using var set = new HttpClient();
        using var unset = new HttpClient();
        var settings = new Dictionary<string, string?> { ["SpartanRender:BaseAddress"] = " http://render.test:8080/ ", ["SpartanRender:ApiKey"] = " grif-key " };

        HttpCourtRenderer.Configure(set, new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        HttpCourtRenderer.Configure(unset, new ConfigurationBuilder().Build());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(set.BaseAddress, Is.EqualTo(new Uri("http://render.test:8080/")));
            Assert.That(set.DefaultRequestHeaders.GetValues("X-Api-Key").Single(), Is.EqualTo("grif-key"));
            Assert.That(unset.BaseAddress, Is.EqualTo(new Uri(GrifballWebApp.Infrastructure.Spartan.SpartanRenderServiceExtensions.DefaultBaseAddress)));
            Assert.That(unset.DefaultRequestHeaders.Contains("X-Api-Key"), Is.False);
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
    private static Guid Map(char digit) => Guid.Parse(new string(digit, 8) + "-0000-0000-0000-000000000000");

    private async Task AskNextAsync(Guid asset, Guid version)
    {
        Context.MapCourtModelPriorities.Add(MapCourtModelPriority.Ask(asset, version, _time.GetUtcNow().UtcDateTime));
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
    }

    [Test]
    public async Task RunAsync_Should_AskForTheMostPlayedMapFirst_TiesByTheMapsIDs()
    {
        // By their IDs alone the least played map would come first, and the most played last
        var (least, tieA, tieB, most) = (Map('1'), Map('2'), Map('3'), Map('f'));
        await AddReplayAsync(least, Version);
        foreach (var tie in new[] { tieB, tieA, tieB, tieA })
            await AddReplayAsync(tie, Version);
        for (var game = 0; game < 3; game++)
            await AddReplayAsync(most, Version);
        _options.CourtModelsPerRun = 3;

        var first = await Source().RunAsync();
        var asked = _maps.Asked.Select(m => m.AssetID).ToList();
        var second = await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(asked, Is.EqualTo(new[] { most, tieA, tieB }), "The map with the most replays first; the same count by the map's ID");
            Assert.That((first.Requested, second.Requested), Is.EqualTo((3, 1)));
            Assert.That(_maps.Asked[^1].AssetID, Is.EqualTo(least), "The least played waits for the next run");
        }
    }

    [Test]
    public async Task RunAsync_Should_AskFirstForTheMapsTheStaffAskedFor_TheNewestAskFirst_AndForgetTheAsks()
    {
        var (most, early, late) = (Map('1'), Map('2'), Map('3'));
        for (var game = 0; game < 3; game++)
            await AddReplayAsync(most, Version);
        await AddReplayAsync(early, Version);
        await AddReplayAsync(late, Version);
        await AskNextAsync(early, Version);
        _time.Advance(TimeSpan.FromMinutes(1));
        await AskNextAsync(late, Version);
        _options.CourtModelsPerRun = 5;

        var report = await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_maps.Asked.Select(m => m.AssetID), Is.EqualTo(new[] { late, early, most }), "The staff's asks ahead of the most played map, the newest first");
            Assert.That(report.Requested, Is.EqualTo(3));
            Assert.That(await Context.MapCourtModelPriorities.CountAsync(), Is.Zero, "An ask is gone once its model is asked for");
        }
    }

    [Test]
    public async Task RunAsync_Should_MakeADoneModelOnceMore_KeepingItsFileMeanwhile_When_TheStaffAskedForItAgain()
    {
        await AddReplayAsync(Asset, Version);
        await Source().RunAsync();
        _renderer.Status = _ => new CourtRenderStatus(CourtRenderState.Done, Placed: 169, Skipped: 12);
        await Source().RunAsync();
        var idle = await Source().RunAsync();

        await AskNextAsync(Asset, Version);
        _renderer.NextID = "render-2";
        _renderer.Status = id => new CourtRenderStatus(id == "render-2" ? CourtRenderState.Pending : CourtRenderState.Done);
        var asked = await Source().RunAsync();
        var meanwhile = await ModelAsync();
        var twice = await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(idle.Requested, Is.Zero, "Done the way models now are: left alone until the staff ask");
            Assert.That((asked.Requested, meanwhile.State, meanwhile.RenderID), Is.EqualTo((1, MapCourtModelState.Rendering, "render-2")));
            Assert.That(meanwhile.File!.Content, Is.EqualTo(new byte[] { 0x67, 0x6C, 0x54, 0x46 }), "The model it has is served until the new one is done");
            Assert.That(await Context.MapCourtModelPriorities.CountAsync(), Is.Zero);
            Assert.That((twice.Requested, _renderer.Submitted.Count), Is.EqualTo((0, 2)), "Asked for once: the ask does not outlive it");
        }
    }

    [Test]
    public async Task RunAsync_Should_AskNowForAFailedModelNotDueYet_When_TheStaffAskedForIt()
    {
        await AddReplayAsync(Asset, Version);
        await Source().RunAsync();
        _renderer.Status = _ => new CourtRenderStatus(CourtRenderState.Failed, Error: "out of memory");
        await Source().RunAsync();
        var waiting = await Source().RunAsync();

        await AskNextAsync(Asset, Version);
        _renderer.NextID = "render-2";
        _renderer.Status = _ => new CourtRenderStatus(CourtRenderState.Pending);
        var asked = await Source().RunAsync();

        var model = await ModelAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(waiting.Requested, Is.Zero, "Failed, and its retry is hours away");
            Assert.That((asked.Requested, model.State, model.RenderID, model.Error), Is.EqualTo((1, MapCourtModelState.Rendering, "render-2", (string?)null)));
            Assert.That(await Context.MapCourtModelPriorities.CountAsync(), Is.Zero);
        }
    }

    [Test]
    public async Task RunAsync_Should_ForgetTheStaffsAsk_When_TheRenderServiceRefusesTheMap()
    {
        await AddReplayAsync(Asset, Version);
        await AskNextAsync(Asset, Version);
        _renderer.Refuses = "the render service refused the map file (400)";

        var refused = await Source().RunAsync();
        _renderer.Refuses = null;
        var early = await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((refused.Failed, early.Requested), Is.EqualTo((1, 0)), "Refused: tried again when its retry is due, not at once for the ask");
            Assert.That(await Context.MapCourtModelPriorities.CountAsync(), Is.Zero);
        }
    }

    [Test]
    public void CourtModelRecipe_Should_BeWhatTheJobAsksWith()
    {
        _options.CourtModelRadius = 40;

        Assert.That(new CourtModelRecipe(Options.Create(_options)).Current, Is.EqualTo(MapCourtModelSource.RecipeOf(_options)));
    }
}
