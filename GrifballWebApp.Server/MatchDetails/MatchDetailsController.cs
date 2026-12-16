using System.Globalization;
using System.IO.Compression;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using GrifballWebApp.Application.MatchDetails;
using GrifballWebApp.Domain.Halo;

namespace GrifballWebApp.Server.MatchDetails;

[ApiController]
public class MatchDetailsController : ControllerBase
{
    private readonly MatchDetailsService _matchDetails;
    private readonly MatchReplayService _replays;

    public MatchDetailsController(MatchDetailsService matchDetails, MatchReplayService replays)
    {
        _matchDetails = matchDetails;
        _replays = replays;
    }

    /// <summary>A Halo Infinite match by its Waypoint match ID, with every stat pulled for it; 404 for one not pulled.</summary>
    [AllowAnonymous]
    [HttpGet("matches/{matchID:guid}", Name = "GetMatchDetails")]
    [ProducesResponseType<MatchDetailsDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<MatchDetailsDto>> GetMatchDetails([FromRoute] Guid matchID, CancellationToken ct)
    {
        var details = await _matchDetails.GetAsync(matchID, ct);
        return details is null ? this.NotFoundProblem("That match has not been pulled") : details;
    }

    /// <summary>
    /// The replay decoded from the match's theater film: one JSON file the replay viewers draw from (who was where, and
    /// what happened; its fields are in the film-replay tool's README). 404 for a match without one. <c>v</c> names the
    /// decode it is of (the match's <c>replay.decodedAt</c>), so the file can be kept for good.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("matches/{matchID:guid}/replay", Name = "GetMatchReplay")]
    [ProducesResponseType<FileResult>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> GetMatchReplay([FromRoute] Guid matchID, [FromQuery] string? v, CancellationToken ct)
    {
        if (await _replays.GetAsync(matchID, ct) is not { } replay)
            return this.NotFoundProblem("That match has no replay");
        // Public data that changes only with a new decode: an address naming this decode is this file for good
        Response.Headers.CacheControl = IsDecodeOf(v, replay.DecodedAt) ? "public, max-age=31536000, immutable" : "public, max-age=300";
        Response.Headers.Vary = HeaderNames.AcceptEncoding;
        if (AcceptsStoredEncoding(Request.Headers.AcceptEncoding))
        {
            // As it is kept: nothing to compress again
            Response.Headers.ContentEncoding = MatchReplay.ContentEncoding;
            return File(replay.Content, "application/json");
        }
        return File(Decompress(replay.Content, replay.Length), "application/json");
    }

    /// <summary>
    /// The 3D model (a GLB) of the court a map's version is, for the replay's theater view: in meters, x the film's x,
    /// y up, z the film's y turned about. 404 for a map without one. A map's version never changes but its model can be
    /// made again (a newer render service), so it is kept for a day.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("maps/{mapAssetID:guid}/{mapVersionID:guid}/court-model", Name = "GetMapCourtModel")]
    [ProducesResponseType<FileResult>(StatusCodes.Status200OK, MapCourtModelFile.ContentType)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> GetMapCourtModel([FromRoute] Guid mapAssetID, [FromRoute] Guid mapVersionID, CancellationToken ct)
    {
        if (await _replays.CourtModelAsync(mapAssetID, mapVersionID, ct) is not { } model)
            return this.NotFoundProblem("That map has no court model");
        Response.Headers.CacheControl = "public, max-age=86400";
        return File(model, MapCourtModelFile.ContentType);
    }

    /// <summary>Whether <paramref name="version"/> is the time of this decode, as the match's details give it.</summary>
    internal static bool IsDecodeOf(string? version, DateTime decodedAt)
        => DateTime.TryParse(version, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var named)
            && named == DateTime.SpecifyKind(decodedAt, DateTimeKind.Utc);

    /// <summary>Whether a client that sent <paramref name="acceptEncoding"/> reads the encoding replays are kept in.</summary>
    internal static bool AcceptsStoredEncoding(IEnumerable<string?> acceptEncoding)
        => StringWithQualityHeaderValue.TryParseList([.. acceptEncoding.Where(v => v is not null).Select(v => v!)], out var accepted)
            && accepted.Any(e => e.Value.Equals(MatchReplay.ContentEncoding, StringComparison.OrdinalIgnoreCase) && e.Quality is null or > 0);

    internal static byte[] Decompress(byte[] content, int length)
    {
        using var output = new MemoryStream(length);
        using (var brotli = new BrotliStream(new MemoryStream(content), CompressionMode.Decompress))
            brotli.CopyTo(output);
        return output.ToArray();
    }
}
