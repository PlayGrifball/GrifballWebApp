using GrifballWebApp.Domain.Players;
using GrifballWebApp.Server.Mcp;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using System.Security.Cryptography;
using GrifballWebApp.Application.Identity;

namespace GrifballWebApp.Server.Identity;

/// <summary>
/// Linking external logins (e.g. Discord) to an existing account, and removing them.
/// </summary>
/// <remarks>
/// Linking starts with a full-page navigation to the provider, which must not act on the session cookie alone (another site could
/// start one for a signed-in visitor). Linking is therefore:
/// <list type="number">
/// <item><see cref="StartLink"/> (signed in, with the antiforgery token) returns a short-lived token protected with Data Protection that names the signed-in user and the provider.</item>
/// <item>The browser navigates to <see cref="Link"/> with it. The server unprotects it (never trusting a user id from the query string)
/// and challenges the provider with that user id stored as the XSRF key in the authentication properties.</item>
/// <item>The provider returns to /signin-discord, which stores the external cookie and redirects to the profile page.</item>
/// <item>The profile page calls <see cref="LinkCallback"/> (signed in). <c>GetExternalLoginInfoAsync(userId)</c> only returns the login
/// when the XSRF key matches the signed-in user, so the login is added to the account that started the link and nobody else.</item>
/// </list>
/// </remarks>
[Authorize]
[ApiController]
public class ExternalLoginsController : ControllerBase
{
    public const string LinkTokenPurpose = "GrifballWebApp.ExternalLogins.Link";
    public static readonly TimeSpan LinkTokenLifetime = TimeSpan.FromMinutes(5);
    public const string MergeTokenPurpose = "GrifballWebApp.ExternalLogins.Merge";
    public static readonly TimeSpan MergeTokenLifetime = TimeSpan.FromMinutes(10);
    /// <summary>The link token's purpose for proving a gamertag with the Xbox connection of the Discord account (it asks Discord for the `connections` scope).</summary>
    public const string VerifyPurpose = "verify";
    private static readonly string[] DiscordVerificationScope = ["identify", "connections"];
    /// <summary>The member of a link's refusal that carries the token to merge the other account in.</summary>
    public const string MergeTokenMember = "mergeToken";
    /// <summary>The member of a link's refusal that names the other account.</summary>
    public const string MergeAccountMember = "mergeAccount";

    private readonly SignInManager<User> _signInManager;
    private readonly IExternalLoginService _externalLoginService;
    private readonly ITimeLimitedDataProtector _linkTokenProtector;
    private readonly IXboxSignInService _xbox;
    private readonly ISelfMergeService _selfMerge;
    private readonly IMainAccountService _mains;
    private readonly ITimeLimitedDataProtector _mergeTokenProtector;

    public ExternalLoginsController(SignInManager<User> signInManager, IExternalLoginService externalLoginService, IDataProtectionProvider dataProtectionProvider, IXboxSignInService xbox, ISelfMergeService selfMerge, IMainAccountService mains)
    {
        _mains = mains;
        _xbox = xbox;
        _selfMerge = selfMerge;
        _mergeTokenProtector = dataProtectionProvider.CreateProtector(MergeTokenPurpose).ToTimeLimitedDataProtector();
        _signInManager = signInManager;
        _externalLoginService = externalLoginService;
        _linkTokenProtector = dataProtectionProvider.CreateProtector(LinkTokenPurpose).ToTimeLimitedDataProtector();
    }

    /// <summary>The external providers this server is configured for.</summary>
    [AllowAnonymous]
    [AllowAccessToken]
    [HttpGet("external-logins/providers", Name = "GetExternalProviders")]
    [ProducesResponseType<List<ExternalProviderDto>>(StatusCodes.Status200OK)]
    public async Task<List<ExternalProviderDto>> Providers()
    {
        var schemes = await _signInManager.GetExternalAuthenticationSchemesAsync();
        return schemes
            .Select(s => new ExternalProviderDto { Name = s.Name, DisplayName = s.DisplayName ?? s.Name })
            .ToList();
    }

