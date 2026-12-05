using GrifballWebApp.Server.Dtos;
using GrifballWebApp.Server.Mcp;
using GrifballWebApp.Domain.Players;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using System.Security.Claims;
using System.Text;
using GrifballWebApp.Application.Identity;
using GrifballWebApp.Application.UserManagement;

namespace GrifballWebApp.Server.Identity;

[ApiController]
public partial class IdentityController : ControllerBase
{
    /// <summary>The authentication property of a Discord sign-in that asked for the person's connections too (every Discord sign-in does),
    /// so that a player with no gamertag can be given their Xbox account as they come back.</summary>
    public const string AskedForConnectionsItem = "grif.askedForConnections";
    // What the Discord provider asks for by itself (identify), and the connections. No email: the site never asked for one
    private static readonly string[] DiscordScopesWithConnections = ["identify", "connections"];

    private readonly UserManager<User> _userManager;
    private readonly SignInManager<User> _signInManager;
    private readonly IOptionsMonitor<BearerTokenOptions> _optionsMonitor;
    private readonly TimeProvider _timeProvider;
    private readonly IUserManagementService _userManagementService;
    private readonly IDiscordAccountLinkService _discordLinks;
    private readonly IXboxSignInService _xbox;
    private readonly IPlaceholderTakeover _takeover;
    private readonly ILogger<IdentityController> _logger;

    public IdentityController(ILogger<IdentityController> logger, UserManager<User> userManager, SignInManager<User> signInManager,
        IOptionsMonitor<BearerTokenOptions> optionsMonitor, TimeProvider timeProvider, IUserManagementService userManagementService,
        IDiscordAccountLinkService discordLinks, IXboxSignInService xbox, IPlaceholderTakeover takeover)
    {
        _takeover = takeover;
        _xbox = xbox;
        _logger = logger;
        _discordLinks = discordLinks;
        _userManager = userManager;
        _signInManager = signInManager;
        _optionsMonitor = optionsMonitor;
        _timeProvider = timeProvider;
        _userManagementService = userManagementService;
    }

