using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using GrifballWebApp.Application.MatchDetails;
using GrifballWebApp.Application.Spartan;
using GrifballWebApp.Domain.Halo;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Infrastructure.HaloInfinite;
using GrifballWebApp.Infrastructure.Jobs;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using PlayGrifball.InfiniteSpartanRender.Client;
using Quartz;
// The render client has a MatchBlendJob of its own
using MatchBlendJob = GrifballWebApp.Infrastructure.HaloInfinite.MatchBlendJob;

namespace GrifballWebApp.Infrastructure.Test;

/// <summary>What a match is made into a Blender file from (<see cref="MatchBlendTar"/>): every file by the render service's names, over a temp-file SQLite database.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class MatchBlendTarTests : SqliteContextFixture
{
    private static readonly DateTime Now = new(2026, 12, 28, 8, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Asset = Guid.Parse("b529f70d-0989-4d74-b688-baf51ca20f60");
    private static readonly Guid Version = Guid.Parse("f991948d-cf1e-4288-8ae7-7f3e64c88b74");
    private const string Replay = """{"players":[{"id":0,"xuid":"2535400000000001"},{"id":3,"xuid":"2535400000000002"},{"id":5}]}""";

    private readonly IFilmChunkDownloader _halo = Substitute.For<IFilmChunkDownloader>();
    private readonly ICourtModelFiles _courts = Substitute.For<ICourtModelFiles>();
    private readonly ISpartanClipFiles _clips = Substitute.For<ISpartanClipFiles>();
    private readonly RenderService _service = new();

    /// <summary>The render service's plain Spartan: each of its models a render of its own, done at once.</summary>
    private sealed class RenderService : HttpMessageHandler
    {
        /// <summary>The loadouts asked for, as they were sent.</summary>
        public List<JsonElement> Asked { get; } = [];
        public bool Fails { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/catalog")
                return Json("""{"cores":[],"coatings":[],"visors":[],"poses":[{"name":"Hammer","stance":7,"weapon":"Gravity Hammer"},{"name":"Sword","stance":8,"weapon":"Energy Sword"},{"name":"Rifle","stance":9,"weapon":"MA40"}]}""");
            if (request.Method != HttpMethod.Post)
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("plain " + path.Split('/')[2]) };
            var loadout = await request.Content!.ReadFromJsonAsync<JsonElement>(cancellationToken);
            Asked.Add(loadout);
            return Json($$"""{"id":"{{loadout.GetProperty("size").GetString()}}","state":"{{(Fails ? "failed" : "done")}}","output":"glb"}""");
        }

        private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }

    [TearDown]
    public void TearDown() => _service.Dispose();

    private static CourtModelContent File(string content) => new(new MemoryStream(Encoding.UTF8.GetBytes(content)), () => ValueTask.CompletedTask);

    private async Task<Guid> Seed(string replay = Replay, bool withMap = true, string? court = null)
    {
        var match = Match.Seed(Guid.NewGuid(), startTime: Now, endTime: Now.AddMinutes(10), duration: TimeSpan.FromMinutes(10));
        Context.Matches.Add(match);
        var film = MatchFilm.Save(match.MatchID, Now, new FilmFacts(41, 0, 600_000), [new FilmChunk(0, 1, [1])]);
        using var packed = new MemoryStream();
        await using (var brotli = new BrotliStream(packed, CompressionLevel.Fastest, leaveOpen: true))
            await brotli.WriteAsync(Encoding.UTF8.GetBytes(replay));
        film.Decode(Now, "film-replay", 1, packed.ToArray(), replay.Length, withMap ? Asset : null, withMap ? Version : null);
        if (court is not null)
            film.GiveCourt(court);
        Context.MatchFilms.Add(film);
        // The first player has every file; the second's render was made before there were arms; the third's without a stance, so without a light model
        await AddSpartan(2535400000000001, "glb", "glb-lite", "fp-arms");
        await AddSpartan(2535400000000002, "glb", "glb-lite");
        await AddSpartan(2535400000000003, "glb", "fp-arms");
        await Context.SaveChangesAsync();
        _halo.DownloadMapAsync(Asset, Version, Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns("the map"u8.ToArray());
        _halo.DownloadLightProbesAsync(Asset, Version, Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns("the probes"u8.ToArray());
        _courts.OpenAsync(Asset, Version, false, Arg.Any<CancellationToken>()).Returns(_ => File("the court"));
        foreach (var key in SpartanClips.Keys)
            _clips.OpenAsync(key, Arg.Any<CancellationToken>()).Returns(_ => File(key));
        return match.MatchID;
    }

    private async Task AddSpartan(long xuid, params string[] files)
    {
        var user = User.Seed($"player{xuid}", xboxUser: XboxUser.FromXbox(xuid, $"Player {xuid}"));
        Context.Users.Add(user);
        await Context.SaveChangesAsync();
        Context.UserSpartanRenders.Add(new UserSpartanRender { UserId = user.Id, State = UserSpartanRenderState.Done, RequestedAt = Now });
        Context.UserSpartanFiles.AddRange(files.Select(f => new UserSpartanFile { UserId = user.Id, Name = f, ContentType = "model/gltf-binary", Content = Encoding.UTF8.GetBytes($"{xuid} {f}") }));
    }

    private MatchBlendTar NewTar() => new(Context, _courts, new SpartanFiles(Context), _clips, new MapFiles(Context, _halo, new FakeTimeProvider(Now), NullLogger<MapFiles>.Instance),
        new InfiniteSpartanRenderClient(new HttpClient(_service, disposeHandler: false) { BaseAddress = new Uri("http://render.test/") }), Options.Create(new MatchFilmsOptions()));

    private async Task<Dictionary<string, string>> Written(Guid matchID)
    {
        using var tar = new MemoryStream();
        await NewTar().WriteAsync(matchID, tar, CancellationToken.None);
        tar.Position = 0;
        var files = new Dictionary<string, string>();
        await using var reader = new TarReader(tar);
        while (await reader.GetNextEntryAsync() is { } entry)
        {
            using var text = new StreamReader(entry.DataStream!);
            files.Add(entry.Name, await text.ReadToEndAsync());
        }
        return files;
    }

    [Test]
    public async Task WriteAsync_Should_HaveEverythingTheRenderServiceNeeds_When_TheSiteHasIt()
    {
        var files = await Written(await Seed());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(files["replay.json"], Is.EqualTo(Replay));
            Assert.That((files["map.mvar"], files["lightprobes.blob"], files["court.glb"]), Is.EqualTo(("the map", "the probes", "the court")));
            Assert.That((files["clips-hammer.glb"], files["fpclips-sword.glb"], files["clips-shared.glb"]), Is.EqualTo(("hammer", "fp-sword", "shared")));
            Assert.That((files["ball.glb"], files["thruster.glb"], files["sounds.glb"], files["medals.glb"]), Is.EqualTo(("ball-model", "thruster-model", "sounds", "medals")));
            Assert.That((files["full-0.glb"], files["lite-0.glb"], files["fp-0.glb"]), Is.EqualTo(("2535400000000001 glb", "2535400000000001 glb-lite", "2535400000000001 fp-arms")));
            Assert.That(files, Has.Count.EqualTo(24));
        }
    }

    [Test]
    public async Task WriteAsync_Should_TellWhereTheGoalPlatesAre_When_TheMapHasBeenRead()
    {
        var files = await Written(await Seed(court: """{"goals":[{"team":0,"at":[-140,0,500],"radius":5},{"team":1,"at":[140,0.5,500],"radius":5}]}"""));

        Assert.That(files["goals.json"], Is.EqualTo("""[{"team":0,"x":-140,"y":0,"z":500},{"team":1,"x":140,"y":0.5,"z":500}]"""));
    }

    [Test]
    public async Task WriteAsync_Should_StandInForAPlayer_When_TheyHaveNoWholeSpartan()
    {
        var files = await Written(await Seed());

        using (Assert.EnterMultipleScope())
        {
            foreach (var id in new[] { 3, 5 })
                Assert.That((files[$"full-{id}.glb"], files[$"lite-{id}.glb"], files[$"fp-{id}.glb"]), Is.EqualTo(("plain small", "plain lite", "plain fp")));
            Assert.That(string.Join(' ', _service.Asked.Select(a => a.GetProperty("size").GetString())), Is.EqualTo("small lite fp"), "one plain Spartan for them all");
            Assert.That(_service.Asked[0].GetProperty("extraPoses").GetRawText(), Is.EqualTo("[7,8]"), "with the hammer and the sword");
        }
    }

    [Test]
    public async Task WriteAsync_Should_TakeAPlainLightModel_When_TheSpartanWasRenderedWithoutAStance()
    {
        var files = await Written(await Seed("""{"players":[{"id":1,"xuid":"2535400000000003"}]}"""));

        using (Assert.EnterMultipleScope())
        {
            Assert.That((files["full-1.glb"], files["lite-1.glb"], files["fp-1.glb"]), Is.EqualTo(("2535400000000003 glb", "plain lite", "2535400000000003 fp-arms")));
            Assert.That(_service.Asked, Has.Count.EqualTo(1), "only the light model: the player is seen as their own Spartan");
        }
    }

    [Test]
    public async Task WriteAsync_Should_GoWithoutThem_When_AnOptionalFileIsMissing()
    {
        var match = await Seed();
        _clips.OpenAsync(SpartanClips.Sounds, Arg.Any<CancellationToken>()).Returns((CourtModelContent?)null);

        var files = await Written(match);

        Assert.That(files.Keys, Has.No.Member("sounds.glb").And.Member("ball.glb"));
    }

    [Test]
    public async Task WriteAsync_Should_SayWhatIsMissing_When_TheFileCannotBeMadeWithoutIt()
    {
        var match = await Seed();
        _clips.OpenAsync(SpartanClips.BallModel, Arg.Any<CancellationToken>()).Returns((CourtModelContent?)null);
        Assert.That(() => Written(match), Throws.InvalidOperationException.With.Message.EqualTo("The site has no ball.glb from the render service yet"));

        _courts.OpenAsync(Asset, Version, false, Arg.Any<CancellationToken>()).Returns((CourtModelContent?)null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => Written(match), Throws.InvalidOperationException.With.Message.EqualTo("The match's map has no 3D court yet"));
            Assert.That(() => Written(Guid.NewGuid()), Throws.InvalidOperationException.With.Message.EqualTo("The match has no replay"));
        }

        _halo.DownloadLightProbesAsync(Asset, Version, Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns((byte[]?)null);
        Assert.That(() => Written(match), Throws.InvalidOperationException.With.Message.StartsWith("Halo has no baked light"));
    }

    [Test]
    public async Task WriteAsync_Should_SaySo_When_TheReplayNamesNoMap()
    {
        var match = await Seed(withMap: false);

        Assert.That(() => Written(match), Throws.InvalidOperationException.With.Message.EqualTo("The match's replay names no map"));
    }

    [Test]
    public async Task WriteAsync_Should_SaySo_When_NoPlainSpartanCanBeMade()
    {
        var match = await Seed();
        _service.Fails = true;

        Assert.That(() => Written(match), Throws.TypeOf<SpartanRenderException>());
    }
}

/// <summary>The render service's match endpoints, as Grif reads them.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class HttpMatchBlendRendererUnitTests
{
    private sealed class Service(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public string? Sent { get; private set; }
        public string? SentType { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Sent = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            SentType = request.Content?.Headers.ContentType?.MediaType;
            return answer(request);
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string json) => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static HttpMatchBlendRenderer Renderer(Service service) => new(new HttpClient(service) { BaseAddress = new Uri("http://render.test/") });

    private static MemoryStream Tar() => new("a tar"u8.ToArray());

    [Test]
    public async Task SubmitAsync_Should_SendTheTar_AndGiveTheID()
    {
        var service = new Service(_ => Json(HttpStatusCode.Accepted, """{"id":"abc","state":"queued"}"""));

        var id = await Renderer(service).SubmitAsync(Tar(), CancellationToken.None);

        Assert.That((id, service.Sent, service.SentType), Is.EqualTo(("abc", "a tar", "application/x-tar")));
    }

    [TestCase(HttpStatusCode.ServiceUnavailable)]
    [TestCase(HttpStatusCode.TooManyRequests)]
    public async Task SubmitAsync_Should_GiveNothing_When_NoneIsTakenNow(HttpStatusCode status)
        => Assert.That(await Renderer(new Service(_ => Json(status, "{}"))).SubmitAsync(Tar(), CancellationToken.None), Is.Null);

    [Test]
    public void SubmitAsync_Should_SayWhy_When_TheMatchIsRefused_OrNoMatchesAreMade()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => Renderer(new Service(_ => Json(HttpStatusCode.BadRequest, """{"error":"the match lacks ball.glb"}"""))).SubmitAsync(Tar(), CancellationToken.None),
                Throws.InvalidOperationException.With.Message.EqualTo("The render service refused the match: the match lacks ball.glb"));
            Assert.That(() => Renderer(new Service(_ => new HttpResponseMessage(HttpStatusCode.NotFound))).SubmitAsync(Tar(), CancellationToken.None),
                Throws.InvalidOperationException.With.Message.Contains("makes no Blender files"));
            Assert.That(() => Renderer(new Service(_ => Json(HttpStatusCode.Accepted, "{}"))).SubmitAsync(Tar(), CancellationToken.None), Throws.InvalidOperationException);
        }
    }

    [TestCase("queued", MatchBlendState.Pending)]
    [TestCase("running", MatchBlendState.Pending)]
    [TestCase("done", MatchBlendState.Done)]
    [TestCase("failed", MatchBlendState.Failed)]
    [TestCase("something else", MatchBlendState.Unknown)]
    public async Task GetAsync_Should_ReadTheState(string state, MatchBlendState expected)
        => Assert.That((await Renderer(new Service(_ => Json(HttpStatusCode.OK, $$"""{"id":"abc","state":"{{state}}"}"""))).GetAsync("abc", CancellationToken.None)).State, Is.EqualTo(expected));

    [Test]
    public async Task GetAsync_Should_NotKnowTheMatch_When_TheServiceDoesNot()
        => Assert.That((await Renderer(new Service(_ => new HttpResponseMessage(HttpStatusCode.NotFound))).GetAsync("abc", CancellationToken.None)).State, Is.EqualTo(MatchBlendState.Unknown));

    [Test]
    public async Task OpenAsync_Should_GiveThePartAskedFor_AndSayWhichItIs()
    {
        var service = new Service(request =>
        {
            var part = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new StringContent(request.Headers.Range!.ToString()) };
            part.Content.Headers.ContentRange = new System.Net.Http.Headers.ContentRangeHeaderValue(5, 11, 100);
            return part;
        });

        await using var part = await Renderer(service).OpenAsync("abc", "bytes=5-11", CancellationToken.None);

        using var text = new StreamReader(part!.Content.Content);
        Assert.That((await text.ReadToEndAsync(), part.Length, part.Range), Is.EqualTo(("bytes=5-11", (long?)10, "bytes 5-11/100")));
    }

    [Test]
    public async Task OpenAsync_Should_SayHowLongTheFileIs_When_ThePartIsPastItsEnd()
    {
        var service = new Service(_ =>
        {
            var none = new HttpResponseMessage(HttpStatusCode.RequestedRangeNotSatisfiable) { Content = new ByteArrayContent([]) };
            none.Content.Headers.ContentRange = new System.Net.Http.Headers.ContentRangeHeaderValue(100);
            return none;
        });

        await using var past = await Renderer(service).OpenAsync("abc", "bytes=100-", CancellationToken.None);

        Assert.That((past!.OutOfRange, past.Range), Is.EqualTo((true, "bytes */100")));
    }

    [Test]
    public async Task OpenAsync_Should_GiveTheWhole_When_NoRangeIsNamed_AndNothing_When_ItIsGone()
    {
        await using var whole = await Renderer(new Service(request => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(request.Headers.Range is null ? "whole" : "part") }))
            .OpenAsync("abc", null, CancellationToken.None);
        var gone = await Renderer(new Service(_ => new HttpResponseMessage(HttpStatusCode.NotFound))).OpenAsync("abc", null, CancellationToken.None);

        using var text = new StreamReader(whole!.Content.Content);
        using (Assert.EnterMultipleScope())
        {
            Assert.That((await text.ReadToEndAsync(), whole.Range), Is.EqualTo(("whole", (string?)null)));
            Assert.That(gone, Is.Null);
            Assert.That(() => Renderer(new Service(_ => new HttpResponseMessage(HttpStatusCode.BadGateway))).OpenAsync("abc", null, CancellationToken.None), Throws.TypeOf<HttpRequestException>());
        }
    }
}

