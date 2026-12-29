using GrifballWebApp.Application.MatchDetails;
using GrifballWebApp.Domain.Halo;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace GrifballWebApp.Server.MatchDetails;

[ApiController]
public class SpartanAnimationsController(ISpartanClipFiles clips, ISpartanClipsNudge nudge) : ControllerBase
{
    /// <summary>
    /// The game's own Spartan clips for a weapon class (<c>hammer</c>, <c>sword</c> or <c>ball</c>): a GLB of animations
    /// alone, the same for every Spartan, which the replay's theater view plays on the players' models. Served from the
    /// database, where the clips job keeps what the render service made, so it answers while the render service is down or
    /// building. 404 for another class; 503 only while none has ever been kept (a new environment's first visit: the job
    /// is asked to run now, and the caller to ask again shortly). The file carries an ETag (a browser that has it is told
    /// so, and keeps its copy) and is kept only a few minutes without asking, so a newer set of clips reaches every viewer
    /// soon after the job keeps it.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("spartan-animations/{weaponClass}", Name = "GetSpartanAnimations")]
    [ProducesResponseType<FileResult>(StatusCodes.Status200OK, SpartanClipsFile.ContentType)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    public async Task<IActionResult> GetSpartanAnimations([FromRoute] string weaponClass, CancellationToken ct)
    {
        // The clips every Spartan shares are one more such file, asked for in a class's place
        if (weaponClass != SpartanClips.Shared && !SpartanClips.WeaponClasses.Contains(weaponClass))
            return this.NotFoundProblem("There are no clips for that weapon class");
        return await ServeAsync(weaponClass, ct);
    }

    /// <summary>
    /// The game's own first-person clips for a weapon class (<c>hammer</c>, <c>sword</c> or <c>ball</c>): a GLB of animations alone
    /// on the first-person skeleton (the eye is its bone <c>b_camera_control</c>), the same for every player, which the replay's
    /// theater view plays on the watched player's own first-person arms (their render's <c>fp-arms</c>). Kept and served as
    /// the third-person clips are: from the database, with an ETag, answering while the render service is down; 404 for another
    /// class; 503 only while none has ever been kept.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("first-person-animations/{weaponClass}", Name = "GetFirstPersonAnimations")]
    [ProducesResponseType<FileResult>(StatusCodes.Status200OK, SpartanClipsFile.ContentType)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    public async Task<IActionResult> GetFirstPersonAnimations([FromRoute] string weaponClass, CancellationToken ct)
    {
        if (!SpartanClips.WeaponClasses.Contains(weaponClass))
            return this.NotFoundProblem("There are no first-person clips for that weapon class");
        return await ServeAsync(SpartanClips.FirstPersonKey(weaponClass), ct);
    }

    /// <summary>
    /// The game's own ball model (a GLB: the scene's node <c>ball</c>, about 0.30 m across), which the replay's theater view
    /// draws as the ball. Kept and served as the clips are: from the database, with an ETag, answering while the render
    /// service is down; 503 only while none has ever been kept.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("objects/ball", Name = "GetBallModel")]
    [ProducesResponseType<FileResult>(StatusCodes.Status200OK, SpartanClipsFile.ContentType)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    public Task<IActionResult> GetBallModel(CancellationToken ct) => ServeAsync(SpartanClips.BallModel, ct);

    /// <summary>
    /// The game's own Thruster (a GLB: the scene's node <c>thruster</c>), the armor ability the replay's theater view hangs on
    /// the Spartans of a match that is played with it. Kept and served as the ball model is; 503 only while none has ever been kept.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("objects/thruster", Name = "GetThrusterModel")]
    [ProducesResponseType<FileResult>(StatusCodes.Status200OK, SpartanClipsFile.ContentType)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    public Task<IActionResult> GetThrusterModel(CancellationToken ct) => ServeAsync(SpartanClips.ThrusterModel, ct);

    /// <summary>
    /// The game's own sounds of the hammer and the sword (a GLB with no scene: one MP3 of every recording, and in <c>extras.sounds</c>
    /// where each is in it), which the replay's theater view plays once the visitor turns its sound on. Kept and served as the ball
    /// model is; 503 only while none has ever been kept.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("objects/sounds", Name = "GetReplaySounds")]
    [ProducesResponseType<FileResult>(StatusCodes.Status200OK, SpartanClipsFile.ContentType)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    public Task<IActionResult> GetReplaySounds(CancellationToken ct) => ServeAsync(SpartanClips.Sounds, ct);

    /// <summary>
    /// The game's own pictures of its medals (a GLB with no scene: one WebP of all of them, and in <c>extras.medals</c> each one's name and
    /// place in it), which a replay shows over the picture as the watched player earns them. Kept and served as the ball model is; 503
    /// only while none has ever been kept.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("objects/medals", Name = "GetReplayMedals")]
    [ProducesResponseType<FileResult>(StatusCodes.Status200OK, SpartanClipsFile.ContentType)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    public Task<IActionResult> GetReplayMedals(CancellationToken ct) => ServeAsync(SpartanClips.Medals, ct);

    private async Task<IActionResult> ServeAsync(string weaponClass, CancellationToken ct)
    {
        if (await clips.VersionAsync(weaponClass, ct) is not { } version)
            return await NotReadyAsync(ct);
        var tag = new EntityTagHeaderValue($"\"{version}\"");
        Response.Headers.CacheControl = "public, max-age=300";
        if (Request.GetTypedHeaders().IfNoneMatch.Any(had => had.Compare(tag, useStrongComparison: false)))
        {
            // The browser has this very file: told so before any of it is read
            Response.Headers.ETag = tag.ToString();
            return StatusCode(StatusCodes.Status304NotModified);
        }
        if (await clips.OpenAsync(weaponClass, ct) is not { } file)
            return await NotReadyAsync(ct);
        // Sent as it is read from the database, and let go of once the response is done
        Response.RegisterForDisposeAsync(file);
        return File(file.Content, SpartanClipsFile.ContentType, lastModified: null, entityTag: tag);
    }

    /// <summary>No clips are kept (yet): the clips job is asked to run now, and the caller to come back.</summary>
    private async Task<IActionResult> NotReadyAsync(CancellationToken ct)
    {
        await nudge.NudgeAsync(ct);
        Response.Headers.Remove(HeaderNames.CacheControl);
        Response.Headers.RetryAfter = "30";
        return this.Refusal(StatusCodes.Status503ServiceUnavailable, "The file is not ready yet");
    }
}
