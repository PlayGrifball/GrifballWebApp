using GrifballWebApp.Application.CourtModels;
using GrifballWebApp.Server.Mcp;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GrifballWebApp.Server.CourtModels;

/// <summary>The courts' 3D models (the replay's theater view) and the order the film job renders them in, for
/// commissioners and sysadmins: the most-played map first, unless staff put another at the front.</summary>
[ApiController]
[Authorize(Roles = "Commissioner,Sysadmin")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
public class StaffCourtModelsController : ControllerBase
{
    private readonly CourtModelQueueService _queue;

    public StaffCourtModelsController(CourtModelQueueService queue)
    {
        _queue = queue;
    }

    /// <summary>Every map version replays were played on with where its court model stands, in the order the film job
    /// renders them. Commissioners and sysadmins only.</summary>
    [AllowAccessToken]
    [HttpGet("court-models", Name = "GetCourtModelQueue")]
    [ProducesResponseType<List<CourtModelQueueItemDto>>(StatusCodes.Status200OK)]
    public Task<List<CourtModelQueueItemDto>> List(CancellationToken ct) => _queue.ListAsync(ct);

    /// <summary>Puts a map version at the very front of the queue, ahead of the ones asked for before. 404 when no replay
    /// was played on it, 409 when it is being rendered or already finished. Commissioners and sysadmins only. A normal
    /// staff write (it only orders the film job's own work), so a token may call it too.</summary>
    [AllowAccessToken]
    [HttpPost("court-models/{mapAssetID:guid}/{mapVersionID:guid}/render-next", Name = "RenderCourtModelNext")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> RenderNext([FromRoute] Guid mapAssetID, [FromRoute] Guid mapVersionID, CancellationToken ct)
    {
        await _queue.RenderNextAsync(mapAssetID, mapVersionID, again: false, ct);
        return NoContent();
    }

    /// <summary>Has a finished court model made once more, at the very front of the queue; the one it has is served until
    /// the new one is done. 404 when no replay was played on the map version, 409 when its model is not finished.
    /// Commissioners and sysadmins only. A normal staff write, so a token may call it too.</summary>
    [AllowAccessToken]
    [HttpPost("court-models/{mapAssetID:guid}/{mapVersionID:guid}/render-again", Name = "RenderCourtModelAgain")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> RenderAgain([FromRoute] Guid mapAssetID, [FromRoute] Guid mapVersionID, CancellationToken ct)
    {
        await _queue.RenderNextAsync(mapAssetID, mapVersionID, again: true, ct);
        return NoContent();
    }

    /// <summary>Takes back the staff's ask for a map version: it waits its own turn again (a finished one is not made
    /// again). Nothing to do when it was not asked for. Commissioners and sysadmins only. A normal staff write, so a
    /// token may call it too.</summary>
    [AllowAccessToken]
    [HttpPost("court-models/{mapAssetID:guid}/{mapVersionID:guid}/render-next/cancel", Name = "CancelCourtModelRenderNext")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> CancelRenderNext([FromRoute] Guid mapAssetID, [FromRoute] Guid mapVersionID, CancellationToken ct)
    {
        await _queue.CancelAsync(mapAssetID, mapVersionID, ct);
        return NoContent();
    }
}
