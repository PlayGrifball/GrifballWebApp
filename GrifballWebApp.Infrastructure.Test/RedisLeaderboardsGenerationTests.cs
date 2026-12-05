using GrifballWebApp.Infrastructure.Redis;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using StackExchange.Redis;

namespace GrifballWebApp.Infrastructure.Test;

/// <summary>
/// The leaderboards generation in Redis, on a substituted connection: a change never waits on Redis, and while Redis can't
/// be reached this process's own generation is used and the outage logged once. Against a real Valkey (a lost counter
/// never counting again): Integration.Test's LeaderboardsCacheTests.
/// </summary>
[TestFixture]
public class RedisLeaderboardsGenerationTests
{
    private const string Key = "grif:leaderboards:generation";

    private IConnectionMultiplexer _connection = null!;
    private IDatabase _database = null!;
    private FakeLogger<RedisLeaderboardsGeneration> _logger = null!;
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 5, 0, 0, 0, TimeSpan.Zero));

    [SetUp]
    public void SetUp()
    {
        _connection = Substitute.For<IConnectionMultiplexer>();
        _database = Substitute.For<IDatabase>();
        _logger = new FakeLogger<RedisLeaderboardsGeneration>();
        _connection.GetDatabase(Arg.Any<int>(), Arg.Any<object?>()).Returns(_database);
    }

    [TearDown]
    public void TearDown() => _connection.Dispose();

    private AppRedis Redis() => new(_ => Task.FromResult(_connection));

    private RedisLeaderboardsGeneration Generation(AppRedis redis) => new(redis, Key, _time, _logger);

    [Test]
    public async Task NextAsync_Should_NotWaitOnRedis_AndStartAMissingCounterFromTheClock()
    {
        _connection.IsConnected.Returns(true);
        await using var redis = Redis();

        await Generation(redis).NextAsync(CancellationToken.None);

        await _database.Received(1).ScriptEvaluateAsync(RedisLeaderboardsGeneration.IncrementScript,
            Arg.Is<RedisKey[]>(keys => keys.Single() == Key),
            Arg.Is<RedisValue[]>(values => (long)values.Single() == _time.GetUtcNow().UtcTicks),
            CommandFlags.FireAndForget);
    }

    [Test]
    public async Task CurrentAsync_Should_UseThisProcesssGeneration_AndLogOnce_When_RedisIsDown()
    {
        _connection.IsConnected.Returns(false);
        await using var redis = Redis();
        var generation = Generation(redis);

        var before = await generation.CurrentAsync(CancellationToken.None);
        await generation.NextAsync(CancellationToken.None);
        var after = await generation.CurrentAsync(CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((before, after), Is.EqualTo((-1L, -2L)), "negative: never one of Redis's; a change here still counts");
            await _database.DidNotReceive().StringGetAsync(Arg.Any<RedisKey>(), Arg.Any<CommandFlags>());
            Assert.That(_logger.Collector.GetSnapshot().Count(r => r.Level == LogLevel.Warning), Is.EqualTo(1), "an outage, logged once");
        }
    }

    [Test]
    public async Task CurrentAsync_Should_BeRedissCounter_AndSayItsBack_When_RedisAnswersAgain()
    {
        _connection.IsConnected.Returns(false, true);
        _database.StringGetAsync(Key, Arg.Any<CommandFlags>()).Returns((RedisValue)42L);
        await using var redis = Redis();
        var generation = Generation(redis);

        await generation.CurrentAsync(CancellationToken.None);
        var back = await generation.CurrentAsync(CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(back, Is.EqualTo(42L));
            Assert.That(_logger.Collector.GetSnapshot().Select(r => r.Level), Is.EqualTo(new[] { LogLevel.Warning, LogLevel.Information }));
        }
    }

    [Test]
    public async Task CurrentAsync_Should_StartFromTheClock_When_RedisHasNoCounter()
    {
        _connection.IsConnected.Returns(true);
        var ticks = _time.GetUtcNow().UtcTicks;
        _database.StringGetAsync(Key, Arg.Any<CommandFlags>()).Returns(RedisValue.Null, (RedisValue)ticks);
        await using var redis = Redis();

        var current = await Generation(redis).CurrentAsync(CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(current, Is.EqualTo(ticks), "set if still missing, then read back (another pod may have set it first)");
            await _database.Received(2).StringGetAsync(Key, Arg.Any<CommandFlags>());
        }
    }

    [Test]
    public async Task CurrentAsync_Should_UseThisProcesssGeneration_When_RedisFails()
    {
        _connection.IsConnected.Returns(true);
        _database.StringGetAsync(Key, Arg.Any<CommandFlags>()).ThrowsAsync(new RedisConnectionException(ConnectionFailureType.SocketFailure, "down"));
        await using var redis = Redis();

        var current = await Generation(redis).CurrentAsync(CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(current, Is.EqualTo(-1L));
            Assert.That(_logger.Collector.GetSnapshot().Single().Exception, Is.TypeOf<RedisConnectionException>());
        }
    }
}
