using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;

namespace GrifballWebApp.Application.Test;

/// <summary>Real HybridCaches for the services that cache through one.</summary>
internal static class TestHybridCache
{
    /// <summary>One that keeps nothing: every ask computes, as a test that changes the data between asks needs.</summary>
    public static HybridCache Uncached() => Create(new HybridCacheEntryOptions
    {
        Flags = HybridCacheEntryFlags.DisableLocalCache | HybridCacheEntryFlags.DisableDistributedCache,
    });

    /// <summary>One in this process's memory, with <paramref name="distributed"/> behind it (as Redis is, scaled out) when given.</summary>
    public static HybridCache Create(HybridCacheEntryOptions? defaults = null, IDistributedCache? distributed = null)
    {
        var services = new ServiceCollection();
        if (distributed is not null)
            services.AddSingleton(distributed);
        services.AddHybridCache(options => options.DefaultEntryOptions = defaults);
        return services.BuildServiceProvider().GetRequiredService<HybridCache>();
    }
}
