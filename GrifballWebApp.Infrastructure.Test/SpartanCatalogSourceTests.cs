using System.Net;
using System.Text;
using GrifballWebApp.Application.Spartan;
using GrifballWebApp.Infrastructure.Spartan;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PlayGrifball.InfiniteSpartanRender.Client;

namespace GrifballWebApp.Infrastructure.Test;

/// <summary>The render service's catalog: read once per few minutes, mapped to the app's own types, null when the service is down.</summary>
[TestFixture]
public class SpartanCatalogSourceTests
{
    private const string Json = """
        {"cores":[{"name":"Mark VII","regions":[{"kind":"REGION","key":"helmet","region":100,"pieces":[{"permutation":1,"name":"Mark VII"},{"permutation":2,"name":null}]}],
           "body":{"bodyTypes":["Small","Medium"],"leftArm":["None","Full"],"rightArm":["None"],"leftLeg":["None","Full"],"rightLeg":["None"]}}],
         "coatings":["111"],"visors":["Plain"],"pendingCores":["Chimera"],
         "weapons":[{"name":"VK78 Commando Rifle","coreType":"WeaponCommando","tags":[-40348340],"coatings":["5"]}],
         "poses":[{"name":"Ruthless War Club","stance":-1887947697,"weapon":"Gravity Hammer"}]}
        """;

    /// <summary>Answers every request with <paramref name="reply"/>'s, once <paramref name="answer"/> (when given) completes.</summary>
    private sealed class Handler(Func<HttpResponseMessage> reply, Task? answer = null) : HttpMessageHandler
    {
        private int _calls;

