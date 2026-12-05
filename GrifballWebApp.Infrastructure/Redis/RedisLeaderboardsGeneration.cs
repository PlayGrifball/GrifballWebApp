using GrifballWebApp.Application.Leaderboards;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace GrifballWebApp.Infrastructure.Redis;

/// <summary>
/// The leaderboards cache's generation, scaled out (<see cref="ILeaderboardsGeneration"/>): one counter in Redis under the
/// app's prefix, which every pod reads and a change counts up (INCR), so a new generation is every pod's at once. A Redis
/// that can't be read gives no generation (logged): the boards are computed, as with no cache.
/// </summary>
public sealed class RedisLeaderboardsGeneration(AppRedis redis, string key, ILogger<RedisLeaderboardsGeneration> logger) : ILeaderboardsGeneration
{
    public async Task<long?> CurrentAsync(CancellationToken cancellationToken)
    {
        try
        {
            var value = await (await DatabaseAsync()).StringGetAsync(key);
            return value.IsNull ? 0 : (long)value;
        }
        catch (Exception e) when (e is RedisException or TimeoutException or ObjectDisposedException)
        {
            logger.LogWarning(e, "Could not read the leaderboards generation; computing them");
            return null;
        }
    }

    public async Task NextAsync(CancellationToken cancellationToken) => await (await DatabaseAsync()).StringIncrementAsync(key);

    private async Task<IDatabase> DatabaseAsync() => (await redis.ConnectAsync()).GetDatabase();
}
