using GrifballWebApp.Domain.Players;
using Microsoft.AspNetCore.Identity;
using System.Security.Claims;
using GrifballWebApp.Application.Identity;

namespace GrifballWebApp.Server.Identity;

/// <summary>Lists, links and unlinks a user's external logins (Auth.UserLogins), the rows an external sign-in looks up.</summary>
public interface IExternalLoginService
{
    /// <returns>The user's logins and whether they have a password, or null when the user does not exist.</returns>
    Task<LinkedLoginsDto?> GetLogins(int userId);

    /// <summary>Adds an external login to the user. Refuses one that already belongs to another user.</summary>
    Task<LinkLoginResult> Link(int userId, UserLoginInfo info);

    /// <summary>Removes one of the user's external logins. The user's own removal keeps their last way to sign in; a sysadmin's may take it.</summary>
    /// <param name="userId">Whose login.</param>
    /// <param name="loginProvider">The login's provider.</param>
    /// <param name="providerKey">The login's key.</param>
    /// <param name="bySysadmin">A sysadmin's removal: even the last way to sign in goes, and a login that is the user's main Xbox or Discord
    /// account is removed with the main cleared. The user's own is refused for either (<see cref="UnlinkLoginResult.LastSignInMethod"/>,
    /// <see cref="UnlinkLoginResult.IsMain"/>).</param>
    Task<UnlinkLoginResult> Unlink(int userId, string loginProvider, string providerKey, bool bySysadmin = false);
}

public enum LinkLoginResult
{
    Linked,
    AlreadyLinked,
    LinkedToAnotherUser,
    UserNotFound,
    Failed,
}

public enum UnlinkLoginResult
{
    Removed,
    LoginNotFound,
    LastSignInMethod,
    /// <summary>It is the user's main Xbox or Discord account.</summary>
    IsMain,
    UserNotFound,
    Failed,
}

public class ExternalLoginDto
{
    public required string LoginProvider { get; set; }
    public required string ProviderKey { get; set; }
    public required string ProviderDisplayName { get; set; }
    /// <summary>The user's main Xbox or Discord account: the one the site plays, shows and matches them by.</summary>
    public bool IsMain { get; set; }
    /// <summary>It can be made the main one (an Xbox or Discord login that isn't).</summary>
    public bool CanBeMain { get; set; }
}

public class ExternalLoginKeyDto
{
    public required string LoginProvider { get; set; }
    public required string ProviderKey { get; set; }
}

public class ExternalProviderDto
{
    public required string Name { get; set; }
    public required string DisplayName { get; set; }
}

public class LinkedLoginsDto
{
    public required bool HasPassword { get; set; }
    public required List<ExternalLoginDto> Logins { get; set; }
    /// <summary>The external providers this server is configured for. Filled in by the controller.</summary>
    public List<ExternalProviderDto> Providers { get; set; } = [];
}

/// <inheritdoc/>
public class ExternalLoginService : IExternalLoginService
{
    private readonly UserManager<User> _userManager;
    private readonly IDiscordAccountLinkService _discordLinks;

    public ExternalLoginService(UserManager<User> userManager, IDiscordAccountLinkService discordLinks)
    {
        _userManager = userManager;
        _discordLinks = discordLinks;
    }

    public async Task<LinkedLoginsDto?> GetLogins(int userId)
    {
        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is null)
            return null;

        var logins = await _userManager.GetLoginsAsync(user);
        return new LinkedLoginsDto
        {
            HasPassword = await _userManager.HasPasswordAsync(user),
            Logins = logins
                .OrderBy(l => l.LoginProvider).ThenBy(l => l.ProviderKey)
                .Select(l => new ExternalLoginDto
                {
                    LoginProvider = l.LoginProvider,
                    ProviderKey = l.ProviderKey,
                    ProviderDisplayName = l.ProviderDisplayName ?? l.LoginProvider,
                    IsMain = IsMain(user, l.LoginProvider, l.ProviderKey),
                    CanBeMain = l.LoginProvider is MainAccountService.Xbox or MainAccountService.Discord && !IsMain(user, l.LoginProvider, l.ProviderKey),
                })
                .ToList(),
        };
    }

    public async Task<LinkLoginResult> Link(int userId, UserLoginInfo info)
    {
        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is null)
            return LinkLoginResult.UserNotFound;

        var owner = await _userManager.FindByLoginAsync(info.LoginProvider, info.ProviderKey);
        // A placeholder's sign-in, proven by this person: its past is theirs, and the login with it
        if (owner is { IsPlaceholderToTakeOver: true } && owner.Id != user.Id)
        {
            if (!await _discordLinks.AbsorbPlaceholderAsync(user, owner, info.LoginProvider))
                return LinkLoginResult.LinkedToAnotherUser;
            owner = await _userManager.FindByLoginAsync(info.LoginProvider, info.ProviderKey);
        }
        if (owner is not null && owner.Id != user.Id)
            return LinkLoginResult.LinkedToAnotherUser;

        if (owner is null && !(await _userManager.AddLoginAsync(user, info)).Succeeded)
            return LinkLoginResult.Failed;

        // Like a Discord sign-in: the bot's Discord link too, when the account has none and nobody else holds it
        var discordUsername = (info as ExternalLoginInfo)?.Principal.FindFirstValue(ClaimTypes.Name);
        await _discordLinks.TryLinkAsync(user, info.LoginProvider, info.ProviderKey, discordUsername);
        return owner is null ? LinkLoginResult.Linked : LinkLoginResult.AlreadyLinked;
    }

    /// <summary>Whether the login is the user's main Xbox or Discord account (the user's own rule).</summary>
    public static bool IsMain(User user, string loginProvider, string providerKey) => user.IsMainAccountLogin(loginProvider, providerKey);

    public async Task<UnlinkLoginResult> Unlink(int userId, string loginProvider, string providerKey, bool bySysadmin = false)
    {
        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is null)
            return UnlinkLoginResult.UserNotFound;

        var logins = await _userManager.GetLoginsAsync(user);
        if (!logins.Any(l => l.LoginProvider == loginProvider && l.ProviderKey == providerKey))
            return UnlinkLoginResult.LoginNotFound;

        // The user never removes their own last way to sign in: without a password, at least one other login must remain
        if (!bySysadmin && logins.Count <= 1 && !await _userManager.HasPasswordAsync(user))
            return UnlinkLoginResult.LastSignInMethod;

        // A main account is always one they can sign in with: it goes with its login (a sysadmin's call), or the login stays
        if (IsMain(user, loginProvider, providerKey))
        {
            if (!bySysadmin)
                return UnlinkLoginResult.IsMain;
            if (loginProvider == MainAccountService.Xbox)
                user.UntieXbox();
            else
                user.UnlinkDiscord();
        }

        var result = await _userManager.RemoveLoginAsync(user, loginProvider, providerKey);
        return result.Succeeded ? UnlinkLoginResult.Removed : UnlinkLoginResult.Failed;
    }
}
