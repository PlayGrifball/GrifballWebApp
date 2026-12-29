using GrifballWebApp.Infrastructure.HaloInfinite;
using Microsoft.Extensions.Logging.Testing;
using System.Net;
using System.Net.Http.Headers;

namespace GrifballWebApp.Infrastructure.Test;

/// <summary>The game's Spartan clips as the render service (a fake here) answers for them.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class SpartanAnimationsTests
{
    private sealed class Server(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];
        public List<string?> IfNoneMatch { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked.Add(request.RequestUri!.AbsolutePath);
            IfNoneMatch.Add(request.Headers.TryGetValues("If-None-Match", out var values) ? string.Join(",", values) : null);
            return Task.FromResult(answer(request));
        }
    }

    private static HttpResponseMessage File(params byte[] bytes) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };

    private static HttpSpartanAnimations Animations(Server server) =>
        new(new HttpClient(server) { BaseAddress = new Uri("http://render.test/") }, new FakeLogger<HttpSpartanAnimations>());

    [Test]
    public async Task FetchAsync_Should_GiveAWeaponClassesFileAndItsETag()
    {
        var server = new Server(_ =>
        {
            var response = File(0x67, 0x6C, 0x54, 0x46);
            response.Headers.ETag = new EntityTagHeaderValue("\"v1\"");
            return response;
        });

        var answer = await Animations(server).FetchAsync("ball", null, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((answer.Outcome, answer.ETag, Convert.ToHexString(answer.Bytes!)), Is.EqualTo((SpartanAnimationsOutcome.File, "\"v1\"", "676C5446")));
            Assert.That(server.Asked, Is.EqualTo(new List<string> { "/spartan-animations/ball" }));
            Assert.That(server.IfNoneMatch, Is.EqualTo(new List<string?> { null }));
        }
    }

    [Test]
    public async Task FetchAsync_Should_AskForTheBallModelAtItsOwnAddress()
    {
        var server = new Server(_ => File(0x67, 0x6C));

        var answer = await Animations(server).FetchAsync("ball-model", null, CancellationToken.None);

        Assert.That((answer.Outcome, server.Asked), Is.EqualTo((SpartanAnimationsOutcome.File, new List<string> { "/objects/ball" })));
    }

    [TestCase("shared", "/spartan-animations/shared")]
    [TestCase("thruster-model", "/objects/thruster")]
    [TestCase("sounds", "/objects/sounds")]
    [TestCase("medals", "/objects/medals")]
    [TestCase("fp-hammer", "/first-person-animations/hammer")]
    [TestCase("fp-sword", "/first-person-animations/sword")]
    [TestCase("fp-ball", "/first-person-animations/ball")]
    public async Task FetchAsync_Should_AskForTheSharedAndTheFirstPersonClipsAtTheirOwnAddress(string key, string address)
    {
        var server = new Server(_ => File(0x67, 0x6C));

        var answer = await Animations(server).FetchAsync(key, null, CancellationToken.None);

        Assert.That((answer.Outcome, server.Asked), Is.EqualTo((SpartanAnimationsOutcome.File, new List<string> { address })));
    }

    [Test]
    public async Task FetchAsync_Should_AskWhetherTheFileHasChanged_When_GivenItsETag()
    {
        var server = new Server(_ => new HttpResponseMessage(HttpStatusCode.NotModified));

        var answer = await Animations(server).FetchAsync("hammer", "\"v1\"", CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(answer.Outcome, Is.EqualTo(SpartanAnimationsOutcome.NotModified));
            Assert.That(server.IfNoneMatch, Is.EqualTo(new List<string?> { "\"v1\"" }));
        }
    }

    [Test]
    public async Task FetchAsync_Should_SayNotReadyWithTheWait_When_TheRenderServiceIsStillMakingTheClips()
    {
        var withWait = await Animations(new Server(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(45));
            return response;
        })).FetchAsync("sword", null, CancellationToken.None);
        var without = await Animations(new Server(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable))).FetchAsync("sword", null, CancellationToken.None);

        Assert.That((withWait.Outcome, withWait.RetryAfter, without.Outcome, without.RetryAfter),
            Is.EqualTo((SpartanAnimationsOutcome.NotReady, (TimeSpan?)TimeSpan.FromSeconds(45), SpartanAnimationsOutcome.NotReady, (TimeSpan?)null)));
    }

    [Test]
    public async Task FetchAsync_Should_RefuseWithTheReason_When_TheRenderServiceGivesNoUsableFile()
    {
        var missing = await Animations(new Server(_ => new HttpResponseMessage(HttpStatusCode.NotFound))).FetchAsync("hammer", null, CancellationToken.None);
        var empty = await Animations(new Server(_ => File())).FetchAsync("ball", null, CancellationToken.None);
        var huge = await Animations(new Server(_ => File(new byte[HttpSpartanAnimations.MaxBytes + 1]))).FetchAsync("ball", null, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(missing, Is.EqualTo(new SpartanAnimationsAnswer(SpartanAnimationsOutcome.Refused, Error: "the render service answered 404")));
            Assert.That(empty.Outcome, Is.EqualTo(SpartanAnimationsOutcome.Refused));
            Assert.That(huge.Error, Does.Contain("bytes"));
        }
    }

    [Test]
    public async Task FetchAsync_Should_SayUnreachable_When_TheRenderServiceDoesNotAnswer()
    {
        var down = await Animations(new Server(_ => throw new HttpRequestException("refused"))).FetchAsync("hammer", null, CancellationToken.None);

        Assert.That((down.Outcome, down.Error), Is.EqualTo((SpartanAnimationsOutcome.Unreachable, "HttpRequestException")));
    }

    [Test]
    public async Task FetchAsync_Should_NotAsk_When_TheClassIsNotOneThereAreClipsFor()
    {
        var server = new Server(_ => File(1));

        var answer = await Animations(server).FetchAsync("rifle", null, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(answer.Outcome, Is.EqualTo(SpartanAnimationsOutcome.Refused));
            Assert.That(server.Asked, Is.Empty, "The address asked is never the caller's own words");
        }
    }

    [Test]
    public void FetchAsync_Should_NotSwallowTheCallersCancellation()
    {
        using var gone = new CancellationTokenSource();
        var server = new Server(_ => throw new OperationCanceledException(gone.Token));
        gone.Cancel();

        Assert.That(async () => await Animations(server).FetchAsync("hammer", null, gone.Token), Throws.InstanceOf<OperationCanceledException>());
    }
}
