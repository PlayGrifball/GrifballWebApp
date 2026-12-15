using GrifballWebApp.Application.Database;
using GrifballWebApp.Domain.Halo;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.MatchDetails;

/// <summary>A match's replay file as it is kept: compressed (<see cref="MatchReplay.ContentEncoding"/>), with its size
/// before compression and when it was decoded (its version: a later decode is another file).</summary>
public sealed record MatchReplayFile(byte[] Content, int Length, DateTime DecodedAt);

/// <summary>The replays decoded from matches' theater films (docs/replays.md), for the match page's viewers.</summary>
public class MatchReplayService
{
    private readonly IApplicationDbContext _context;

    public MatchReplayService(IApplicationDbContext context)
    {
        _context = context;
    }

    /// <summary>The replay of the match; null for a match without one (no film, or one not decoded).</summary>
    public async Task<MatchReplayFile?> GetAsync(Guid matchID, CancellationToken ct = default)
    {
        var replay = await _context.MatchFilms
            .Where(f => f.MatchID == matchID && f.Replay != null && f.DecodedAt != null)
            .Select(f => new { f.Replay!.Content, f.Replay.Length, DecodedAt = f.DecodedAt!.Value })
            .FirstOrDefaultAsync(ct);
        return replay is null ? null : new MatchReplayFile(replay.Content, replay.Length, replay.DecodedAt);
    }

    /// <summary>What the match page says of the match's replay; null for a match without one.</summary>
    public async Task<MatchDetailsReplayDto?> DescribeAsync(Guid matchID, CancellationToken ct = default)
    {
        var replay = await _context.MatchFilms
            .Where(f => f.MatchID == matchID && f.Replay != null && f.DecodedAt != null)
            .Select(f => new { f.Replay!.Format, DecodedAt = f.DecodedAt!.Value })
            .FirstOrDefaultAsync(ct);
        return replay is null ? null : new MatchDetailsReplayDto { Format = replay.Format, DecodedAt = replay.DecodedAt };
    }
}
