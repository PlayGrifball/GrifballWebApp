using System.Collections.Concurrent;

namespace GrifballWebApp.Application.Spartan;

/// <summary>How far a render has got: how many of its pictures and models are made.</summary>
public sealed record SpartanProgressDto(int Done, int Total);

/// <summary>
/// The progress of the renders running now, which the render job writes and a profile reads. Kept in memory: the job runs
/// in the app itself, and a restart ends the renders it was following.
/// </summary>
public sealed class SpartanRenderProgress
{
    private readonly ConcurrentDictionary<int, SpartanProgressDto> _running = new();

    public void Report(int userId, int done, int total) => _running[userId] = new(done, total);

    public void Finished(int userId) => _running.TryRemove(userId, out _);

    public SpartanProgressDto? Of(int userId) => _running.GetValueOrDefault(userId);
}