        public int Calls => _calls;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            if (answer is not null)
                await answer;
            return reply();
        }
    }

    private static HttpResponseMessage Ok() => new(HttpStatusCode.OK)
    {
        Content = new StringContent(Json, Encoding.UTF8, "application/json"),
    };

    private static SpartanCatalogSource Source(Handler handler) => new(
        new InfiniteSpartanRenderClient(new HttpClient(handler) { BaseAddress = new Uri("http://render.test/") }),
        HybridCaches.InMemory(), NullLogger<SpartanCatalogSource>.Instance);

    // Records compare their lists by reference: compare a weapon by its values
    private static readonly IEqualityComparer<GrifballWebApp.Application.Spartan.SpartanCatalogWeapon> WeaponComparer = EqualityComparer<GrifballWebApp.Application.Spartan.SpartanCatalogWeapon>.Create(
        (a, b) => a!.Name == b!.Name && a.CoreType == b.CoreType && a.Tags.SequenceEqual(b.Tags) && a.Coatings.SequenceEqual(b.Coatings), w => w.Name.GetHashCode());

    [Test]
    public async Task TheCatalog_IsMappedToTheAppsTypes()
    {
        var catalog = await Source(new Handler(Ok)).Get();

        Assert.That(catalog, Is.Not.Null);
        var region = catalog!.Cores.Single().Regions.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(region.Key, Is.EqualTo("helmet"));
            Assert.That(region.Region, Is.EqualTo(100));
            Assert.That(region.Pieces.Select(p => p.Name), Is.EqualTo(new List<string?> { "Mark VII", null }));
            Assert.That(catalog.Coatings, Is.EqualTo(new List<string> { "111" }));
            Assert.That(catalog.PendingCores, Is.EqualTo(new List<string> { "Chimera" }));
            Assert.That(catalog.Visors, Is.EqualTo(new List<string> { "Plain" }));
            Assert.That(catalog.Weapons, Is.EqualTo(new List<GrifballWebApp.Application.Spartan.SpartanCatalogWeapon> { new("VK78 Commando Rifle", "WeaponCommando", [-40348340], ["5"]) }).Using(WeaponComparer));
            Assert.That(catalog.Poses, Is.EqualTo(new List<GrifballWebApp.Application.Spartan.SpartanCatalogPose> { new("Ruthless War Club", -1887947697, "Gravity Hammer") }));
            var body = catalog.Cores.Single().Body!;
            Assert.That(string.Join("|", new[] { body.BodyTypes, body.LeftArm, body.RightArm, body.LeftLeg, body.RightLeg }.Select(o => string.Join(",", o))),
                Is.EqualTo("Small,Medium|None,Full|None|None,Full|None"));
        }
    }

    [Test]
    public void ACoreFromAServiceWithoutBodies_HasNoBodyOptions()
    {
        var catalog = SpartanCatalogSource.Map(new PlayGrifball.InfiniteSpartanRender.Client.SpartanCatalog([new("Mark VII", [])], [], [], []));

        Assert.That(catalog.Cores.Single().Body, Is.Null);
    }

    [Test]
    public async Task TheCatalog_IsAskedForOnce_WhileItIsKept()
    {
        var handler = new Handler(Ok);
        var source = Source(handler);

        await source.Get();
        await source.Get();

        Assert.That(handler.Calls, Is.EqualTo(1));
    }

    [Test]
    public async Task Get_AsksTheServiceOnce_ForAsksAtTheSameTime()
    {
        var answer = new TaskCompletionSource();
        var handler = new Handler(Ok, answer.Task);
        var source = Source(handler);

        var first = source.Get();
        var second = source.Get();
        answer.SetResult();
        var catalogs = await Task.WhenAll(first, second);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(handler.Calls, Is.EqualTo(1));
            Assert.That(catalogs, Has.All.Not.Null);
        }
    }

    [Test]
    public async Task AServiceThatAnswersWithAnError_GivesNull_AndIsAskedAgainNextTime()
    {
        var handler = new Handler(() => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var source = Source(handler);

        var first = await source.Get();
        var second = await source.Get();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(first, Is.Null);
            Assert.That(second, Is.Null);
        }
        Assert.That(handler.Calls, Is.EqualTo(2));
    }

    [Test]
    public async Task AServiceThatCannotBeReached_GivesNull()
    {
        var source = Source(new Handler(() => throw new HttpRequestException("down")));

        Assert.That(await source.Get(), Is.Null);
    }

    [Test]
    public async Task ACanceledAsk_StaysCanceled_InsteadOfLookingLikeADownService()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var source = Source(new Handler(() => throw new TaskCanceledException()));

        await Assert.CatchAsync<OperationCanceledException>(() => source.Get(cts.Token));
    }

    [TestCase(null, SpartanRenderServiceExtensions.DefaultBaseAddress)]
    [TestCase("  http://other.test:9/  ", "http://other.test:9/")]
    public async Task TheBaseAddress_IsTheSettingOrTheInClusterService(string? setting, string expected)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(
            setting is null ? [] : new Dictionary<string, string?> { [SpartanRenderServiceExtensions.BaseAddressKey] = setting }).Build();
        var seen = new List<Uri?>();
        var services = new ServiceCollection().AddLogging().AddSpartanRender(config);
        services.ConfigureHttpClientDefaults(b => b.ConfigurePrimaryHttpMessageHandler(() => new Recorder(seen)));

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        Assert.That(scope.ServiceProvider.GetRequiredService<ISpartanCatalogSource>(), Is.TypeOf<SpartanCatalogSource>());

        await scope.ServiceProvider.GetRequiredService<ISpartanCatalogSource>().Get();

        Assert.That(seen.Single()!.GetLeftPart(UriPartial.Authority) + "/", Is.EqualTo(new Uri(expected).GetLeftPart(UriPartial.Authority) + "/"));
    }

    [TestCase(null, null)]
    [TestCase("", null)]
    [TestCase("  render-key  ", "render-key")]
    public async Task TheApiKey_IsSentAsTheCallersNameForTheRenderService_WhenSet(string? setting, string? expected)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(
            setting is null ? [] : new Dictionary<string, string?> { [SpartanRenderServiceExtensions.ApiKeyKey] = setting }).Build();
        var keys = new List<string?>();
        var services = new ServiceCollection().AddLogging().AddSpartanRender(config);
        services.ConfigureHttpClientDefaults(b => b.ConfigurePrimaryHttpMessageHandler(() => new KeyRecorder(keys)));

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ISpartanCatalogSource>().Get();

        Assert.That(keys.Single(), Is.EqualTo(expected));
    }

    private sealed class KeyRecorder(List<string?> keys) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            keys.Add(request.Headers.TryGetValues("X-Api-Key", out var values) ? values.Single() : null);
            return Task.FromResult(Ok());
        }
    }

    private sealed class Recorder(List<Uri?> seen) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            seen.Add(request.RequestUri);
            return Task.FromResult(Ok());
        }
    }
}