    /// <summary>The signed-in user's external logins, whether they have a password, and the providers they can link.</summary>
    [AllowAccessToken]
    [ProducesResponseType(typeof(LinkedLoginsDto), StatusCodes.Status200OK)]
    [HttpGet("me/external-logins", Name = "GetMyExternalLogins")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> Mine()
    {
        if (GetUserID() is not int userId)
            return Unauthorized();

        var logins = await _externalLoginService.GetLogins(userId);
        if (logins is null)
            return this.NotFoundProblem("User not found");

        logins.Providers = await Providers();
        return Ok(logins);
    }

    /// <summary>Whether the signed-in user's Xbox account is verified, and whether this server can verify it.</summary>
    [AllowAccessToken]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<XboxVerificationDto>(StatusCodes.Status200OK)]
    [HttpGet("me/xbox-verification", Name = "GetMyXboxVerification")]
    public async Task<ActionResult<XboxVerificationDto>> XboxVerification()
    {
        if (GetUserID() is not int userId)
            return Unauthorized();

        var status = await _xbox.StatusAsync(userId, HttpContext.RequestAborted);
        if (status is null)
            return this.NotFoundProblem("User not found");
        status.Offered = await IsConfiguredProvider(XboxAuthentication.Scheme);
        status.DiscordOffered = await IsConfiguredProvider(DiscordAccountLinkService.DiscordProvider);
        return status;
    }

    /// <summary>
    /// Finishes proving a gamertag with Discord (the link started with the verify purpose): joins this account to the Discord
    /// account that signed in, as linking it does, then proves the Xbox account Discord has verified for it.
    /// </summary>
    [DenyAccessToken]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [HttpPost("me/xbox-verification/discord", Name = "VerifyMyXboxWithDiscord")]
    public async Task<IActionResult> VerifyWithDiscord()
    {
        if (GetUserID() is not int userId)
            return Unauthorized();

        var info = await _signInManager.GetExternalLoginInfoAsync(userId.ToString());
        if (info is null)
            return this.BadRequestProblem("The Discord sign-in expired or was started by a different account. Try again.");
        await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);

        var token = info.AuthenticationTokens?.FirstOrDefault(t => t.Name == "access_token")?.Value;
        if (token is null)
            return this.BadRequestProblem("Discord did not share its connections. Try again, and allow it to.");

        // The Discord account is this person's, so it is this account's: or it is another account's, which they may merge in
        if (await _selfMerge.Offer(userId, info.LoginProvider, info.ProviderKey, HttpContext.RequestAborted) is { } offer)
            return Offered(userId, info, info.ProviderDisplayName ?? info.LoginProvider, offer);
        if (await _externalLoginService.Link(userId, info) is not (LinkLoginResult.Linked or LinkLoginResult.AlreadyLinked))
            return this.BadRequestProblem("Failed to link your Discord account");

