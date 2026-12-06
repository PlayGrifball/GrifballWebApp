using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using GrifballWebApp.Application.Identity;
using GrifballWebApp.Application.Jobs;
using GrifballWebApp.Application.XboxAccounts;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Infrastructure.Jobs;

namespace GrifballWebApp.Server.XboxAccounts;

[ApiController]
public class XboxAccountsController : ControllerBase
{
    private const string ProblemJson = "application/problem+json";

    private readonly XboxAccountService _accounts;

    public XboxAccountsController(XboxAccountService accounts)
    {
        _accounts = accounts;
    }

    /// <summary>An Xbox account and a page of the Halo games the site saved that it played in, newest first; 404 for an account the site doesn't know.</summary>
    [AllowAnonymous]
    [HttpGet("xbox-accounts/{xboxUserID:long}", Name = "GetXboxAccount")]
    [ProducesResponseType<XboxAccountDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, ProblemJson)]
    public async Task<ActionResult<XboxAccountDto>> GetXboxAccount([FromRoute] long xboxUserID, CancellationToken ct, [FromQuery] int page = 1)
    {
        var account = await _accounts.GetAsync(xboxUserID, page, ct);
        return account is null ? this.NotFoundProblem("The site has no such Xbox account") : account;
    }

    /// <summary>Where the pull of the account's recent games is: queued, running with its progress, or idle with its last run.</summary>
    [AllowAnonymous]
    [HttpGet("xbox-accounts/{xboxUserID:long}/pull", Name = "GetXboxAccountPullStatus")]
    [ProducesResponseType<OnDemandJobStatusDto>(StatusCodes.Status200OK)]
    public Task<OnDemandJobStatusDto> GetXboxAccountPullStatus([FromRoute] long xboxUserID, [FromServices] IXboxAccountPulls pulls, CancellationToken ct)
        => pulls.Status(xboxUserID, ct);

    /// <summary>Queues a pull of the account's recent games from Halo Infinite: a 202 with where it is.</summary>
    // Any player may ask, as staff may (as for a season match's pull): one pull per account is queued or running at a time
    [Authorize(Roles = SiteRoles.Pullers)]
    [HttpPost("xbox-accounts/{xboxUserID:long}/pull", Name = "PullXboxAccount")]
    [ProducesResponseType<OnDemandJobStatusDto>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, ProblemJson)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, ProblemJson)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, ProblemJson)]
    public async Task<ActionResult<OnDemandJobStatusDto>> PullXboxAccount([FromRoute] long xboxUserID, [FromServices] IXboxAccountPulls pulls, CancellationToken ct)
    {
        if (!await _accounts.Exists(xboxUserID, ct))
            return this.NotFoundProblem("The site has no such Xbox account");
        return Accepted(await pulls.Queue(xboxUserID, JobUser.IdOf(User), ct));
    }

    /// <summary>The account's gamer picture, as the site stored it; 404 when none is stored yet.</summary>
    [ProducesResponseType<FileResult>(StatusCodes.Status200OK, "image/png", "image/jpeg", "image/webp")]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [AllowAnonymous]
    [HttpGet("xbox-accounts/{xboxUserID:long}/gamer-picture", Name = "GetXboxAccountGamerPicture")]
    public Task<IActionResult> GetGamerPicture([FromRoute] long xboxUserID, [FromServices] XboxImageService images, CancellationToken ct)
        => Image(images, xboxUserID, XboxUserImageKind.GamerPicture, ct);

    /// <summary>The account's Halo Infinite emblem, as the site stored it; 404 when none is stored yet.</summary>
    [ProducesResponseType<FileResult>(StatusCodes.Status200OK, "image/png", "image/jpeg", "image/webp")]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [AllowAnonymous]
    [HttpGet("xbox-accounts/{xboxUserID:long}/halo-emblem", Name = "GetXboxAccountHaloEmblem")]
    public Task<IActionResult> GetHaloEmblem([FromRoute] long xboxUserID, [FromServices] XboxImageService images, CancellationToken ct)
        => Image(images, xboxUserID, XboxUserImageKind.HaloEmblem, ct);

    /// <summary>The gamer picture of the Xbox account a site user is tied to, as the site stored it; 404 when the user has no account or none is stored yet.</summary>
    [ProducesResponseType<FileResult>(StatusCodes.Status200OK, "image/png", "image/jpeg", "image/webp")]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [AllowAnonymous]
    [HttpGet("users/{userID:int}/gamer-picture", Name = "GetUserGamerPicture")]
    public Task<IActionResult> GetUserGamerPicture([FromRoute] int userID, [FromServices] XboxImageService images, CancellationToken ct)
        => ImageOfUser(images, userID, XboxUserImageKind.GamerPicture, ct);

    /// <summary>The Halo Infinite emblem of the Xbox account a site user is tied to, as the site stored it; 404 when the user has no account or none is stored yet.</summary>
    [ProducesResponseType<FileResult>(StatusCodes.Status200OK, "image/png", "image/jpeg", "image/webp")]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [AllowAnonymous]
    [HttpGet("users/{userID:int}/halo-emblem", Name = "GetUserHaloEmblem")]
    public Task<IActionResult> GetUserHaloEmblem([FromRoute] int userID, [FromServices] XboxImageService images, CancellationToken ct)
        => ImageOfUser(images, userID, XboxUserImageKind.HaloEmblem, ct);

    /// <summary>The picture that stands for the account: its user's Spartan headshot (unless they chose another image), else the emblem, then the gamer picture; 404 when none is stored.</summary>
    [ProducesResponseType<FileResult>(StatusCodes.Status200OK, "image/png", "image/jpeg", "image/webp")]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [AllowAnonymous]
    [HttpGet("xbox-accounts/{xboxUserID:long}/profile-picture", Name = "GetXboxAccountProfilePicture")]
    public async Task<IActionResult> GetProfilePicture([FromRoute] long xboxUserID, [FromServices] XboxImageService images, CancellationToken ct)
        => await images.GetUserAndChoiceOfXboxAsync(xboxUserID, ct) is var (userID, choice)
            ? await ShownImage(images, userID, xboxUserID, choice, ct)
            : await ShownImage(images, xboxUserID, ProfilePictureChoice.Emblem, ct);

    /// <summary>The picture that stands for a site user: their Spartan headshot (unless they chose another image), else the emblem, then the gamer picture; 404 when none is stored or the user has no account.</summary>
    [ProducesResponseType<FileResult>(StatusCodes.Status200OK, "image/png", "image/jpeg", "image/webp")]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [AllowAnonymous]
    [HttpGet("users/{userID:int}/profile-picture", Name = "GetUserProfilePicture")]
    public async Task<IActionResult> GetUserProfilePicture([FromRoute] int userID, [FromServices] XboxImageService images, CancellationToken ct)
        => await images.GetAccountAndChoiceOfAsync(userID, ct) is var (xboxUserID, choice)
            ? await ShownImage(images, userID, xboxUserID, choice, ct)
            : await SpartanPictureWithNoAccount(images, userID, ct) is { } spartan ? spartan : NotFoundBriefly();

    // With no Xbox account there is only the Spartan: the one they chose, or its headshot
    private async Task<IActionResult?> SpartanPictureWithNoAccount(XboxImageService images, int userID, CancellationToken ct)
        => await SpartanPicture(images, userID, await images.GetChoiceOfAsync(userID, ct) is { } choice
            && choice is ProfilePictureChoice.NeutralBody or ProfilePictureChoice.StanceBody ? choice : ProfilePictureChoice.Spartan, ct);

    /// <summary>The headshot of the Spartan rendered for a site user (the neutral stance, the helmet framed); 404 until one is rendered.</summary>
    [ProducesResponseType<FileResult>(StatusCodes.Status200OK, "image/png")]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [AllowAnonymous]
    [HttpGet("users/{userID:int}/spartan-headshot", Name = "GetUserSpartanHeadshot")]
    public async Task<IActionResult> GetUserSpartanHeadshot([FromRoute] int userID, [FromServices] XboxImageService images, CancellationToken ct)
        => await SpartanHeadshot(images, userID, ct) is { } headshot ? headshot : NotFoundBriefly();

    // The choice can change, so the answer is not kept for a day even for an account
    private async Task<IActionResult> ShownImage(XboxImageService images, int userID, long xboxUserID, ProfilePictureChoice choice, CancellationToken ct)
        => await SpartanPicture(images, userID, choice, ct) is { } spartan
            ? spartan
            : await ShownImage(images, xboxUserID, choice, ct);

    private async Task<IActionResult?> SpartanPicture(XboxImageService images, int userID, ProfilePictureChoice choice, CancellationToken ct)
    {
        if (choice == ProfilePictureChoice.Spartan)
            return await SpartanHeadshot(images, userID, ct);
        if (await images.GetSpartanPictureAsync(userID, choice, ct) is not var (name, renderedAt))
            return null;
        // Named in the version: a user who changes between two files of one render gets the other, not "not modified"
        return await Validated(renderedAt, () => images.GetSpartanFileAsync(userID, name, ct), UserImageMaxAge, name);
    }

    private async Task<IActionResult> ShownImage(XboxImageService images, long xboxUserID, ProfilePictureChoice choice, CancellationToken ct)
        => await images.GetShownKindAsync(xboxUserID, choice, ct) is { } kind ? await Image(images, xboxUserID, kind, ct, UserImageMaxAge) : NotFoundBriefly();

    private async Task<IActionResult?> SpartanHeadshot(XboxImageService images, int userID, CancellationToken ct)
        => await images.GetSpartanHeadshotVersionAsync(userID, ct) is { } version
            ? await Validated(version, () => images.GetSpartanHeadshotAsync(userID, ct), UserImageMaxAge)
            : null;

    private async Task<IActionResult> ImageOfUser(XboxImageService images, int userID, XboxUserImageKind kind, CancellationToken ct)
        => await images.GetXboxUserIdOfAsync(userID, ct) is { } xboxUserID ? await Image(images, xboxUserID, kind, ct, UserImageMaxAge) : NotFoundBriefly();

    // A user can be tied to another Xbox account (a re-tie, a merge), so their URL is not kept for a day like an account's
    private const int UserImageMaxAge = 300;
    private const int AccountImageMaxAge = 86400;

    // A roster asks for every player's picture; remember for a few minutes that most have none
    private NotFoundResult NotFoundBriefly()
    {
        Response.Headers.CacheControl = "public, max-age=300";
        return NotFound();
    }

    private static Microsoft.Net.Http.Headers.EntityTagHeaderValue ETagOf(DateTime checkedAt, string? file = null)
        => new($"\"{DateTime.SpecifyKind(checkedAt, DateTimeKind.Utc).Ticks}{(file is null ? "" : "-" + file)}\"");

    private async Task<IActionResult> Image(XboxImageService images, long xboxUserID, XboxUserImageKind kind, CancellationToken ct, int maxAge = AccountImageMaxAge)
        => await images.GetCheckedAtAsync(xboxUserID, kind, ct) is { } version
            ? await Validated(version, () => images.GetAsync(xboxUserID, kind, ct), maxAge)
            : NotFoundBriefly();

    // A picture or an emblem changes rarely, and the job checks again every couple of weeks
    private async Task<IActionResult> Validated(DateTime version, Func<Task<XboxImageContent?>> read, int maxAge, string? file = null)
    {
        Response.Headers.CacheControl = $"public, max-age={maxAge}";
        var request = Request.GetTypedHeaders();
        var etag = ETagOf(version, file);
        if (request.IfNoneMatch.Any(t => t.Compare(etag, useStrongComparison: false)))
        {
            Response.Headers.ETag = etag.ToString();
            return StatusCode(StatusCodes.Status304NotModified);
        }
        if (await read() is not { } image)
            return NotFound();
        var checkedAt = DateTime.SpecifyKind(image.CheckedAt, DateTimeKind.Utc);
        return File(image.Content, image.ContentType, new DateTimeOffset(checkedAt), ETagOf(image.CheckedAt, file));
    }
}
