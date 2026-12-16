using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace GrifballWebApp.Infrastructure.HaloInfinite;

/// <summary>
/// The game's own Spartan clips for the replay's theater view: one file (a GLB of animations alone) a weapon class,
/// the same for every Spartan, made by the render service.
/// </summary>
public interface ISpartanAnimations
{
    /// <summary>The clips of a weapon class; null when the render service has none to give now (it is making them, is
    /// an older one without them, or does not answer).</summary>
    Task<byte[]?> GetAsync(string weaponClass, CancellationToken ct);
}

/// <summary>The clips from the render service's <c>GET /spartan-animations/{weaponClass}</c>, kept in memory once had.</summary>
public sealed class HttpSpartanAnimations(HttpClient http, IMemoryCache cache, ILogger<HttpSpartanAnimations> logger) : ISpartanAnimations
{
    /// <summary>The weapon classes the render service has clips for.</summary>
    public static readonly IReadOnlySet<string> WeaponClasses = new HashSet<string>(StringComparer.Ordinal) { "hammer", "sword", "ball" };

    /// <summary>The largest file kept.</summary>
    public const int MaxBytes = 16 * 1024 * 1024;

    /// <summary>How long a file is kept before the render service is asked again (a newer one may make it anew).</summary>
    public static readonly TimeSpan KeptFor = TimeSpan.FromHours(12);

    public async Task<byte[]?> GetAsync(string weaponClass, CancellationToken ct)
    {
        // The address asked of the render service is one of these, never the caller's own words
        var address = weaponClass switch
        {
            "hammer" => "spartan-animations/hammer",
            "sword" => "spartan-animations/sword",
            "ball" => "spartan-animations/ball",
            _ => null,
        };
        if (address is null)
            return null;
        var key = address;
        if (cache.TryGetValue(key, out byte[]? kept) && kept is not null)
            return kept;
        try
        {
            using var limit = FilmChunkDownloader.Limit(http, ct);
            using var response = await http.GetAsync(address, limit.Token);
            if (!response.IsSuccessStatusCode)
            {
                if (logger.IsEnabled(LogLevel.Information))
                    logger.LogInformation("The render service gave no {WeaponClass} clips: {Status}", weaponClass, (int)response.StatusCode);
                return null;
            }
            var bytes = await response.Content.ReadAsByteArrayAsync(limit.Token);
            if (bytes.Length is 0 or > MaxBytes)
                return null;
            cache.Set(key, bytes, KeptFor);
            return bytes;
        }
        catch (Exception e) when (e is HttpRequestException or IOException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            logger.LogWarning("The render service did not answer for the {WeaponClass} clips: {Error}", weaponClass, e.GetType().Name);
            return null;
        }
    }
}
