using DiscordInterface.Generated;
using DiscordInterfaces;
using GrifballWebApp.Infrastructure;
using GrifballWebApp.Server.Extensions;
using GrifballWebApp.Domain.Players;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using NetCord;
using NetCord.Rest;
using System.Security.Claims;
using GrifballWebApp.Application.Profile;
using GrifballWebApp.Application.Identity;

namespace GrifballWebApp.Server.Matchmaking;

public class DiscordSetGamertag : IDiscordGamertagSetter
{
    /// <summary>What a sysadmin is told when the user's site account is linked to another Discord account already: nothing is made or saved.</summary>
    public const string TheirsLinkedToOtherDiscord = "That user's site account is linked to a different Discord account. Unlink it on the site first.";

    /// <summary>What a sysadmin is told when the Discord user has no account yet and no Discord username was given to make one with.</summary>
    public const string NeedsDiscordUsername = "No site account is linked to that Discord user yet, and making one needs their Discord username: give it too.";

    private readonly GrifballContext _context;
    private readonly UserManager<Domain.Players.User> _userManager;
    private readonly ISetGamertagService _setGamertagService;
    private readonly IUserMergeService _merges;
    public DiscordSetGamertag(
        GrifballContext context,
        UserManager<Domain.Players.User> userManager,
        ISetGamertagService setGamertagService,
        IUserMergeService merges)
    {
        _context = context;
        _userManager = userManager;
        _setGamertagService = setGamertagService;
        _merges = merges;
    }

    /// <inheritdoc/>
    public Task<string?> SetGamertagForDiscordUser(ulong discordUserId, string? discordUsername, string gamertag, CancellationToken ct = default)
        => SetFor(discordUserId, discordUsername, gamertag);

    /// <summary>
    /// The whole flow for a Discord user, as a sysadmin does it for another: their
    /// account, the one signed in on the site with their Discord, or a new one (a placeholder linked to them is merged into it), then the
    /// player's rules for the gamertag. The refusal, null when set.
    /// </summary>
    private async Task<string?> SetFor(ulong discordUserId, string? discordUsername, string gamertag)
    {
        var discordUser = await GetsertDiscordUser(discordUserId, discordUsername);
        if (discordUser is null)
            return NeedsDiscordUsername;

        // Create user account for discord user if they do not have one

        // First try to find a user setup already with a UserLogin for this account
        if (discordUser.User is null && await LinkSignedInAccount(discordUser) is { } linkRefusal)
            return linkRefusal;

        // A placeholder the archive's players lists linked to this Discord account is not one to play as: the person gets
        // their own account below, and the placeholder is merged into it (audited), its Discord link with it
        Domain.Players.User? placeholder = discordUser.User is { IsDummyUser: true } linked ? linked : null;

        // Now if still null then we truly need to create a new user account
        if ((discordUser.User is null || placeholder is not null) && await MakeAccount(discordUser, placeholder) is { } accountRefusal)
            return accountRefusal;

        return await _setGamertagService.SetGamertag(placeholder is null ? discordUser.User!.Id : (await _context.Users.Where(u => u.DiscordUserID == discordUser.DiscordUserID).Select(u => u.Id).FirstAsync()), gamertag);
    }

    /// <summary>The Discord user, added when the app hasn't seen them. Null when it hasn't and there is no username to add them with.</summary>
    private async Task<Domain.Players.DiscordUser?> GetsertDiscordUser(ulong discordUserId, string? discordUsername)
    {
        var discordUser = await _context.DiscordUsers
            .Include(x => x.User)
            .Where(x => x.DiscordUserID == (long)discordUserId)
            .FirstOrDefaultAsync();
        if (discordUser is not null)
            return discordUser;

        // Signed in on the site with this Discord account but never seen by the bot: their account names them
        var username = string.IsNullOrWhiteSpace(discordUsername)
            ? (await _userManager.FindByLoginAsync("Discord", discordUserId.ToString()))?.UserName
            : discordUsername;
        if (string.IsNullOrWhiteSpace(username))
            return null;

        discordUser = Domain.Players.DiscordUser.FromDiscord((long)discordUserId, username);
        _context.DiscordUsers.Add(discordUser);
        await _context.SaveChangesAsync();
        return discordUser;
    }

