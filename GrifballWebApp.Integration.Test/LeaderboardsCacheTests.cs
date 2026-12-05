using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using GrifballWebApp.Infrastructure;
using GrifballWebApp.Domain.League;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using GrifballWebApp.Infrastructure.Redis;
using GrifballWebApp.Application.LateLeague;
using GrifballWebApp.Application.Leaderboards;
using GrifballWebApp.Application.Stats;
using GrifballWebApp.Application.Database;

namespace GrifballWebApp.Integration.Test;

/// <summary>
/// The leaderboards' cache (<see cref="AppDistributedCacheExtensions.AddAppDistributedCache"/>): the process's memory with
/// one process, Redis shared by every API pod when scaled out, so a reload on any pod shows the same boards, and the
/// domain events' drop of them (LeaderboardsCacheInvalidation), against a real Valkey.
/// </summary>
[TestFixture]
[NonParallelizable]
public class LeaderboardsCacheTests
{
    private static readonly string[] FirstOnly = ["First"];
    private static readonly string[] BothChampions = ["First", "Second"];
    private static readonly string[] CachedKinds = ["boards", "careers", "rings"];

    private IContainer _redis = null!;
    private string _connectionString = null!;
    private GrifballContext _context = null!;

    [OneTimeSetUp]
    public async Task StartRedis()
    {
        _redis = new ContainerBuilder("docker.io/valkey/valkey:9.1-alpine")
            .WithPortBinding(6379, assignRandomHostPort: true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("Ready to accept connections"))
            .Build();
        await _redis.StartAsync();
        _connectionString = $"{_redis.Hostname}:{_redis.GetMappedPublicPort(6379)}";
    }

    [OneTimeTearDown]
    public async Task StopRedis() => await _redis.DisposeAsync();

    [SetUp]
    public async Task SetUp() => _context = await TestDatabase.NewGrifballContext();

    [TearDown]
    public async Task TearDown() => await _context.DropDatabaseAndDispose();

    /// <summary>An API pod: the app's cache and the leaderboards, over the test's database.</summary>
    private ServiceProvider Pod(Dictionary<string, string?> settings) => new ServiceCollection()
        .AddLogging()
        .AddSingleton(_context)
        .AddSingleton<IApplicationDbContext>(_context)
        .AddTransient<SeasonStatsService>()
        .AddTransient<MatchmakingStatsService>()
        .AddTransient<LeaderboardsService>()
        .AddScoped<LeaderboardsCacheInvalidation>()
        // This process's generation; scaled out, AddAppDistributedCache's Redis one replaces it
        .AddSingleton<ILeaderboardsGeneration, MemoryLeaderboardsGeneration>()
        .AddAppDistributedCache(new ConfigurationBuilder().AddInMemoryCollection(settings).Build())
        .BuildServiceProvider();