        var proven = await _xbox.VerifyWithDiscordAsync(userId, token, ct: HttpContext.RequestAborted);
        if (proven.Refusal is null)
            return NoContent();
        return proven.Conflict ? this.ConflictProblem(proven.Refusal) : this.BadRequestProblem(proven.Refusal);
    }

    /// <summary>Starts linking a provider to the signed-in user. Returns the token for <see cref="Link"/>.</summary>
    [DenyAccessToken]
    [ProducesResponseType(typeof(StartLinkResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [HttpPost("me/external-logins/link-token", Name = "StartExternalLoginLink")]
    public async Task<IActionResult> StartLink([FromQuery] string provider, [FromQuery] string? purpose = null)
    {
        if (GetUserID() is not int userId)
            return Unauthorized();

        if (!await IsConfiguredProvider(provider))
            return this.BadRequestProblem($"Unknown login provider '{provider}'");
        if (purpose is not null && (purpose != VerifyPurpose || provider != DiscordAccountLinkService.DiscordProvider))
            return this.BadRequestProblem($"'{provider}' has no '{purpose}' to link for");

        var token = _linkTokenProtector.Protect(purpose is null ? $"{userId}:{provider}" : $"{userId}:{provider}:{purpose}", LinkTokenLifetime);
        return Ok(new StartLinkResponseDto { Token = token });
    }

    /// <summary>Full-page navigation target: sends the browser to the provider to link it to the user named in the token.</summary>
    [AllowAnonymous]
    [AllowAccessToken]
    [HttpGet("external-logins/link", Name = "ExternalLoginLink")]
    [ProducesResponseType(StatusCodes.Status302Found)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> Link([FromQuery] string provider, [FromQuery] string token)
    {
        string payload;
        try
        {
            payload = _linkTokenProtector.Unprotect(token);
        }
        catch (CryptographicException)
        {
            return this.BadRequestProblem("This link request is invalid or has expired. Start again from your profile.");
        }

        var parts = payload.Split(':', 3);
        if (parts.Length < 2 || !int.TryParse(parts[0], out var userId) || parts[1] != provider || (parts.Length == 3 && parts[2] != VerifyPurpose))
            return this.BadRequestProblem("This link request is invalid or has expired. Start again from your profile.");

        if (!await IsConfiguredProvider(provider))
            return this.BadRequestProblem($"Unknown login provider '{provider}'");

        // Relative like ExternalLogin's "login?callback=true": the provider callback (/signin-discord) redirects here.
        var verifying = parts.Length == 3 && parts[2] == VerifyPurpose;
        var redirectUrl = verifying ? "verify?discordCallback=true" : $"profile/{userId}?linkCallback=true";
        var properties = _signInManager.ConfigureExternalAuthenticationProperties(provider, redirectUrl, userId.ToString());
        // The connections are Discord's to share only with the scope asked for, and only for this: a plain link needs no more than who they are
        if (verifying)
            properties.SetParameter(OAuthChallengeProperties.ScopeKey, (ICollection<string>)DiscordVerificationScope);
        return Challenge(properties, provider);
    }

    /// <summary>Finishes linking: adds the external login from the provider round trip to the signed-in user.</summary>
    [DenyAccessToken]
    [ProducesResponseType(typeof(ExternalLoginDto), StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [HttpPost("me/external-logins", Name = "ExternalLoginLinkCallback")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> LinkCallback()
    {
        if (GetUserID() is not int userId)
            return Unauthorized();

        // Passing the user id makes Identity check it against the XSRF key stored when the link started,
        // so a login fetched for one account cannot be added to another.
        var info = await _signInManager.GetExternalLoginInfoAsync(userId.ToString());
        if (info is null)
            return this.BadRequestProblem("The link request expired or was started by a different account. Try again.");

        // The external cookie has done its job; drop it so it cannot be reused.
        await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);

        var displayName = info.ProviderDisplayName ?? info.LoginProvider;
        var linked = new ExternalLoginDto
        {
            LoginProvider = info.LoginProvider,
            ProviderKey = info.ProviderKey,
            ProviderDisplayName = displayName,
        };

        // A sign-in another account has: the person proved both, so they may merge the two
        if (await _selfMerge.Offer(userId, info.LoginProvider, info.ProviderKey, HttpContext.RequestAborted) is { } offer)
            return Offered(userId, info, displayName, offer);

        // Linking Xbox also proves the account: it has rules of its own
        if (info.LoginProvider == XboxAuthentication.Scheme)
        {
            var result = await _xbox.LinkAsync(userId, info, HttpContext.RequestAborted);
            if (result.Refusal is null)
                return Ok(linked);
            return result.Conflict ? this.ConflictProblem(result.Refusal) : this.BadRequestProblem(result.Refusal);
        }

        return await _externalLoginService.Link(userId, info) switch
        {
            LinkLoginResult.Linked or LinkLoginResult.AlreadyLinked => Ok(linked),
            LinkLoginResult.LinkedToAnotherUser => this.ConflictProblem($"This {displayName} account is already linked to another Grifball account. Ask an admin to merge the two accounts."),
            LinkLoginResult.UserNotFound => this.NotFoundProblem("User not found"),
            _ => this.BadRequestProblem($"Failed to link {displayName}"),
        };
    }

    /// <summary>
    /// Merges the account a link was refused for into the signed-in one (the link's <c>mergeToken</c> says both sign-ins
    /// were proven just now), then links that sign-in. Audited, and a sysadmin can undo it.
    /// </summary>
    [DenyAccessToken]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [HttpPost("me/account-merges", Name = "MergeMyAccounts")]
    public async Task<IActionResult> Merge([FromBody] MergeAccountsDto merge)
    {
        if (GetUserID() is not int userId)
            return Unauthorized();

        string[] parts;
        try
        {
            // userId, the other account, the provider, its key (which alone may hold the separator)
            parts = _mergeTokenProtector.Unprotect(merge.Token).Split(':', 4);
        }
        catch (CryptographicException)
        {
            parts = [];
        }
        if (parts.Length != 4 || parts[0] != userId.ToString() || !int.TryParse(parts[1], out var otherId))
            return this.BadRequestProblem("This merge request is invalid or has expired. Link the account again.");

        if (await _selfMerge.Merge(userId, otherId, HttpContext.RequestAborted) is { } refusal)
            return this.ConflictProblem(refusal + " Ask a sysadmin to merge the two accounts.");

        // Its logins came with it; this adds one it only had the bot's link for, and verifies an Xbox account
        var login = new UserLoginInfo(parts[2], parts[3], parts[2]);
        if (login.LoginProvider == XboxAuthentication.Scheme)
        {
            var linked = await _xbox.LinkAsync(userId, login, HttpContext.RequestAborted);
            return linked.Refusal is null ? NoContent() : this.BadRequestProblem("The accounts were merged, but: " + linked.Refusal);
        }
        return await _externalLoginService.Link(userId, login) is LinkLoginResult.Linked or LinkLoginResult.AlreadyLinked
            ? NoContent()
            : this.BadRequestProblem("The accounts were merged, but the sign-in could not be linked. Link it again.");
    }

    /// <summary>The refusal of a link another account has: with the token to merge the two, unless only a sysadmin may.</summary>
    private ObjectResult Offered(int userId, UserLoginInfo info, string displayName, SelfMergeOffer offer)
    {
        var detail = $"This {displayName} account belongs to another Grifball account, {offer.Name}.";
        if (offer.Refusal is not null)
            return this.ConflictProblem($"{detail} {offer.Refusal} Ask a sysadmin to merge the two accounts.");

        var result = this.ConflictProblem(detail + " You can merge it into this one.");
        var problem = (ProblemDetails)result.Value!;
        problem.Extensions[MergeTokenMember] = _mergeTokenProtector.Protect(
            $"{userId}:{offer.OtherUserID}:{info.LoginProvider}:{info.ProviderKey}", MergeTokenLifetime);
        problem.Extensions[MergeAccountMember] = offer.Name;
        return result;
    }

    /// <summary>Removes one of the signed-in user's external logins. Refuses the last way to sign in.</summary>
    [DenyAccessToken]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [HttpPost("me/external-logins/remove", Name = "UnlinkExternalLogin")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> Unlink([FromBody] ExternalLoginKeyDto login)
    {
        if (GetUserID() is not int userId)
            return Unauthorized();

        return ToResult(await _externalLoginService.Unlink(userId, login.LoginProvider, login.ProviderKey),
            "This is your only way to sign in. Link another provider or set a password first.");
    }

    /// <summary>Sysadmin: a user's external logins.</summary>
    [Authorize(Roles = "Sysadmin")]
    [AllowAccessToken]
    [ProducesResponseType(typeof(LinkedLoginsDto), StatusCodes.Status200OK)]
    [HttpGet("users/{userID:int}/external-logins", Name = "GetUserExternalLogins")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> UserLogins([FromRoute] int userID)
    {
        var logins = await _externalLoginService.GetLogins(userID);
        return logins is null ? this.NotFoundProblem("User not found") : Ok(logins);
    }

    /// <summary>Sysadmin: removes one of a user's external logins. Refuses the user's last way to sign in.</summary>
    [Authorize(Roles = "Sysadmin")]
    [DenyAccessToken]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [HttpPost("users/{userID:int}/external-logins/remove", Name = "RemoveUserExternalLogin")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> RemoveUserLogin([FromRoute] int userID, [FromBody] ExternalLoginKeyDto login)
    {
        return ToResult(await _externalLoginService.Unlink(userID, login.LoginProvider, login.ProviderKey, clearsMain: true),
            "This is the user's only way to sign in. Give them a password reset link first, or merge the account instead.");
    }

    /// <summary>Makes one of the signed-in user's logins their main Xbox or Discord account: the one the site plays, shows and matches them by.</summary>
    [DenyAccessToken]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [HttpPost("me/external-logins/main", Name = "SetMyMainLogin")]
    public async Task<IActionResult> SetMain([FromBody] ExternalLoginKeyDto login)
    {
        if (GetUserID() is not int userId)
            return Unauthorized();
        return await _mains.SetMain(userId, login.LoginProvider, login.ProviderKey, HttpContext.RequestAborted) is { } refusal
            ? this.BadRequestProblem(refusal) : NoContent();
    }

    /// <summary>Sysadmin: makes one of a user's logins their main Xbox or Discord account.</summary>
    [Authorize(Roles = "Sysadmin")]
    [DenyAccessToken]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [HttpPost("users/{userID:int}/external-logins/main", Name = "SetUserMainLogin")]
    public async Task<IActionResult> SetUserMain([FromRoute] int userID, [FromBody] ExternalLoginKeyDto login)
        => await _mains.SetMain(userID, login.LoginProvider, login.ProviderKey, HttpContext.RequestAborted) is { } refusal
            ? this.BadRequestProblem(refusal) : NoContent();

    /// <summary>Sysadmin: gives a user a login by its Xbox XUID or Discord user ID, so they can sign in with it, and makes it their main one when asked.</summary>
    [Authorize(Roles = "Sysadmin")]
    [DenyAccessToken]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [HttpPost("users/{userID:int}/external-logins", Name = "AddUserExternalLogin")]
    public async Task<IActionResult> AddUserLogin([FromRoute] int userID, [FromBody] AddExternalLoginDto login)
        => await _mains.AddLogin(userID, login.LoginProvider, login.ProviderKey, login.Main, HttpContext.RequestAborted) is { } refusal
            ? this.BadRequestProblem(refusal) : NoContent();

    private IActionResult ToResult(UnlinkLoginResult result, string lastMethodMessage) => result switch
    {
        UnlinkLoginResult.Removed => NoContent(),
        UnlinkLoginResult.LastSignInMethod => this.BadRequestProblem(lastMethodMessage),
        UnlinkLoginResult.IsMain => this.BadRequestProblem("This is your main account for it. Make another one main first, or ask a sysadmin."),
        UnlinkLoginResult.LoginNotFound => this.NotFoundProblem("Login not found"),
        UnlinkLoginResult.UserNotFound => this.NotFoundProblem("User not found"),
        _ => this.BadRequestProblem("Failed to remove the login"),
    };

    private async Task<bool> IsConfiguredProvider(string provider)
    {
        var schemes = await _signInManager.GetExternalAuthenticationSchemesAsync();
        return schemes.Any(s => s.Name == provider);
    }

    private int? GetUserID()
    {
        var stringName = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (stringName == null)
            return null;
        var parsed = int.TryParse(stringName, out var id);
        return parsed ? id : null;
    }
}

/// <summary>A login a sysadmin gives a user: Xbox by its XUID, Discord by its user ID.</summary>
public class AddExternalLoginDto
{
    public required string LoginProvider { get; set; }
    public required string ProviderKey { get; set; }
    /// <summary>Also make it the user's main account of that provider.</summary>
    public required bool Main { get; set; }
}

public class MergeAccountsDto
{
    /// <summary>The refused link's <c>mergeToken</c>.</summary>
    public required string Token { get; set; }
}

public class StartLinkResponseDto
{
    public required string Token { get; set; }
}
