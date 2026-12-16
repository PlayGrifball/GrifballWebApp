using System.Text.Json.Serialization;
using GrifballWebApp.Application.Spartan;
using GrifballWebApp.Server.Mcp;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GrifballWebApp.Server.Spartan;

/// <summary>
/// The sysadmin's hand on the Spartan renders: putting the finished ones back in the line when what a render makes has
/// changed (<see cref="SpartanService.RequeueRenders"/>), so the render job makes them anew in the background.
/// </summary>
[ApiController]
[Authorize(Roles = "Sysadmin")]
[AllowAccessToken]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
public class SpartanRendersController : ControllerBase
{
    private readonly SpartanService _spartans;

    public SpartanRendersController(SpartanService spartans)
    {
        _spartans = spartans;
    }

    /// <summary>
    /// Puts every finished render without the file <c>missingFile</c> (every finished render when it is left out) back in the
    /// line, to be made anew behind what people ask for. Sysadmins only.
    /// </summary>
    [HttpPost("spartan/requeue", Name = "RequeueSpartans")]
    [ProducesResponseType<SpartanRequeueResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<ActionResult<SpartanRequeueResponse>> Requeue([FromBody] SpartanRequeueRequest request, CancellationToken ct)
        => await _spartans.RequeueRenders(request.MissingFile, ct) switch
        {
            { Problem: { } problem } => this.BadRequestProblem(problem),
            var result => new SpartanRequeueResponse(result.Queued),
        };
}

/// <summary>Which finished renders to requeue: those without this file (one of <see cref="SpartanService.FileNames"/>), or all of them when it is null.</summary>
public record SpartanRequeueRequest([property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? MissingFile = null);

/// <summary>How many renders were put back in the line.</summary>
public record SpartanRequeueResponse([property: JsonRequired] int Queued);