    /// <summary>A season won by a team captained by <paramref name="gamertag"/>.</summary>
    private async Task<int> AddChampion(string gamertag, int year)
    {
        var season = Season.Seed(seasonName: $"Season {year}").WithDates(seasonStart: new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Utc), seasonEnd: new DateTime(year, 3, 1, 0, 0, 0, DateTimeKind.Utc));
        _context.Seasons.Add(season);
        await _context.SaveChangesAsync();
        var captain = await _context.AddUser(gamertag.ToLowerInvariant(), gamertag: gamertag);
        var team = await _context.AddTeam(season, gamertag + "'s Team", captain, 1);
        await _context.SeedChampionsAsync(season.SeasonID, "Open", team.TeamID, null, null);
        _context.ChangeTracker.Clear();
        return captain.Id;
    }

    private static async Task<string[]> RingLeaders(ServiceProvider pod)
        => (await pod.GetRequiredService<LeaderboardsService>().GetAsync(null)).RingLeaders.Select(r => r.Gamertag).ToArray();

    /// <summary>How many the spotlight ranks the player among on the championships board.</summary>
    private static async Task<int?> RingsRanked(ServiceProvider pod, int userID)
        => (await pod.GetRequiredService<LeaderboardsService>().GetPlayerRankAsync(null, userID, null))?.Rings.TotalRanked;

    [Test]
    public async Task Without_Redis_the_boards_are_cached_in_the_process()
    {
        await using var pod = Pod(new());
        var first = await AddChampion("First", 2020);

        var before = await RingLeaders(pod);
        var rankedBefore = await RingsRanked(pod, first);
        await AddChampion("Second", 2021);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(pod.GetRequiredService<IDistributedCache>(), Is.InstanceOf<MemoryDistributedCache>());
            Assert.That(before, Is.EqualTo(FirstOnly));
            Assert.That(await RingLeaders(pod), Is.EqualTo(before), "Cached: the new title shows once it expires");
            Assert.That(await RingsRanked(pod, first), Is.EqualTo(rankedBefore).And.EqualTo(1), "The spotlight ranks on the cached counts too");
        }
    }

    [Test]
    public async Task GetAsync_Should_ShowAChangeAtOnce_When_ItIsCommitted_WithoutRedis()
    {
        await using var pod = Pod(new());
        var first = await AddChampion("First", 2020);
        await RingLeaders(pod);
        await RingsRanked(pod, first);

        await AddChampion("Second", 2021);
        await Invalidate(pod);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await RingLeaders(pod), Is.EquivalentTo(BothChampions));
            Assert.That(await RingsRanked(pod, first), Is.EqualTo(2));
        }
    }

    [Test]
    public async Task With_Redis_every_pod_shows_the_boards_one_pod_cached()
    {
        var settings = RedisSettings();
        await using var podA = Pod(settings);
        await using var podB = Pod(settings);
        var first = await AddChampion("First", 2020);

        var fromA = await RingLeaders(podA);
        var rankedFromA = await RingsRanked(podA, first);
        // Written to Redis in the background, once pod A has its value: under the app's prefix, on the pods' one connection
        await UntilCachedInRedis(podA, settings);
        // A result reported after pod A cached the boards: pod B shows what pod A cached, not a newer count of its own
        await AddChampion("Second", 2021);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(podA.GetRequiredService<IDistributedCache>(), Is.InstanceOf<RedisCache>());
            Assert.That(fromA, Is.EqualTo(FirstOnly));
            Assert.That(await RingLeaders(podB), Is.EqualTo(fromA));
            Assert.That(await RingsRanked(podB, first), Is.EqualTo(rankedFromA).And.EqualTo(1));
        }
    }

    [Test]
    public async Task GetAsync_Should_ShowAChangeOnEveryPod_When_OnePodCommitsIt()
    {
        var settings = RedisSettings();
        await using var podA = Pod(settings);
        await using var podB = Pod(settings);
        var first = await AddChampion("First", 2020);
        // Both pods have read the boards: pod B holds them in its own memory too
        await RingLeaders(podA);
        await RingsRanked(podA, first);
        await UntilCachedInRedis(podA, settings);
        await RingLeaders(podB);
        await RingsRanked(podB, first);

        // A title committed on pod A (or a worker): pod B's next read is the new generation's, once pod A's count (sent
        // without waiting, on pod A's connection) has reached Redis
        var before = await podB.GetRequiredService<ILeaderboardsGeneration>().CurrentAsync(CancellationToken.None);
        await AddChampion("Second", 2021);
        await Invalidate(podA);
        await UntilGenerationIsNot(podB, before);
        await using var podC = Pod(settings);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await RingLeaders(podB), Is.EquivalentTo(BothChampions), "a pod that had them cached");
            Assert.That(await RingsRanked(podB, first), Is.EqualTo(2));
            Assert.That(await RingLeaders(podA), Is.EquivalentTo(BothChampions));
            Assert.That(await RingLeaders(podC), Is.EquivalentTo(BothChampions), "a pod started since");
        }
    }

    [Test]
    public async Task GetAsync_Should_ComputeAndCacheTheBoards_When_TheAskerLeaves()
    {
        await using var pod = Pod(new());
        await AddChampion("First", 2020);
        using var left = new CancellationTokenSource();
        await left.CancelAsync();

        // Those who asked meanwhile wait on this computation, on this asker's database context: it isn't abandoned
        var boards = await pod.GetRequiredService<LeaderboardsService>().GetAsync(null, left.Token);
        await AddChampion("Second", 2021);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(boards.RingLeaders.Select(r => r.Gamertag), Is.EqualTo(FirstOnly));
            Assert.That(await RingLeaders(pod), Is.EqualTo(FirstOnly), "kept: the next asker reads it");
        }
    }

    [Test]
    public async Task With_Redis_down_the_boards_are_computed_not_failed()
    {
        // Nothing listens there, and the connect gives up at once
        await using var pod = Pod(new() { ["ConnectionStrings:Redis"] = "127.0.0.1:9,connectTimeout=200" });
        await AddChampion("First", 2020);

        Assert.That(await RingLeaders(pod), Is.EqualTo(FirstOnly));
    }

    /// <summary>The settings of a scaled-out pod, with the test's own prefix: keys of other runs (and environments sharing a server) are not its.</summary>
    private Dictionary<string, string?> RedisSettings() => new()
    {
        ["ConnectionStrings:Redis"] = _connectionString,
        ["SignalR:RedisChannelPrefix"] = $"test-{Guid.NewGuid():N}",
    };

    /// <summary>What a committed title change does on the pod it's saved on (the domain events' handler).</summary>
    private async Task Invalidate(ServiceProvider pod)
    {
        var season = await _context.Seasons.AsNoTracking().FirstAsync();
        using var scope = pod.CreateScope();
        await scope.ServiceProvider.GetRequiredService<LeaderboardsCacheInvalidation>().Handle(new SeasonChampionsChanged(season), CancellationToken.None);
    }

    [Test]
    public async Task RedisGeneration_Should_NeverCountAGenerationAgain_When_RedisLosesTheCounter()
    {
        var settings = RedisSettings();
        await using var pod = Pod(settings);
        var generation = pod.GetRequiredService<ILeaderboardsGeneration>();
        await generation.NextAsync(CancellationToken.None);
        var before = await generation.CurrentAsync(CancellationToken.None);

        // A Redis restarted without its data (no persistence), or flushed
        var redis = (await pod.GetRequiredService<AppRedis>().ConnectAsync()).GetDatabase();
        await redis.KeyDeleteAsync($"{settings["SignalR:RedisChannelPrefix"]}:leaderboards:generation");
        await generation.NextAsync(CancellationToken.None);

        Assert.That(await generation.CurrentAsync(CancellationToken.None), Is.GreaterThan(before), "the entries pods hold of earlier generations stay out of date");
    }

    /// <summary>Waits (up to 10 seconds) for the pod to read a generation other than <paramref name="before"/>.</summary>
    private static async Task UntilGenerationIsNot(ServiceProvider pod, long before)
    {
        var generation = pod.GetRequiredService<ILeaderboardsGeneration>();
        for (var tries = 0; tries < 200; tries++)
        {
            if (await generation.CurrentAsync(CancellationToken.None) != before)
                return;
            await Task.Delay(50);
        }
        Assert.Fail($"The generation is still {before}");
    }

    /// <summary>Waits (up to 10 seconds) for the current generation's boards, careers and titles of every format to be in Redis, under the pod's prefix.</summary>
    private static async Task UntilCachedInRedis(ServiceProvider pod, Dictionary<string, string?> settings)
    {
        var generation = await pod.GetRequiredService<ILeaderboardsGeneration>().CurrentAsync(CancellationToken.None);
        var keys = CachedKinds.Select(kind => LeaderboardsCache.Key(generation, kind, "all")).ToArray();
        var redis = (await pod.GetRequiredService<AppRedis>().ConnectAsync()).GetDatabase();
        var prefixed = keys.Select(k => new StackExchange.Redis.RedisKey($"{settings["SignalR:RedisChannelPrefix"]}:{k}")).ToArray();
        for (var tries = 0; tries < 200; tries++)
        {
            if (await redis.KeyExistsAsync(prefixed) == prefixed.Length)
                return;
            await Task.Delay(50);
        }
        Assert.Fail($"Not in Redis: {string.Join(", ", keys)}");
    }
}