/// <summary>The job that has a match made at the render service, and follows it there.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class MatchBlendJobUnitTests
{
    private static readonly Guid MatchID = Guid.Parse("d8a07d3f-5fdf-450a-a632-7189ae6f8f14");

    private readonly IMatchBlendTar _tar = Substitute.For<IMatchBlendTar>();
    private readonly IMatchBlendRenderer _renderer = Substitute.For<IMatchBlendRenderer>();
    private readonly IJobExecutionContext _run = Substitute.For<IJobExecutionContext>();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 28, 8, 0, 0, TimeSpan.Zero));
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"grif-match-test-{Guid.NewGuid():N}");

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    /// <summary>Runs the job, its waits passing as they come.</summary>
    private async Task<JobRunReport> RunAsync()
    {
        var job = new MatchBlendJob(_tar, _renderer, _time, NullLogger<MatchBlendJob>.Instance) { TemporaryFolder = _folder }.Execute(_run, new MatchBlendRequest(MatchID)).AsTask();
        while (!job.IsCompleted)
        {
            _time.Advance(MatchBlendJob.LookEvery);
            await Task.Delay(1);
        }
        await job;
        return (JobRunReport)_run.Result!;
    }

    [Test]
    public async Task TheMatch_IsSentAgainWhileTheServiceIsBusy_AndFollowedUntilItIsMade()
    {
        var sent = new List<string>();
        _tar.WriteAsync(MatchID, Arg.Any<Stream>(), Arg.Any<CancellationToken>()).Returns(call => call.Arg<Stream>().WriteAsync("a tar"u8.ToArray()).AsTask());
        _renderer.SubmitAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            // As the HTTP client does: it reads the body, and lets go of it
            await using var body = call.Arg<Stream>();
            using var text = new StreamReader(body);
            sent.Add(await text.ReadToEndAsync());
            // Busy, then restarting in the middle of it, then there
            return sent.Count switch { 1 => null, 2 => throw new HttpRequestException("the connection was reset"), _ => "render-1" };
        });
        _renderer.GetAsync("render-1", Arg.Any<CancellationToken>()).Returns(
            _ => new MatchBlendAnswer(MatchBlendState.Pending), _ => throw new HttpRequestException("restarting"), _ => new MatchBlendAnswer(MatchBlendState.Done));

        var report = await RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(string.Join(" | ", sent), Is.EqualTo("a tar | a tar | a tar"));
            await _tar.Received(1).WriteAsync(MatchID, Arg.Any<Stream>(), Arg.Any<CancellationToken>());
            Assert.That(Directory.EnumerateFiles(_folder), Is.Empty);
            Assert.That(report.Result, Is.EqualTo(JobRunResult.Succeeded));
            Assert.That(report.Metrics![MatchBlends.RenderMetric], Is.EqualTo("render-1"));
        }
    }

    [Test]
    public async Task AMatchLeftOnTheWay_ByAProcessThatWasKilled_GoesBeforeTheNext()
    {
        Directory.CreateDirectory(_folder);
        var left = Path.Combine(_folder, "left.tar");
        await File.WriteAllTextAsync(left, "300 MB");
        File.SetLastWriteTimeUtc(left, _time.GetUtcNow().UtcDateTime - MatchBlendJob.Longest - TimeSpan.FromMinutes(1));
        _renderer.SubmitAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>()).Returns("render-1");
        _renderer.GetAsync("render-1", Arg.Any<CancellationToken>()).Returns(new MatchBlendAnswer(MatchBlendState.Done));

        await RunAsync();

        Assert.That(File.Exists(left), Is.False);
    }

    [Test]
    public async Task AFailure_IsSaidForThePage()
    {
        _renderer.SubmitAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>()).Returns("render-1");
        _renderer.GetAsync("render-1", Arg.Any<CancellationToken>()).Returns(new MatchBlendAnswer(MatchBlendState.Failed, "The map could not be read."));
        var failed = await RunAsync();
        _renderer.GetAsync("render-1", Arg.Any<CancellationToken>()).Returns(new MatchBlendAnswer(MatchBlendState.Unknown));
        var forgotten = await RunAsync();
        _renderer.GetAsync("render-1", Arg.Any<CancellationToken>()).Returns(new MatchBlendAnswer(MatchBlendState.Failed));
        var unsaid = await RunAsync();
        _tar.WriteAsync(MatchID, Arg.Any<Stream>(), Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("The match's map has no 3D court yet"));
        var missing = await RunAsync();
        _tar.WriteAsync(MatchID, Arg.Any<Stream>(), Arg.Any<CancellationToken>()).ThrowsAsync(new IOException("a path nobody should see"));
        var broken = await RunAsync();
        _tar.WriteAsync(MatchID, Arg.Any<Stream>(), Arg.Any<CancellationToken>()).ThrowsAsync(new NotSupportedException("a type nobody should see"));
        var other = await RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((failed.Result, failed.Summary), Is.EqualTo((JobRunResult.Failed, "The map could not be read.")));
            Assert.That(forgotten.Summary, Does.Contain("try once more"));
            Assert.That(unsaid.Summary, Is.EqualTo("The render service could not make the file"));
            Assert.That(missing.Summary, Is.EqualTo("The match's map has no 3D court yet"));
            Assert.That(broken.Summary, Is.EqualTo("The render service did not answer"));
            Assert.That(other.Summary, Is.EqualTo("Something went wrong"));
        }
    }

    [Test]
    public async Task AMatchThatIsNeverMade_IsGivenUpOn()
    {
        _renderer.SubmitAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>()).Returns("render-1");
        _renderer.GetAsync("render-1", Arg.Any<CancellationToken>()).Returns(new MatchBlendAnswer(MatchBlendState.Pending));

        var report = await RunAsync();

        Assert.That((report.Result, report.Summary), Is.EqualTo((JobRunResult.Failed, "It took too long")));
        _run.Received().ReportProgress(95, Arg.Any<string>());
    }
}
