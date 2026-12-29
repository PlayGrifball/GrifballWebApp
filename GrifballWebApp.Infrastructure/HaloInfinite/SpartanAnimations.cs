using GrifballWebApp.Domain.Halo;
using Microsoft.Extensions.Logging;
using System.Net;

namespace GrifballWebApp.Infrastructure.HaloInfinite;

/// <summary>How the render service answered for a weapon class's clips.</summary>
public enum SpartanAnimationsOutcome
{
    /// <summary>It gave the file.</summary>
    File,
    /// <summary>The file asked about (by its ETag) is still its current one.</summary>
    NotModified,
    /// <summary>It is making the clips (it builds each class's file on demand: a 503): asked again shortly.</summary>
    NotReady,
    /// <summary>It answered, but with no usable file (an older render service without them, an empty or oversize file).</summary>
    Refused,
    /// <summary>It did not answer.</summary>
    Unreachable,
}

/// <summary>What the render service said: the file and its ETag, or how long it asks to wait, or why it gave none.</summary>
public sealed record SpartanAnimationsAnswer(SpartanAnimationsOutcome Outcome, byte[]? Bytes = null, string? ETag = null, TimeSpan? RetryAfter = null, string? Error = null);

/// <summary>
/// The render service's Spartan clips for the replay's theater view: one file (a GLB of animations alone) a weapon class,
/// the same for every Spartan. Only the clips job asks it (<see cref="SpartanClipsSource"/>); the site serves what the job
/// keeps in the database.
/// </summary>
public interface ISpartanAnimations
{
    /// <summary>The clips of a weapon class, or its ETag's "not modified" when <paramref name="ifNoneMatch"/> is still its
    /// current one.</summary>
    Task<SpartanAnimationsAnswer> FetchAsync(string weaponClass, string? ifNoneMatch, CancellationToken ct);
}

/// <summary>The clips from the render service's <c>GET /spartan-animations/{weaponClass}</c>, the first-person clips from its
/// <c>GET /first-person-animations/{weaponClass}</c> and the ball model from its <c>GET /objects/ball</c>.</summary>
public sealed class HttpSpartanAnimations(HttpClient http, ILogger<HttpSpartanAnimations> logger) : ISpartanAnimations
{
    /// <summary>The largest file kept.</summary>
    public const int MaxBytes = 16 * 1024 * 1024;

    public async Task<SpartanAnimationsAnswer> FetchAsync(string weaponClass, string? ifNoneMatch, CancellationToken ct)
    {
        // The address asked of the render service is one of these, never the caller's own words
        var address = weaponClass switch
        {
            "hammer" => "spartan-animations/hammer",
            "sword" => "spartan-animations/sword",
            "ball" => "spartan-animations/ball",
            SpartanClips.Shared => "spartan-animations/shared",
            "fp-hammer" => "first-person-animations/hammer",
            "fp-sword" => "first-person-animations/sword",
            "fp-ball" => "first-person-animations/ball",
            SpartanClips.BallModel => "objects/ball",
            SpartanClips.ThrusterModel => "objects/thruster",
            SpartanClips.Sounds => "objects/sounds",
            SpartanClips.Medals => "objects/medals",
            _ => null,
        };
        if (address is null)
            return new SpartanAnimationsAnswer(SpartanAnimationsOutcome.Refused, Error: $"there are no clips for '{weaponClass}'");
        try
        {
            using var limit = FilmChunkDownloader.Limit(http, ct);
            using var request = new HttpRequestMessage(HttpMethod.Get, address);
            if (ifNoneMatch is not null)
                request.Headers.TryAddWithoutValidation("If-None-Match", ifNoneMatch);
            using var response = await http.SendAsync(request, limit.Token);
            switch (response.StatusCode)
            {
                case HttpStatusCode.NotModified:
                    return new SpartanAnimationsAnswer(SpartanAnimationsOutcome.NotModified);
                case HttpStatusCode.ServiceUnavailable:
                    return new SpartanAnimationsAnswer(SpartanAnimationsOutcome.NotReady, RetryAfter: response.Headers.RetryAfter?.Delta);
            }
            if (!response.IsSuccessStatusCode)
                return Refused(weaponClass, $"the render service answered {(int)response.StatusCode}");
            var bytes = await response.Content.ReadAsByteArrayAsync(limit.Token);
            return bytes.Length is 0 or > MaxBytes
                ? Refused(weaponClass, $"the render service gave a file of {bytes.Length} bytes")
                : new SpartanAnimationsAnswer(SpartanAnimationsOutcome.File, bytes, response.Headers.ETag?.ToString());
        }
        catch (Exception e) when (e is HttpRequestException or IOException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            logger.LogWarning("The render service did not answer for the {WeaponClass} clips: {Error}", weaponClass, e.GetType().Name);
            return new SpartanAnimationsAnswer(SpartanAnimationsOutcome.Unreachable, Error: e.GetType().Name);
        }
    }

    private SpartanAnimationsAnswer Refused(string weaponClass, string why)
    {
        if (logger.IsEnabled(LogLevel.Information))
            logger.LogInformation("The render service gave no {WeaponClass} clips: {Why}", weaponClass, why);
        return new SpartanAnimationsAnswer(SpartanAnimationsOutcome.Refused, Error: why);
    }
}
