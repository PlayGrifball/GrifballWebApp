using GrifballWebApp.Application.Chat;
using GrifballWebApp.Application.Leaderboards;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace GrifballWebApp.Infrastructure.Redis;

public static class AppDistributedCacheExtensions
{
    /// <summary>
    /// The largest entry <see cref="HybridCache"/> keeps. Its default, 1 MB, would leave the leaderboards' careers of every
    /// player uncached (logged, and computed on every read) once there are enough players.
    /// </summary>
    public const long MaximumPayloadBytes = 32 * 1024 * 1024;

    /// <summary>
    /// The app's caches. <see cref="HybridCache"/>, what the app caches through: the process's memory, a value computed
    /// once however many ask for it at the same time, and, scaled out (<c>ConnectionStrings:Redis</c>), Redis behind it
    /// so every API pod reads and writes the same entries. Under it the
    /// <see cref="Microsoft.Extensions.Caching.Distributed.IDistributedCache"/>: Redis over the process's one connection
    /// (<see cref="AppRedis"/>), with keys under the app's prefix (<see cref="AppRedisExtensions.ChannelPrefix"/>), so
    /// environments can share a server; unset (one process), the process's memory, which HybridCache doesn't use as a
    /// second level (it would only copy its own).
    /// </summary>
    public static IServiceCollection AddAppDistributedCache(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddHybridCache(options => options.MaximumPayloadBytes = MaximumPayloadBytes);
        if (!services.TryAddAppRedis(configuration))
            return services.AddDistributedMemoryCache();

        var prefix = AppRedisExtensions.ChannelPrefix(configuration);
        services.AddStackExchangeRedisCache(options => options.InstanceName = prefix + ":");
        services.AddOptions<RedisCacheOptions>().Configure<AppRedis>((options, redis) => options.ConnectionMultiplexerFactory = () => redis.ConnectAsync());
        // The chat's waiting changes there too: a take is atomic across the pods (the cache's get then remove isn't)
        services.AddSingleton<IChatWaiting>(sp => new RedisChatWaiting(sp.GetRequiredService<AppRedis>(), prefix));
        // And its forms waiting for their answers, for the same reason
        services.AddSingleton<IChatForms>(sp => new RedisChatForms(sp.GetRequiredService<AppRedis>(), prefix));
        // The leaderboards cache's generation, so a change one pod (or a worker) commits is every pod's next read
        var generationKey = AppRedisExtensions.Key(configuration, "leaderboards", "generation");
        services.AddSingleton<ILeaderboardsGeneration>(sp => new RedisLeaderboardsGeneration(sp.GetRequiredService<AppRedis>(), generationKey,
            sp.GetService<TimeProvider>() ?? TimeProvider.System, sp.GetRequiredService<ILogger<RedisLeaderboardsGeneration>>()));
        return services;
    }
}
