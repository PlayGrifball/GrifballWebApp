using GrifballWebApp.Application.Jobs;

namespace GrifballWebApp.Application.MatchDetails;

/// <summary>Where a match's Blender file is: queued, being made, or idle; and whether there is one to download.</summary>
public sealed class MatchBlendDto
{
    public OnDemandJobState State { get; init; }
    /// <summary>While it is made: how far it got (0 to 100) and what is being done.</summary>
    public int? Progress { get; init; }
    public string? ProgressMessage { get; init; }
    /// <summary>A file is there to download (it is kept for some days).</summary>
    public bool Ready { get; init; }
    /// <summary>When the last one was made, or could not be.</summary>
    public DateTime? FinishedAt { get; init; }
    /// <summary>Why the last one could not be made.</summary>
    public string? Error { get; init; }
}

/// <summary>A match's Blender file, or a part of it, being read from the render service: let go of once it is sent.</summary>
/// <param name="Content">What it holds.</param>
/// <param name="Length">How many bytes that is.</param>
/// <param name="Range">Which part of the whole it is, as a Content-Range header says it; null for the whole.</param>
public sealed record MatchBlendContent(CourtModelContent Content, long? Length, string? Range) : IAsyncDisposable
{
    /// <summary>The part asked for lies past the file's end (<see cref="Range"/> says how long the file is): there is nothing of it to send.</summary>
    public bool OutOfRange { get; init; }
    /// <summary>Names the file made, as an ETag header does: a download that broke off goes on only in the same one.</summary>
    public string? ETag { get; init; }

    public ValueTask DisposeAsync() => Content.DisposeAsync();
}

/// <summary>
/// Whole matches as Blender files, made by the render service from what the site has of them: the replay, the map, the
/// players' Spartans, the clips. Made in the background (Infrastructure's MatchBlendJob), as one takes some ten minutes.
/// </summary>
public interface IMatchBlends
{
    /// <summary>Queues making the match's file, unless that is queued or running already. Returns where it is; null for a match with no replay.</summary>
    Task<MatchBlendDto?> QueueAsync(Guid matchID, int? requestedByUserID, CancellationToken ct = default);

    /// <summary>Where the match's file is; null for a match with no replay.</summary>
    Task<MatchBlendDto?> StatusAsync(Guid matchID, CancellationToken ct = default);

    /// <summary>The match's file, or the part of it a Range header (<paramref name="range"/>) names; null when there is none (any more).</summary>
    /// <param name="matchID">The match.</param>
    /// <param name="range">The request's Range header; null or empty for the whole.</param>
    /// <param name="ifRange">Its If-Range header: the file the part is to be of (<see cref="MatchBlendContent.ETag"/>); the whole is given when it is another now.</param>
    /// <param name="ct">Stops the asking.</param>
    /// <exception cref="HttpRequestException">The render service, which keeps the file, does not answer.</exception>
    Task<MatchBlendContent?> OpenAsync(Guid matchID, string? range, string? ifRange, CancellationToken ct = default);
}
