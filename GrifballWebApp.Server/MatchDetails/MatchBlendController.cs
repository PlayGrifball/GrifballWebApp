using GrifballWebApp.Application.MatchDetails;
using GrifballWebApp.Infrastructure.Jobs;
using GrifballWebApp.Server.Mcp;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GrifballWebApp.Server.MatchDetails;

/// <summary>
/// A whole match as a Blender file (its map, everyone's Spartan moving as in the replay, the sounds, the light), for commissioners and
/// sysadmins: it is made on demand at the render service and takes some ten minutes, and the file is most of a gigabyte.
/// </summary>
[ApiController]
[Authorize(Roles = "Commissioner,Sysadmin")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, ProblemJson)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, ProblemJson)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, ProblemJson)]
public class MatchBlendController(IMatchBlends blends) : ControllerBase
{
    private const string ProblemJson = "application/problem+json";
    private const string NoReplay = "That match has no replay";

    /// <summary>Where the match's Blender file is: queued, being made, or idle, and whether there is one to download. Commissioners and sysadmins only.</summary>
    [AllowAccessToken]
    [HttpGet("matches/{matchID:guid}/blend", Name = "GetMatchBlend")]
    [ProducesResponseType<MatchBlendDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<MatchBlendDto>> Status([FromRoute] Guid matchID, CancellationToken ct)
        => await blends.StatusAsync(matchID, ct) is { } status ? status : this.NotFoundProblem(NoReplay);

    /// <summary>Queues making the match's Blender file (again, when there is one): a 202 with where it is. Commissioners and sysadmins only. A normal
    /// staff write (it only makes a file at the render service), so a token may call it too.</summary>
    [AllowAccessToken]
    [HttpPost("matches/{matchID:guid}/blend", Name = "MakeMatchBlend")]
    [ProducesResponseType<MatchBlendDto>(StatusCodes.Status202Accepted)]
    public async Task<ActionResult<MatchBlendDto>> Make([FromRoute] Guid matchID, CancellationToken ct)
        => await blends.QueueAsync(matchID, JobUser.IdOf(User), ct) is { } status ? Accepted(status) : this.NotFoundProblem(NoReplay);

    /// <summary>The match's Blender file, as the render service keeps it for some days; with a Range header, that part of it (a download that broke off
    /// goes on where it was). 404 when there is none (any more). Commissioners and sysadmins only.</summary>
    [AllowAccessToken]
    [HttpGet("matches/{matchID:guid}/blend/file", Name = "DownloadMatchBlend")]
    [ProducesResponseType<FileResult>(StatusCodes.Status200OK, "application/x-blender")]
    [ProducesResponseType<FileResult>(StatusCodes.Status206PartialContent, "application/x-blender")]
    public async Task<IActionResult> Download([FromRoute] Guid matchID, CancellationToken ct)
    {
        if (await blends.OpenAsync(matchID, Request.Headers.Range, ct) is not { } file)
            return this.NotFoundProblem("There is no Blender file of that match any more: make it again");
        Response.RegisterForDisposeAsync(file);
        Response.Headers.AcceptRanges = "bytes";
        Response.Headers.CacheControl = "private, no-store";
        Response.ContentLength = file.Length;
        if (file.Range is { } range)
        {
            Response.StatusCode = StatusCodes.Status206PartialContent;
            Response.Headers.ContentRange = range;
        }
        return File(file.Content.Content, "application/x-blender", $"Grif match {matchID.ToString()[..8]}.blend");
    }
}
