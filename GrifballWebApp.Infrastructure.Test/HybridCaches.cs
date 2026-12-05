using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;

namespace GrifballWebApp.Infrastructure.Test;

/// <summary>Real HybridCaches for the services that cache through one.</summary>
public static class HybridCaches
{
    /// <summary>One that keeps nothing: every ask computes, as a test that changes the data between asks needs.</summary>
    public static HybridCache Uncached() => Create(new HybridCacheEntryOptions
    {
        Flags = HybridCacheEntryFlags.DisableLocalCache | HybridCacheEntryFlags.DisableDistributedCache,
    });

    /// <summary>One in this process's memory, as a host with no Redis has.</summary>
    public static HybridCache InMemory() => Create(null);

    private static HybridCache Create(HybridCacheEntryOptions? defaults)
    {
        var services = new ServiceCollection();
        services.AddHybridCache(options => options.DefaultEntryOptions = defaults);
        return services.BuildServiceProvider().GetRequiredService<HybridCache>();
    }
}
