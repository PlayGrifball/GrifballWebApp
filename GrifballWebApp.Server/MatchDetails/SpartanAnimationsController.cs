using GrifballWebApp.Infrastructure.HaloInfinite;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace GrifballWebApp.Server.MatchDetails;

[ApiController]
public class SpartanAnimationsController(ISpartanAnimations animations) : ControllerBase
{
    /// <summary>
    /// The game's own Spartan clips for a weapon class (<c>hammer</c>, <c>sword</c> or <c>ball</c>): a GLB of animations
    /// alone, the same for every Spartan, which the replay's theater view plays on the players' models. 404 for another
    /// class; 503 while the render service has none to give (asked again shortly). The file carries an ETag (a browser
    /// that has it is told so, and keeps its copy) and is kept only a few minutes without asking, so a new set of clips
    /// reaches every viewer soon after the render service makes it.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("spartan-animations/{weaponClass}", Name = "GetSpartanAnimations")]
    [ProducesResponseType<FileResult>(StatusCodes.Status200OK, "model/gltf-binary")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    public async Task<IActionResult> GetSpartanAnimations([FromRoute] string weaponClass, CancellationToken ct)
    {
        if (!HttpSpartanAnimations.WeaponClasses.Contains(weaponClass))
            return this.NotFoundProblem("There are no clips for that weapon class");
        if (await animations.GetAsync(weaponClass, ct) is not { } file)
        {
            Response.Headers.RetryAfter = "30";
            return this.Refusal(StatusCodes.Status503ServiceUnavailable, "The clips are not ready yet");
        }
        Response.Headers.CacheControl = "public, max-age=300";
        return File(file.Bytes, "model/gltf-binary", lastModified: null, entityTag: new EntityTagHeaderValue($"\"{file.Version}\""));
    }
}
