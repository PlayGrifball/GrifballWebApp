using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using System.Collections.Frozen;
using System.Security.Cryptography;

namespace GrifballWebApp.Infrastructure.HaloInfinite;

/// <summary>A weapon class's clips: the file, and a name for its contents that changes when they do.</summary>
public sealed record SpartanAnimationFile(byte[] Bytes, string Version);

/// <summary>
/// The game's own Spartan clips for the replay's theater view: one file (a GLB of animations alone) a weapon class,
/// the same for every Spartan, made by the render service.
/// </summary>
public interface ISpartanAnimations
{
    /// <summary>The clips of a weapon class; null when the render service has none to give now (it is making them, is
    /// an older one without them, or does not answer) and none were had before.</summary>
    Task<SpartanAnimationFile?> GetAsync(string weaponClass, CancellationToken ct);
}

/// <summary>
/// The clips from the render service's <c>GET /spartan-animations/{weaponClass}</c>, kept in memory once had. A kept
/// file is asked for again after <see cref="KeptFor"/> and served meanwhile, and still served when the render service
/// then has none to give. "None to give" is itself kept for <see cref="NoneFor"/>, and a class is fetched by one
/// asker at a time, so the endpoint's visitors cannot each start a download.
/// </summary>
public sealed class HttpSpartanAnimations(HttpClient http, IMemoryCache cache, ILogger<HttpSpartanAnimations> logger, TimeProvider? time = null) : ISpartanAnimations
{
    /// <summary>The weapon classes the render service has clips for.</summary>
    public static readonly IReadOnlySet<string> WeaponClasses = new HashSet<string>(StringComparer.Ordinal) { "hammer", "sword", "ball" };

    /// <summary>The largest file kept.</summary>
    public const int MaxBytes = 16 * 1024 * 1024;

    /// <summary>How long a file is served before the render service is asked again (a newer one may make it anew).</summary>
    public static readonly TimeSpan KeptFor = TimeSpan.FromHours(1);

    /// <summary>How long the render service is left alone after it had none to give.</summary>
    public static readonly TimeSpan NoneFor = TimeSpan.FromSeconds(30);

    /// <summary>One fetch a weapon class at a time, across every instance (each request makes its own).</summary>
    private static readonly FrozenDictionary<string, SemaphoreSlim> Gates = WeaponClasses.ToFrozenDictionary(c => c, _ => new SemaphoreSlim(1, 1), StringComparer.Ordinal);

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    private sealed record Kept(SpartanAnimationFile File, DateTimeOffset FreshUntil);

    public async Task<SpartanAnimationFile?> GetAsync(string weaponClass, CancellationToken ct)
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
        if (Settled(address, out var file))
            return file;
        var gate = Gates[weaponClass];
        await gate.WaitAsync(ct);
        try
        {
            // Whoever held the gate may have fetched it, or found there is none
            if (Settled(address, out file))
                return file;
            var now = _time.GetUtcNow();
            if (await FetchAsync(weaponClass, address, ct) is not { } bytes)
            {
                cache.Set(NoneKey(address), now + NoneFor, NoneFor);
                // The copy had before, when there is one: old clips beat none
                return file;
            }
            var fresh = new SpartanAnimationFile(bytes, Convert.ToHexStringLower(SHA256.HashData(bytes))[..32]);
            cache.Set(address, new Kept(fresh, now + KeptFor));
            return fresh;
        }
        finally
        {
            gate.Release();
        }
    }

    private static string NoneKey(string address) => address + ":none";

    /// <summary>
    /// Whether there is an answer without asking the render service: a file still fresh, or (it had none to give a
    /// moment ago) the old file or nothing. <paramref name="file"/> is the kept file either way, however old.
    /// </summary>
    private bool Settled(string address, out SpartanAnimationFile? file)
    {
        var now = _time.GetUtcNow();
        var kept = cache.Get<Kept>(address);
        file = kept?.File;
        return kept?.FreshUntil > now || cache.Get<DateTimeOffset?>(NoneKey(address)) > now;
    }

    /// <summary>The file from the render service; null (logged) when it has none to give or does not answer.</summary>
    private async Task<byte[]?> FetchAsync(string weaponClass, string address, CancellationToken ct)
    {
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
            return bytes.Length is 0 or > MaxBytes ? null : bytes;
        }
        catch (Exception e) when (e is HttpRequestException or IOException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            logger.LogWarning("The render service did not answer for the {WeaponClass} clips: {Error}", weaponClass, e.GetType().Name);
            return null;
        }
    }
}
