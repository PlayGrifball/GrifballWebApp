using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.AspNetCore.Identity;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;

namespace GrifballWebApp.Server.Identity;

/// <summary>
/// "Sign in with Xbox": a Microsoft account sign-in (personal accounts), whose token is exchanged for an Xbox user token and
/// then an XSTS token, which names the account's XUID (the login's key) and gamertag. Configured by Xbox:ClientId and
/// Xbox:ClientSecret; without a client id the provider isn't offered.
/// https://learn.microsoft.com/gaming/gdk/docs/services/fundamentals/s2s-auth-calls/service-authentication/live-website-authentication
/// </summary>
public static class XboxAuthentication
{
    public const string Scheme = "Xbox";
    public const string CallbackPath = "/signin-xbox";
    public const string AuthorizationEndpoint = "https://login.microsoftonline.com/consumers/oauth2/v2.0/authorize";
    public const string TokenEndpoint = "https://login.microsoftonline.com/consumers/oauth2/v2.0/token";
    public const string UserTokenEndpoint = "https://user.auth.xboxlive.com/user/authenticate";
    public const string XstsEndpoint = "https://xsts.auth.xboxlive.com/xsts/authorize";

    // The names Xbox knows its relying parties by: identifiers in the request, nothing is called over them
#pragma warning disable S5332
    private const string UserTokenRelyingParty = "http://auth.xboxlive.com";
    private const string XstsRelyingParty = "http://xboxlive.com";
#pragma warning restore S5332

    public static AuthenticationBuilder AddXbox(this AuthenticationBuilder authentication, IConfiguration configuration)
    {
        var clientId = configuration["Xbox:ClientId"];
        if (string.IsNullOrWhiteSpace(clientId))
            return authentication;

        return authentication.AddOAuth(Scheme, "Xbox", options =>
        {
            options.ClientId = clientId;
            options.ClientSecret = configuration["Xbox:ClientSecret"] ?? throw new Exception("Xbox:ClientSecret is missing");
            options.AuthorizationEndpoint = AuthorizationEndpoint;
            options.TokenEndpoint = TokenEndpoint;
            // The profile comes from XSTS, below: no user information endpoint
            options.CallbackPath = CallbackPath;
            options.SignInScheme = IdentityConstants.ExternalScheme;
            options.UsePkce = true;
            options.Scope.Add("XboxLive.signin");
            options.Events.OnCreatingTicket = AddXboxClaims;
            options.Events.OnRemoteFailure = BackWithTheError;
        });
    }

    /// <summary>Where the sign-in under way started (its redirect URI), on the request.</summary>
    private const string StartedFromItem = "grif.xbox.startedFrom";

    /// <summary>The query parameter that says an Xbox sign-in failed, and why (a code, never the failure's words).</summary>
    public const string ErrorParameter = "xboxError";

    /// <summary>
    /// A sign-in that failed (a Microsoft account with no Xbox profile, a child account, cancelled at Microsoft, Xbox down) goes back to
    /// the page that says so: the profile a signed-in player started a link from, else the login page. Left alone, the handler answers
    /// /signin-xbox with a bare error.
    /// </summary>
    internal static Task BackWithTheError(RemoteFailureContext context)
    {
        var message = context.Failure?.Message ?? "";
        // XSTS's codes: no Xbox profile on the Microsoft account; a child account that needs an adult's consent
        var code = message.Contains("2148916233", StringComparison.Ordinal) ? "noProfile"
            : message.Contains("2148916238", StringComparison.Ordinal) ? "child"
            : "failed";
        // A link's round trip ends on a profile (ExternalLoginsController.Link), as the challenge's protected state says
        var startedFrom = context.Properties?.RedirectUri ?? context.HttpContext.Items[StartedFromItem] as string;
        var page = startedFrom is not null && startedFrom.StartsWith("profile/", StringComparison.Ordinal) ? "/" + startedFrom.Split('?')[0] : "/login";
        context.Response.Redirect($"{page}?{ErrorParameter}={code}");
        context.HandleResponse();
        return Task.CompletedTask;
    }

    /// <summary>The sign-in's XUID and gamertag as its claims. A failure fails the sign-in: no login without a XUID.</summary>
    internal static async Task AddXboxClaims(OAuthCreatingTicketContext context)
    {
        // A failure from here on reaches OnRemoteFailure as a thrown exception, without the sign-in's properties: kept for it
        context.HttpContext.Items[StartedFromItem] = context.Properties.RedirectUri;
        var ct = context.HttpContext.RequestAborted;
        using var user = await PostAsync(context.Backchannel, UserTokenEndpoint, new
        {
            RelyingParty = UserTokenRelyingParty,
            TokenType = "JWT",
            Properties = new
            {
                AuthMethod = "RPS",
                SiteName = "user.auth.xboxlive.com",
                RpsTicket = "d=" + context.AccessToken,
            },
        }, ct);
        var userToken = user.RootElement.GetProperty("Token").GetString();

        using var xsts = await PostAsync(context.Backchannel, XstsEndpoint, new
        {
            RelyingParty = XstsRelyingParty,
            TokenType = "JWT",
            Properties = new { SandboxId = "RETAIL", UserTokens = new[] { userToken } },
        }, ct);
        var claims = xsts.RootElement.GetProperty("DisplayClaims").GetProperty("xui")[0];

        var xuid = claims.TryGetProperty("xid", out var xid) ? xid.GetString() : null;
        var gamertag = claims.TryGetProperty("gtg", out var gtg) ? gtg.GetString() : null;
        if (!long.TryParse(xuid, out _) || string.IsNullOrWhiteSpace(gamertag))
            throw new AuthenticationFailureException("Xbox gave no XUID and gamertag for the account");

        context.Identity!.AddClaim(new Claim(ClaimTypes.NameIdentifier, xuid!, ClaimValueTypes.String, context.Options.ClaimsIssuer));
        context.Identity.AddClaim(new Claim(ClaimTypes.Name, gamertag, ClaimValueTypes.String, context.Options.ClaimsIssuer));
    }

    /// <summary>A JSON request to Xbox. A refusal throws with the status and Xbox's error code only: never a token.</summary>
    private static async Task<JsonDocument> PostAsync(HttpClient client, string url, object body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            // The names as written: Xbox reads them case-sensitively
            Content = JsonContent.Create(body, options: new JsonSerializerOptions()),
        };
        request.Headers.Add("x-xbl-contract-version", "1");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        using var response = await client.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw new AuthenticationFailureException($"Xbox refused the sign-in: {(int)response.StatusCode} {XErr(text)}");
        return JsonDocument.Parse(text);
    }

    /// <summary>XSTS says why in XErr, e.g. 2148916233 for a Microsoft account with no Xbox profile.</summary>
    private static string XErr(string body)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            return json.RootElement.TryGetProperty("XErr", out var error) ? "XErr " + error.GetRawText() : "";
        }
        catch (JsonException)
        {
            return "";
        }
    }
}
