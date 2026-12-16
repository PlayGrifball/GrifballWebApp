using GrifballWebApp.Infrastructure.HaloInfinite;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using System.Net;

namespace GrifballWebApp.Infrastructure.Test;

/// <summary>The game's Spartan clips, from the render service (a fake here) and kept in memory.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class SpartanAnimationsTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 16, 2, 0, 0, TimeSpan.Zero));
    private readonly MemoryCache _cache = new(new MemoryCacheOptions());

    [TearDown]
    public void DisposeCache() => _cache.Dispose();

    private sealed class Server(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        private readonly Lock _lock = new();

        public List<string> Asked { get; } = [];

        /// <summary>Set: it answers only once this is done.</summary>
        public Task Hold { get; init; } = Task.CompletedTask;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (_lock)
                Asked.Add(request.RequestUri!.AbsolutePath);
            await Hold;
            return answer(request);
        }
    }

    private static HttpResponseMessage File(params byte[] bytes) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };

    /// <summary>The clips as a request has them: its own instance, over the cache and clock every request shares.</summary>
    private HttpSpartanAnimations Animations(Server server) =>
        new(new HttpClient(server) { BaseAddress = new Uri("http://render.test/") }, _cache, new FakeLogger<HttpSpartanAnimations>(), _time);

    [Test]
    public async Task GetAsync_Should_GiveAWeaponClassesClips_AskingTheRenderServiceOnce()
    {
        var server = new Server(_ => File(0x67, 0x6C, 0x54, 0x46));
        var animations = Animations(server);

        var first = await animations.GetAsync("hammer", CancellationToken.None);
        var ball = await animations.GetAsync("ball", CancellationToken.None);
        var again = await animations.GetAsync("hammer", CancellationToken.None);
        var other = await animations.GetAsync("rifle", CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Convert.ToHexString(first!.Bytes), Is.EqualTo("676C5446"));
            Assert.That(again, Is.SameAs(first));
            Assert.That(other, Is.Null, "Not a class there are clips for: not asked");
            Assert.That(ball, Is.Not.Null);
            Assert.That(server.Asked, Is.EqualTo(new List<string> { "/spartan-animations/hammer", "/spartan-animations/ball" }));
        }
    }

    [Test]
    public async Task GetAsync_Should_WorkWithTheSystemsClock_When_GivenNone()
    {
        var animations = new HttpSpartanAnimations(new HttpClient(new Server(_ => File(1))) { BaseAddress = new Uri("http://render.test/") }, _cache, new FakeLogger<HttpSpartanAnimations>());

        Assert.That((await animations.GetAsync("hammer", CancellationToken.None))!.Bytes, Has.Length.EqualTo(1));
    }

    [Test]
    public async Task GetAsync_Should_NameAFileByItsContents()
    {
        var first = await Animations(new Server(_ => File(1, 2, 3))).GetAsync("hammer", CancellationToken.None);
        var same = await Animations(new Server(_ => File(1, 2, 3))).GetAsync("sword", CancellationToken.None);
        var other = await Animations(new Server(_ => File(1, 2, 4))).GetAsync("ball", CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(first!.Version, Has.Length.EqualTo(32).And.Match("^[0-9a-f]+$"));
            Assert.That(same!.Version, Is.EqualTo(first.Version));
            Assert.That(other!.Version, Is.Not.EqualTo(first.Version));
        }
    }

    [Test]
    public async Task GetAsync_Should_GiveNone_When_TheRenderServiceHasNoneToGive()
    {
        var making = await Animations(new Server(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable))).GetAsync("sword", CancellationToken.None);
        var down = await Animations(new Server(_ => throw new HttpRequestException("refused"))).GetAsync("hammer", CancellationToken.None);
        var empty = await Animations(new Server(_ => File())).GetAsync("ball", CancellationToken.None);

        Assert.That((making, down, empty), Is.EqualTo(((SpartanAnimationFile?)null, (SpartanAnimationFile?)null, (SpartanAnimationFile?)null)));
    }

    [Test]
    public async Task GetAsync_Should_LeaveTheRenderServiceAloneForAWhile_When_ItHadNoneToGive()
    {
        var none = new Server(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));

        var first = await Animations(none).GetAsync("sword", CancellationToken.None);
        _time.Advance(HttpSpartanAnimations.NoneFor - TimeSpan.FromSeconds(1));
        var soon = await Animations(none).GetAsync("sword", CancellationToken.None);
        // Another class is its own question
        await Animations(none).GetAsync("ball", CancellationToken.None);
        _time.Advance(TimeSpan.FromSeconds(2));
        var later = await Animations(new Server(_ => File(1))).GetAsync("sword", CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((first, soon), Is.EqualTo(((SpartanAnimationFile?)null, (SpartanAnimationFile?)null)));
            Assert.That(none.Asked, Is.EqualTo(new List<string> { "/spartan-animations/sword", "/spartan-animations/ball" }), "Not asked again within the half minute");
            Assert.That(later!.Bytes, Has.Length.EqualTo(1), "Asked again after it, and nothing kept of the failure");
        }
    }

    [Test]
    public async Task GetAsync_Should_AskAgainAfterAnHour_AndKeepTheNewFile()
    {
        var old = await Animations(new Server(_ => File(1))).GetAsync("hammer", CancellationToken.None);
        _time.Advance(HttpSpartanAnimations.KeptFor - TimeSpan.FromSeconds(1));
        var unasked = new Server(_ => File(2));
        var still = await Animations(unasked).GetAsync("hammer", CancellationToken.None);
        _time.Advance(TimeSpan.FromSeconds(2));

        var newer = await Animations(new Server(_ => File(2))).GetAsync("hammer", CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(still, Is.SameAs(old));
            Assert.That(unasked.Asked, Is.Empty);
            Assert.That(newer!.Bytes, Is.EqualTo(new byte[] { 2 }));
            Assert.That(newer.Version, Is.Not.EqualTo(old!.Version));
        }
    }

    [Test]
    public async Task GetAsync_Should_KeepServingTheOldFile_When_ARefreshFails()
    {
        var old = await Animations(new Server(_ => File(1))).GetAsync("hammer", CancellationToken.None);
        _time.Advance(HttpSpartanAnimations.KeptFor + TimeSpan.FromHours(30));
        var down = new Server(_ => throw new HttpRequestException("refused"));

        var stale = await Animations(down).GetAsync("hammer", CancellationToken.None);
        var again = await Animations(down).GetAsync("hammer", CancellationToken.None);
        _time.Advance(HttpSpartanAnimations.NoneFor + TimeSpan.FromSeconds(1));
        var back = await Animations(new Server(_ => File(2))).GetAsync("hammer", CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(stale, Is.SameAs(old), "Old clips beat none");
            Assert.That(again, Is.SameAs(old));
            Assert.That(down.Asked, Has.Count.EqualTo(1), "The failed refresh is not tried again by every request");
            Assert.That(back!.Bytes, Is.EqualTo(new byte[] { 2 }));
        }
    }

    [Test]
    public async Task GetAsync_Should_FetchAClassOnce_When_ManyAskAtOnce()
    {
        var release = new TaskCompletionSource();
        var server = new Server(_ => File(1)) { Hold = release.Task };

        var askers = Enumerable.Range(0, 8).Select(_ => Animations(server).GetAsync("hammer", CancellationToken.None)).ToList();
        release.SetResult();
        var files = await Task.WhenAll(askers);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(server.Asked, Has.Count.EqualTo(1));
            Assert.That(files, Has.All.SameAs(files[0]));
        }
    }

    [Test]
    public async Task GetAsync_Should_GiveUpWaitingForItsTurn_When_TheRequestIsCanceled()
    {
        var release = new TaskCompletionSource();
        var server = new Server(_ => File(1)) { Hold = release.Task };
        var first = Animations(server).GetAsync("hammer", CancellationToken.None);
        using var gone = new CancellationTokenSource();

        var waiting = Animations(server).GetAsync("hammer", gone.Token);
        await gone.CancelAsync();

        Assert.That(async () => await waiting, Throws.InstanceOf<OperationCanceledException>());
        release.SetResult();
        Assert.That(await first, Is.Not.Null);
    }
}