    /// <summary>The account signed in on the site with this Discord account, linked to it. The refusal when it is linked to another.</summary>
    private async Task<string?> LinkSignedInAccount(Domain.Players.DiscordUser discordUser)
    {
        var acct = await _userManager.FindByLoginAsync("Discord", discordUser.DiscordUserID.ToString());
        if (acct is not null)
        {
            await _context.LoadLogins(acct);
            if (LinkOrRefuse(acct, discordUser) is { } refusal)
                return refusal;
            await _context.SaveChangesAsync();
        }
        return null;
    }

    /// <summary>
    /// The Discord user's own account: the one signed in on the site with it, or a new one; a placeholder they were linked
    /// to is merged into it. The refusal when it can't be made or joined.
    /// </summary>
    private async Task<string?> MakeAccount(Domain.Players.DiscordUser discordUser, Domain.Players.User? placeholder)
    {
        var newUser = Domain.Players.User.Register(discordUser.DiscordUsername); // Need to avoid conflicts
        if (placeholder is null)
            newUser.LinkDiscord(discordUser); // a new account has no other Discord to be linked to
        // Signed in on the site with this Discord account already: that account is theirs
        var found = placeholder is null ? null : await _userManager.FindByLoginAsync("Discord", discordUser.DiscordUserID.ToString());
        var signedIn = found is { IsDummyUser: false } ? found : null; // the placeholder's own login is no sign-in of theirs yet
        if (signedIn is not null)
            newUser = signedIn;
        else if (await CreateAccount(newUser, discordUser) is { } failure)
            return failure;

        // TODO: We need visibility on external auth in admin panel
        return placeholder is null ? null : await MergePlaceholder(newUser, placeholder);
    }

    /// <summary>Joins the placeholder's records into the account. The refusal when they conflict.</summary>
    private async Task<string?> MergePlaceholder(Domain.Players.User newUser, Domain.Players.User placeholder)
    {
        try
        {
            await _merges.Merge(newUser.Id, placeholder.Id, MergeOptions.For(MergeTrigger.DiscordMatch, "Discord set gamertag by a sysadmin", newUser.Id));
            return null;
        }
        catch (MergeConflictException e)
        {
            await GiveTheDiscordSignIn(placeholder, newUser);
            return "Their account was made, but their past records could not be joined to it: "
                + e.Message + " Merge them on the site.";
        }
    }

    /// <summary>The account just made keeps a way in: the Discord sign-in the placeholder held is theirs, though its records
    /// couldn't be joined.</summary>
    private async Task GiveTheDiscordSignIn(Domain.Players.User placeholder, Domain.Players.User newUser)
    {
        var key = placeholder.DiscordUserID?.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (key is null || await _context.LoginOf(Domain.Players.User.DiscordLoginProvider, key) is not { } login || login.UserId != placeholder.Id)
            return;
        await _context.LoadLogins(placeholder);
        await _context.LoadLogins(newUser);
        placeholder.GiveSignInTo(login, newUser);
        await _context.SaveChangesAsync();
    }

    /// <summary>A new account for the Discord user, a Player, signed in with their Discord. The refusal when it can't be made.</summary>
    private async Task<string?> CreateAccount(Domain.Players.User newUser, Domain.Players.DiscordUser discordUser)
    {
        var result = await _userManager.CreateAsync(newUser);
        if (!result.Succeeded)
            return "Failed to create user account";
        // Every account plays, as with sign-up: without the role the website's signup form and profile are forbidden.
        await _userManager.AddToRoleAsync(newUser, "Player");

        // Linked, they sign in with it already; while a placeholder still holds it, the sign-in comes first and the merge brings the link
        if (newUser.DiscordUserID is null && await _userManager.FindByLoginAsync("Discord", discordUser.DiscordUserID.ToString()) is null)
            await _userManager.AddLoginAsync(newUser, new UserLoginInfo("Discord", discordUser.DiscordUserID.ToString(), "Discord"));

        // Add claims
        await _userManager.AddClaimsAsync(newUser, new[]
        {
            new Claim("http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier", discordUser.DiscordUserID.ToString()),
            new Claim("http://schemas.xmlsoap.org/ws/2005/05/identity/claims/name", discordUser.DiscordUsername),
        });
        return null;
    }

    /// <summary>Links <paramref name="user"/> to the Discord account (<see cref="Domain.Players.User.LinkDiscord(Domain.Players.DiscordUser)"/>); when it is
    /// linked to another already, the refusal (<see cref="TheirsLinkedToOtherDiscord"/>).</summary>
    private static string? LinkOrRefuse(Domain.Players.User user, Domain.Players.DiscordUser discordUser)
        => user.LinkDiscord(discordUser) is DiscordLinking.LinkedToOther ? TheirsLinkedToOtherDiscord : null;
}
