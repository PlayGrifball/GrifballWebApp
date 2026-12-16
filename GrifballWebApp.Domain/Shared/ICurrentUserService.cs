using System.Security.Claims;

namespace GrifballWebApp.Domain.Shared;

/// <summary>The app user a change is made by, for the audit columns (AuditInterceptor). Implemented by the database
/// layer's CurrentUserService.</summary>
public interface ICurrentUserService
{
    void SetCurrentUserIdFromClaims(ClaimsPrincipal? user);
    void SetCurrentUserId(int userId);
    int? GetCurrentUserId();
}

/// <summary>
/// The claim types a personal access token's sign-in adds to the principal (<c>GrifballWebApp.Server.Mcp.AccessTokenAuthentication</c>),
/// named here, outside the Server project that owns the scheme, so code beyond it can name them too.
/// </summary>
public static class AccessTokenClaimTypes
{
    /// <summary>The token's own ID, never its secret.</summary>
    public const string TokenId = "grif:access_token_id";

    /// <summary>
    /// Whether <paramref name="user"/> was signed in by a personal access token, whatever its scope: the one check
    /// (<c>AccessTokenAuthentication.IsAccessToken</c> is an alias of it), instead of each caller testing the claim itself.
    /// </summary>
    public static bool IsAccessToken(ClaimsPrincipal user) => user.HasClaim(c => c.Type == TokenId);
}
