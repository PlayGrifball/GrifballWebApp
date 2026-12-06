using GrifballWebApp.Application.Spartan;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PlayGrifball.InfiniteSpartanRender.Client;

namespace GrifballWebApp.Infrastructure.Spartan;

/// <summary>
/// The render service's catalog, kept for <see cref="Lifetime"/> so a profile edit does not ask it every time, and asked
/// once however many want it at the same time. A service that's down isn't kept: the next ask tries again.
/// </summary>
public sealed class SpartanCatalogSource(InfiniteSpartanRenderClient client, HybridCache cache, ILogger<SpartanCatalogSource> logger)
    : ISpartanCatalogSource
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
    // Named for the catalog's shape: a catalog kept by an app that did not know the body options (the cache is shared through Redis
    // across a rolling deploy) would read back without them, and the render job would skip the renders asked for again for bodies
    private const string CacheKey = "spartan-render-catalog-bodies";
    private static readonly HybridCacheEntryOptions Entry = new() { Expiration = Lifetime, LocalCacheExpiration = Lifetime };

    public async Task<Application.Spartan.SpartanCatalog?> Get(CancellationToken ct = default)
    {
        try
        {
            return await cache.GetOrCreateAsync(CacheKey, client,
                static async (client, token) => Map(await client.GetCatalogAsync(token)), Entry, cancellationToken: ct);
        }
        catch (Exception e) when (e is HttpRequestException or SpartanRenderException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogWarning(e, "The Spartan render service's catalog could not be read");
            return null;
        }
    }

    internal static Application.Spartan.SpartanCatalog Map(PlayGrifball.InfiniteSpartanRender.Client.SpartanCatalog catalog) => new(
        [.. catalog.Cores.Select(c => new Application.Spartan.SpartanCatalogCore(c.Name,
            [.. c.Regions.Select(r => new Application.Spartan.SpartanCatalogRegion(r.Kind, r.Key, r.Region,
                [.. r.Pieces.Select(p => new Application.Spartan.SpartanCatalogPiece(p.Permutation, p.Name))]))],
            c.Body is { } b ? new Application.Spartan.SpartanCatalogBody([.. b.BodyTypes], [.. b.LeftArm], [.. b.RightArm], [.. b.LeftLeg], [.. b.RightLeg]) : null))],
        [.. catalog.Coatings],
        [.. catalog.PendingCores],
        [.. catalog.Visors],
        [.. (catalog.Weapons ?? []).Select(w => new Application.Spartan.SpartanCatalogWeapon(w.Name, w.CoreType, [.. w.Tags], [.. w.Coatings]))],
        [.. (catalog.Poses ?? []).Select(p => new Application.Spartan.SpartanCatalogPose(p.Name, p.Stance, p.Weapon))]);
}

public static class SpartanRenderServiceExtensions
{
    public const string BaseAddressKey = "SpartanRender:BaseAddress";

    /// <summary>The key the render service knows this app by (<c>Render:ApiKeys</c> there): its name shows on the service's traces and metrics. Unset: calls go unnamed.</summary>
    public const string ApiKeyKey = "SpartanRender:ApiKey";

    /// <summary>The render service's Service in the cluster it runs in; <c>SpartanRender:BaseAddress</c> overrides it.</summary>
#pragma warning disable S5332 // an in-cluster Service, which serves only HTTP
    public const string DefaultBaseAddress = "http://infinite-spartan-render.ekur-data.svc:8080/";
#pragma warning restore S5332

    public static IServiceCollection AddSpartanRender(this IServiceCollection services, Microsoft.Extensions.Configuration.IConfiguration configuration)
    {
        var address = configuration[BaseAddressKey];
        services.AddInfiniteSpartanRenderClient(o =>
        {
            o.BaseAddress = new Uri(string.IsNullOrWhiteSpace(address) ? DefaultBaseAddress : address.Trim());
            o.ApiKey = configuration[ApiKeyKey];
        });
        // The catalog's and the armor's HybridCache (the host's AddAppDistributedCache sets its limits, and Redis behind
        // it), and the health check's memory
        services.AddHybridCache();
        services.AddMemoryCache();
        services.AddScoped<ISpartanCatalogSource, SpartanCatalogSource>();
        return services;
    }
}