    /// <summary>
    /// Signs in with a password. A browser gets the session cookie (<see cref="BrowserAuth.CookieName"/>) and an
    /// empty 200. With <paramref name="useCookies"/> false the answer is a bearer token instead
    /// (<see cref="AccessTokenResponse"/>), for clients that are not browsers.
    /// </summary>
    [AllowAnonymous]
    [AllowAccessToken]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(AccessTokenResponse), StatusCodes.Status200OK)]
    [HttpPost("identity/login", Name = "Login")]
    public async Task<IActionResult> Login([FromBody] LoginDto loginDto, CancellationToken ct, [FromQuery] bool useCookies = true)
    {
        if (string.IsNullOrEmpty(loginDto?.Username))
            return this.BadRequestProblem("Username is required");

        if (string.IsNullOrEmpty(loginDto?.Password))
            return this.BadRequestProblem("Password is required");

        _signInManager.AuthenticationScheme = useCookies ? IdentityConstants.ApplicationScheme : IdentityConstants.BearerScheme;

        var result = await _signInManager.PasswordSignInAsync(loginDto.Username, loginDto.Password, true, lockoutOnFailure: true);
        //var foo = await _signInManager.

        if (result.Succeeded)
        {
            return Empty;
            //return TypedResults.Empty;
        }
        else
        {
            return Unauthorized();
        }
    }

    /// <summary>Creates a new account with a username and password, in the Player role.</summary>
    [AllowAnonymous]
    [AllowAccessToken]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [HttpPost("identity/register", Name = "Register")]
    public async Task<IActionResult> Register([FromBody] RegisterDto registerDto, CancellationToken ct)
    {
        // Blank too: User.Register refuses a user name of spaces, which would otherwise be a 500
        if (string.IsNullOrWhiteSpace(registerDto?.Username))
            return this.BadRequestProblem("Username is required");

        if (string.IsNullOrEmpty(registerDto?.Password))
            return this.BadRequestProblem("Password is required");

        var user = GrifballWebApp.Domain.Players.User.Register(registerDto.Username);
        var result = await _userManager.CreateAsync(user, registerDto.Password);

        if (!result.Succeeded)
        {
            var sb = new StringBuilder();
            foreach (var error in result.Errors)
            {
                sb.Append(error.Code);
                sb.Append(": ");
                sb.AppendLine(error.Description);
            }
            return this.BadRequestProblem(sb.ToString());
        }

        result = await _userManager.AddToRoleAsync(user, "Player");

        if (!result.Succeeded)
        {
            return this.BadRequestProblem("Failed to add role");
        }

        return NoContent();
    }

    /// <summary>
    /// Leaves for the provider's sign-in (<paramref name="provider"/>: Discord, the default, or Xbox), which comes back to
    /// the login page (<c>/login?callback=true</c>), and that page calls <see cref="ExternalLoginCallback"/>.
    /// <paramref name="followUp"/>, the page to go on to, is kept only if it is a path on this site
    /// (<see cref="IsAppRelativePath"/>), escaped as one query value.
    /// </summary>
    [AllowAnonymous]
    [AllowAccessToken]
    [HttpGet("identity/external-login", Name = "ExternalLogin")]
    [ProducesResponseType(StatusCodes.Status302Found)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> ExternalLogin([FromQuery] string? followUp, [FromQuery] string? provider = null)
    {
        provider ??= DiscordAccountLinkService.DiscordProvider;
        // Discord is the site's own; any other provider has to be one this server is configured for
        if (provider != DiscordAccountLinkService.DiscordProvider
            && !(await _signInManager.GetExternalAuthenticationSchemesAsync()).Any(s => s.Name == provider))
            return this.BadRequestProblem($"Unknown login provider '{provider}'");
        var redirectUrl = "login?callback=true";
        if (IsAppRelativePath(followUp))
            redirectUrl += "&followUp=" + Uri.EscapeDataString(followUp!);
        var properties = _signInManager.ConfigureExternalAuthenticationProperties(provider, redirectUrl);
        // Discord's connections too, in this one trip, to give a player with no gamertag their Xbox account as they come back
        if (provider == DiscordAccountLinkService.DiscordProvider)
        {
            properties.Items[AskedForConnectionsItem] = "true";
            properties.SetParameter(OAuthChallengeProperties.ScopeKey, (ICollection<string>)DiscordScopesWithConnections);
        }
        return Challenge(properties, provider);
    }

    /// <summary>
    /// A path on this site ("/season/3?tab=bracket"): starts with a single '/', not "//" or "/\" (which browsers
    /// read as another host), and has no control characters.
    /// </summary>
    public static bool IsAppRelativePath(string? path)
        => !string.IsNullOrEmpty(path)
            && path[0] == '/'
            && (path.Length == 1 || (path[1] != '/' && path[1] != '\\'))
            && !path.Any(char.IsControl);

    /// <summary>
    /// Finishes an external sign-in: the session cookie, or with <paramref name="useCookies"/> false a bearer token. An Xbox
    /// sign-in finds or makes its account first (<see cref="IXboxSignInService.PrepareSignInAsync"/>). Discord sign-in and the bot know a player by the same Discord id: a first sign-in joins the account the bot already
    /// links to that id, and an account made or signed in here gets that link (<see cref="IDiscordAccountLinkService"/>).
    /// A POST, as it creates the user and signs in: the browser comes back from Discord to the login page (a page
    /// of the app, not this action), which then calls this with the antiforgery token like any other change.
    /// </summary>
    [AllowAnonymous]
    [AllowAccessToken]
    [ProducesResponseType(typeof(AccessTokenResponse), StatusCodes.Status200OK)]
    [HttpPost("identity/external-login/callback", Name = "ExternalLoginCallback")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> ExternalLoginCallback([FromQuery] bool useCookies = true, CancellationToken ct = default)
    {
        var info = await _signInManager.GetExternalLoginInfoAsync();

        if (info == null)
        {
            return this.BadRequestProblem("Missing info");
        }
        
        _signInManager.AuthenticationScheme = useCookies ? IdentityConstants.ApplicationScheme : IdentityConstants.BearerScheme;

        if (info.LoginProvider == XboxAuthentication.Scheme)
            return await SignInWithXboxAsync(info, ct);

        var existingUser = await _userManager.FindByLoginAsync(info.LoginProvider, info.ProviderKey);
        if (existingUser is null && await _discordLinks.FindBotLinkedUserAsync(info.LoginProvider, info.ProviderKey, ct) is { } botLinked)
        {
            // First sign-in of a player the bot already knows: the login joins their account instead of making a second one
            var added = await _userManager.AddLoginAsync(botLinked, info);
            if (!added.Succeeded)
            {
                return this.BadRequestProblem("Failed to add the Discord login to your existing account");
            }
            existingUser = botLinked;
        }
        if (existingUser is null && await UnclaimedNamesakeAsync(info) is { } namesake)
        {
            // An imported account nobody has signed in to, under this Discord name: theirs, not a second account
            var added = await _userManager.AddLoginAsync(namesake, info);
            if (!added.Succeeded)
            {
                return this.BadRequestProblem("Failed to add the Discord login to your existing account");
            }
            existingUser = namesake;
        }

        if (await TakeOverPlaceholderAsync(existingUser, info, ct) is { } notTheirs)
        {
            return this.BadRequestProblem(notTheirs);
        }

        // Before signing in, as a bearer sign-in writes the response: the bot's Discord link, for an account without one
        if (existingUser is not null)
        {
            await _discordLinks.TryLinkAsync(existingUser, info.LoginProvider, info.ProviderKey, info.Principal.FindFirstValue(ClaimTypes.Name), ct);
            await TryProveFromConnectionsAsync(existingUser, info, ct);
        }

        var signInResult = await _signInManager.ExternalLoginSignInAsync(info.LoginProvider, info.ProviderKey, isPersistent: true, bypassTwoFactor: true);
        if (signInResult.Succeeded)
        {
            return Empty;
        }
        if (SignInRefusal(signInResult) is { } refusal)
        {
            return this.BadRequestProblem(refusal);
        }
        return await RegisterExternalAsync(info, ct);
    }

    /// <summary>The placeholder of their past seasons holds this sign-in: it is their account from now on. A locked one is left to
    /// the sign-in, which refuses it. Returns why it can't be theirs, or null.</summary>
    private async Task<string?> TakeOverPlaceholderAsync(User? user, ExternalLoginInfo info, CancellationToken ct)
        => user is { IsDummyUser: true } && !await _userManager.IsLockedOutAsync(user)
            ? await _takeover.TakeOver(user.Id, info.Principal.FindFirstValue(ClaimTypes.Name), provenXuid: null, ct)
            : null;

    /// <summary>An Xbox sign-in: its account made ready, then signed in like any other login.</summary>
    private async Task<IActionResult> SignInWithXboxAsync(ExternalLoginInfo info, CancellationToken ct)
    {
        if (await _xbox.PrepareSignInAsync(info, ct) is { } refusal)
            return this.BadRequestProblem(refusal);
        var result = await _signInManager.ExternalLoginSignInAsync(info.LoginProvider, info.ProviderKey, isPersistent: true, bypassTwoFactor: true);
        return result.Succeeded ? Empty : this.BadRequestProblem(SignInRefusal(result) ?? "Failed to sign in with Xbox");
    }

    /// <summary>
    /// A Discord sign-in asked for the person's connections (<see cref="AskedForConnectionsItem"/>) and holds the token for them: for a
    /// player with no gamertag, the Xbox account Discord has verified as connected is given to them as they sign in. It never
    /// stops the sign-in (they are told on the verify page, with its choices, when it isn't made), and a locked account is left as it is.
    /// </summary>
    private async Task TryProveFromConnectionsAsync(User user, ExternalLoginInfo info, CancellationToken ct)
    {
        var askedForThem = info.AuthenticationProperties is { } properties
            && properties.Items.TryGetValue(AskedForConnectionsItem, out var asked) && asked == "true";
        var token = info.AuthenticationTokens?.FirstOrDefault(t => t.Name == "access_token")?.Value;
        var hasToken = token is not null;
        LogDiscordSignIn(user.Id, user.XboxUserID, askedForThem, hasToken);
        if (user.XboxUserID is not null || !askedForThem || token is null)
            return;
        if (await _userManager.IsLockedOutAsync(user))
        {
            LogLockedOut(user.Id);
            return;
        }
        try
        {
            await _xbox.VerifyWithDiscordAsync(user.Id, token, asked: false, ct: ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _logger.LogWarning(e, "Could not prove the Xbox account of user {UserId} from their Discord connections as they signed in", user.Id);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Discord sign-in of user {UserId}: main XUID {MainXuid}, asked for connections {AskedForConnections}, holds a token {HasToken}")]
    private partial void LogDiscordSignIn(int userId, long? mainXuid, bool askedForConnections, bool hasToken);

    [LoggerMessage(Level = LogLevel.Information, Message = "User {UserId} is locked out: their Discord connections are left alone")]
    private partial void LogLockedOut(int userId);

    /// <summary>The account named as this Discord user when no one can sign in to it yet: not a placeholder, and no login,
    /// password, email or Discord link. Null otherwise.</summary>
    private async Task<User?> UnclaimedNamesakeAsync(ExternalLoginInfo info)
    {
        var name = info.Principal.FindFirstValue(ClaimTypes.Name);
        if (string.IsNullOrEmpty(name) || await _userManager.FindByNameAsync(name) is not { } user)
        {
            return null;
        }
        if (user.IsDummyUser || user.PasswordHash is not null || user.Email is not null || user.DiscordUserID is not null)
        {
            return null;
        }
        // The login of its own gamertag (which every account with one has) claims it for nobody: only another login does
        return (await _userManager.GetLoginsAsync(user)).All(l => l.LoginProvider == Domain.Players.User.XboxLoginProvider && user.IsMainAccountLogin(l.LoginProvider, l.ProviderKey)) ? user : null;
    }

    /// <summary>Why an external sign-in was refused, or null when it found no account.</summary>
    private static string? SignInRefusal(Microsoft.AspNetCore.Identity.SignInResult result) => result switch
    {
        { IsLockedOut: true } => "Locked",
        { RequiresTwoFactor: true } => "Requires 2FA",
        { IsNotAllowed: true } => "Not allowed",
        _ => null,
    };

    /// <summary>A first Discord sign-in: a new account, with its login and the bot's Discord link, signed in.</summary>
    private async Task<IActionResult> RegisterExternalAsync(ExternalLoginInfo info, CancellationToken ct)
    {
        var email = info.Principal.FindFirstValue(ClaimTypes.Email);
        if (!string.IsNullOrEmpty(email) && await _userManager.FindByEmailAsync(email) is not null)
        {
            return this.BadRequestProblem("Already a user");
        }

        var name = info.Principal.FindFirstValue(ClaimTypes.Name);
        if (string.IsNullOrEmpty(name))
        {
            throw new Exception("Missing name");
        }
        if (await _userManager.FindByNameAsync(name) is not null)
        {
            return this.BadRequestProblem("Already a user");
        }

        var user = GrifballWebApp.Domain.Players.User.Register(name, email);
        IActionResult? failure = null;
        // One transaction: a failed step leaves no half-made account behind
        var created = await _discordLinks.InTransactionAsync(async () =>
        {
            failure = await CreateExternalUserAsync(user, info, name, ct);
            return failure is null;
        }, ct);

        if (!created)
        {
            return failure!;
        }

        await TryProveFromConnectionsAsync(user, info, ct);

        // Done with Discord's half-finished sign-in (ExternalLoginSignInAsync drops it on the other branch).
        // Before signing in: a bearer sign-in writes the response, after which no cookie can be cleared.
        await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
        await _signInManager.SignInAsync(user, isPersistent: true);
        // For a bearer token, SignInAsync has already written the token response
        return Empty;
    }

    /// <summary>The new account's steps, in the caller's transaction: null when they all succeed, else the answer that says which failed.</summary>
    private async Task<IActionResult?> CreateExternalUserAsync(User user, ExternalLoginInfo info, string name, CancellationToken ct)
    {
        var result = await _userManager.CreateAsync(user);
        if (!result.Succeeded)
        {
            var errors = new StringBuilder();
            foreach (var error in result.Errors)
            {
                errors.AppendFormat("{0}: {1}", error.Code, error.Description);
                errors.AppendLine();
            }
            return this.BadRequestProblem($"Errors: {errors.ToString()}");
        }

        result = await _userManager.AddToRoleAsync(user, "Player");
        if (!result.Succeeded)
        {
            return this.BadRequestProblem("Failed to add role");
        }

        result = await _userManager.AddLoginAsync(user, info);
        if (!result.Succeeded)
        {
            return this.BadRequestProblem("Failed to add login");
        }

        var claims = info.Principal.Claims;
        if (claims.Any())
        {
            await _userManager.AddClaimsAsync(user, claims);
        }

        // The bot's Discord link, so the bot and the site know the player as one account
        await _discordLinks.LinkAsync(user, info.LoginProvider, info.ProviderKey, name, ct);
        return null;
    }

    /// <summary>A new bearer token for a refresh token (bearer clients only; browsers have the cookie).</summary>
    [AllowAnonymous]
    [AllowAccessToken]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(AccessTokenResponse), StatusCodes.Status200OK)]
    [HttpPost("identity/refresh", Name = "Refresh")]
    public async Task<IActionResult> Refresh([FromBody] RefreshRequest refreshRequest)
    {
        var refreshTokenProtector = _optionsMonitor.Get(IdentityConstants.BearerScheme).RefreshTokenProtector;
        var refreshTicket = refreshTokenProtector.Unprotect(refreshRequest.RefreshToken);

        if (refreshTicket?.Properties?.ExpiresUtc is not { } expiresUtc ||
                _timeProvider.GetUtcNow() >= expiresUtc ||
                await _signInManager.ValidateSecurityStampAsync(refreshTicket.Principal) is not User user)

        {
            return Challenge();
        }

        var newPrincipal = await _signInManager.CreateUserPrincipalAsync(user);
        return SignIn(newPrincipal, authenticationScheme: IdentityConstants.BearerScheme);
    }

    /// <summary>Who is signed in: their display name, user ID and roles.</summary>
    [ProducesResponseType(typeof(MetaInfoResponse), StatusCodes.Status200OK)]
    [Authorize]
    [AllowAccessToken]
    [HttpGet("identity/meta-info", Name = "MetaInfo")]
    public MetaInfoResponse MetaInfo()
    {
        
        return new MetaInfoResponse()
        {
            IsSysAdmin = User.IsInRole("Sysadmin"),
            IsCommissioner = User.IsInRole("Commissioner"),
            IsWriter = User.IsInRole("Writer"),
            IsPlayer = User.IsInRole("Player"),
            DisplayName = User?.Identity?.Name ?? "Friend",
            UserID = GetUserID() ?? 0,
        };
    }

    /// <summary>
    /// Who is signed in, for the client (in the browser, and on the server while it renders a page with the
    /// visitor's cookie): <see cref="MetaInfo"/>, or 204 No Content for a visitor. Unlike MetaInfo, a visitor is
    /// not an error, so the client asks on every first load without logging a failed request.
    /// </summary>
    [AllowAnonymous]
    [AllowAccessToken]
    [ProducesResponseType(typeof(MetaInfoResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [HttpGet("identity/me", Name = "Me")]
    public MetaInfoResponse? Me()
        => User.Identity?.IsAuthenticated is true ? MetaInfo() : null;

    /// <summary>
    /// The antiforgery request token, which the browser sends in <see cref="BrowserAuth.AntiforgeryHeader"/> with
    /// every change (<see cref="CookieAntiforgeryFilter"/>). Also sets the antiforgery cookie it pairs with. The
    /// token belongs to the user signed in when it was made, so the client asks again after signing in or out.
    /// </summary>
    [AllowAnonymous]
    [AllowAccessToken]
    [ProducesResponseType(typeof(AntiforgeryTokenResponse), StatusCodes.Status200OK)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [HttpGet("identity/antiforgery-token", Name = "Antiforgery")]
    public AntiforgeryTokenResponse Antiforgery([FromServices] IAntiforgery antiforgery)
        => new() { Token = antiforgery.GetAndStoreTokens(HttpContext).RequestToken! };

    /// <summary>Signs the current browser session out.</summary>
    /// <remarks>
    /// Clears the session cookie (and any half-finished Discord sign-in). No antiforgery token needed: signing
    /// someone out is all a forged request could do, and SameSite=Lax already keeps the cookie off cross-site POSTs.
    /// Also changes the user's security stamp, so a copy of the cookie (and the user's other sessions) stops working
    /// within <see cref="BrowserAuth.SecurityStampValidationInterval"/>.
    /// </remarks>
    [AllowAnonymous]
    [DenyAccessToken]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
#pragma warning disable S4502 // exempt on purpose (see above); the Fetch Metadata and Origin checks still refuse it from another site
    [IgnoreAntiforgeryToken]
#pragma warning restore S4502
    [HttpPost("identity/logout", Name = "Logout")]
    public async Task<IActionResult> Logout()
    {
        if (User?.Identity?.IsAuthenticated is true && await _userManager.GetUserAsync(User) is { } user)
            await _userManager.UpdateSecurityStampAsync(user);
        await _signInManager.SignOutAsync();
        return NoContent();
    }

    /// <summary>
    /// Sets a new password using a one-time reset token. Not <see cref="DenyAccessTokenAttribute"/>: the one-time token in
    /// the body is this action's whole security boundary, not the caller's identity, so a dropped Authorization header
    /// reaches it exactly the same as a kept one. Denying it would protect nothing, only look as if it did.
    /// </summary>
    [AllowAnonymous]
    [AllowAccessToken]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<string>(StatusCodes.Status200OK, "text/plain")]
    [HttpPost("identity/password-reset", Name = "ResetPassword")]
    public async Task<IActionResult> ResetPassword([FromBody] UsePasswordResetLinkRequestDto request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Token))
            return this.BadRequestProblem("Token is required");

        if (string.IsNullOrWhiteSpace(request.NewPassword))
            return this.BadRequestProblem("New password is required");

        var (success, message) = await _userManagementService.UsePasswordResetLink(request.Token, request.NewPassword, ct);

        if (!success)
            return this.BadRequestProblem(message);

        return Ok(message);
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
