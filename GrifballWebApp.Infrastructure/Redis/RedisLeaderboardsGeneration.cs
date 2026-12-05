using GrifballWebApp.Application.Leaderboards;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace GrifballWebApp.Infrastructure.Redis;

/// <summary>
/// The leaderboards cache's generation, scaled out (<see cref="ILeaderboardsGeneration"/>): one counter in Redis under the
/// app's prefix, which every pod reads and a change counts up, so a new generation is every pod's at once.
/// <list type="bullet">
/// <item>A missing counter (a Redis that restarted without it, or was flushed) starts from the clock's ticks, which only
/// grow, so it never counts generations a pod still holds entries of.</item>
/// <item>A change never waits on Redis (fire and forget): the save that made it isn't held up by a Redis that's down.</item>
/// <item>While Redis can't be reached, this process's own generation (negative, so never one of Redis's) is used, and
/// the outage is logged once.</item>
/// </list>
/// </summary>
public sealed class RedisLeaderboardsGeneration(AppRedis redis, string key, TimeProvider time, ILogger<RedisLeaderboardsGeneration> logger)
    : ILeaderboardsGeneration
{
    /// <summary>INCR, the counter first set to ARGV[1] (the clock's ticks) when it's missing.</summary>
    internal const string IncrementScript = "if redis.call('EXISTS', KEYS[1]) == 0 then redis.call('SET', KEYS[1], ARGV[1]) end return redis.call('INCR', KEYS[1])";

    private readonly MemoryLeaderboardsGeneration _local = new();
    private int _down;

    public async Task<long> CurrentAsync(CancellationToken cancellationToken)
    {
        try
        {
            var connection = await redis.ConnectAsync();
            if (connection.IsConnected)
            {
                var database = connection.GetDatabase();
                var value = await database.StringGetAsync(key);
                if (value.IsNull)
                {
                    await database.StringSetAsync(key, Seed(), when: When.NotExists);
                    value = await database.StringGetAsync(key);
                }
                if (Interlocked.Exchange(ref _down, 0) == 1)
                    logger.LogInformation("The leaderboards generation is Redis's again");
                return (long)value;
            }
            Down(null);
        }
        catch (Exception e) when (e is RedisException or TimeoutException or InvalidCastException)
        {
            Down(e);
        }
        return -1 - await _local.CurrentAsync(cancellationToken);
    }

    public async Task NextAsync(CancellationToken cancellationToken)
    {
        // This process's too, for while Redis is down
        await _local.NextAsync(cancellationToken);
        var connection = await redis.ConnectAsync();
        await connection.GetDatabase().ScriptEvaluateAsync(IncrementScript, new RedisKey[] { key }, new RedisValue[] { Seed() }, CommandFlags.FireAndForget);
    }

    private long Seed() => time.GetUtcNow().UtcTicks;

    private void Down(Exception? e)
    {
        if (Interlocked.Exchange(ref _down, 1) == 0)
            logger.LogWarning(e, "Could not read the leaderboards generation from Redis; using this process's until it's back");
    }
}
