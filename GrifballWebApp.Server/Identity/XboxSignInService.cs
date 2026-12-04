using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Identity;
using GrifballWebApp.Domain.Players;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace GrifballWebApp.Server.Identity;

public interface IXboxSignInService
{
    /// <summary>
    /// Gets the account an Xbox sign-in signs in to ready, so the usual external sign-in finds it by the login: the one with
    /// the login already, which the account whose main Xbox account it is always has (User.MainAccountLogins);
    /// else a new one. Returns why not, or null.
    /// </summary>
    Task<string?> PrepareSignInAsync(ExternalLoginInfo info, CancellationToken ct = default);

    /// <summary>Links the Xbox sign-in to the signed-in user, as one more account they sign in with: their main one when they had
    /// none. Returns why not, or null.</summary>
    Task<XboxLinkResult> LinkAsync(int userId, UserLoginInfo info, CancellationToken ct = default);

    /// <summary>
    /// Gives a user with no Xbox account the one Discord has verified as connected to the Discord account that gave
    /// <paramref name="accessToken"/>. Returns why not, or null. It never changes the gamertag of a user who has one.
    /// <paramref name="asked"/> is false as they sign in: then claims a sysadmin rejected aren't made again.
    /// </summary>
    Task<XboxLinkResult> VerifyWithDiscordAsync(int userId, string accessToken, bool asked = true, CancellationToken ct = default);

    /// <summary>The user's gamertag, and how they can get one; null when there is no such user.</summary>
    Task<XboxVerificationDto?> StatusAsync(int userId, CancellationToken ct = default);
}

/// <summary>A user's gamertag, and the ways this server offers to get one.</summary>
public class XboxVerificationDto
{
    /// <summary>This server offers Sign in with Xbox.</summary>
    public bool Offered { get; set; }
    /// <summary>This server can also take it from the Xbox account connected to their Discord.</summary>
    public bool DiscordOffered { get; set; }
    public string? Gamertag { get; set; }
}

/// <param name="Refusal">Why it wasn't linked; null when it was.</param>
/// <param name="Conflict">Refused because another account has the login or the Xbox account.</param>
public record XboxLinkResult(string? Refusal = null, bool Conflict = false);

/// <inheritdoc/>
public partial class XboxSignInService : IXboxSignInService
{
    public const string LinkedToAnotherUser = "This Xbox account is already linked to another Grifball account. Ask an admin to merge the two accounts.";

    private readonly UserManager<User> _userManager;
    private readonly IApplicationDbContext _context;
    private readonly IXboxProofService _proofs;
    private readonly ILogger<XboxSignInService> _logger;
    private readonly IDiscordConnectionsClient _discord;

    public XboxSignInService(UserManager<User> userManager, IApplicationDbContext context, IXboxProofService proofs, ILogger<XboxSignInService> logger, IDiscordConnectionsClient discord)
    {
        _discord = discord;
        _userManager = userManager;
        _context = context;
        _proofs = proofs;
        _logger = logger;
    }

    public async Task<string?> PrepareSignInAsync(ExternalLoginInfo info, CancellationToken ct = default)
    {
        if (!long.TryParse(info.ProviderKey, out var xuid))
            return "That sign-in has no Xbox account";

        if (await _userManager.FindByLoginAsync(info.LoginProvider, info.ProviderKey) is { } known)
        {
            // A locked account is left as it is: the sign-in refuses it
            if (!await _userManager.IsLockedOutAsync(known))
                await ProveAfterSignIn(known.Id, xuid, ct);
            return null;
        }

        // No account has it as its main either: a main account is always one of its user's logins (User.MainAccountLogins)
        return await RegisterAsync(info, xuid, ct);
    }

    public async Task<XboxLinkResult> LinkAsync(int userId, UserLoginInfo info, CancellationToken ct = default)
    {
        if (!long.TryParse(info.ProviderKey, out var xuid))
            return new("That sign-in has no Xbox account");
        var owner = await _userManager.FindByLoginAsync(info.LoginProvider, info.ProviderKey);
        if (owner is not null && owner.Id != userId)
            return new(LinkedToAnotherUser, Conflict: true);

        var proof = await _proofs.Prove(userId, xuid, asked: true, ct);
        if (proof.Outcome is XboxProofOutcome.HeldByAccount or XboxProofOutcome.Refused)
            return new(proof.Refusal, proof.Outcome is XboxProofOutcome.HeldByAccount);

        // Their main account is their login already (User.MainAccountLogins): added here for one more beside the main they have
        if (owner is null && await _userManager.FindByLoginAsync(info.LoginProvider, info.ProviderKey) is null)
        {
            var user = await _userManager.FindByIdAsync(userId.ToString());
            if (user is null || !(await _userManager.AddLoginAsync(user, info)).Succeeded)
                return new("Failed to link Xbox");
        }
        return new();
    }

    public const string NoXboxConnection = "Your Discord has no verified Xbox account connected. Connect one in Discord (Settings, Connections), or sign in with Xbox instead.";
    public const string DiscordUnavailable = "Couldn't ask Discord for your connections just now. Try again in a few minutes.";

    public async Task<XboxLinkResult> VerifyWithDiscordAsync(int userId, string accessToken, bool asked = true, CancellationToken ct = default)
    {
        IReadOnlyList<DiscordXboxConnection> connections;
        LogAskingDiscord(userId, asked);
        try
        {
            connections = await _discord.VerifiedXboxesAsync(accessToken, ct);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            _logger.LogWarning(e, "Could not list the Discord connections of user {UserId}", userId);
            return new(DiscordUnavailable);
        }
        if (connections.Count == 0)
        {
            LogNoXboxConnection(userId);
            return new(NoXboxConnection);
        }

        var proof = await _proofs.ProveDiscordConnections(userId, connections, asked, ct);
        return proof.Outcome is XboxProofOutcome.Verified ? new() : new(proof.Refusal, proof.Outcome is XboxProofOutcome.HeldByAccount);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Asking Discord for the connections of user {UserId}, asked {Asked}")]
    private partial void LogAskingDiscord(int userId, bool asked);

    [LoggerMessage(Level = LogLevel.Information, Message = "Discord has no verified Xbox connection for user {UserId}")]
    private partial void LogNoXboxConnection(int userId);

    public Task<XboxVerificationDto?> StatusAsync(int userId, CancellationToken ct = default)
        => _context.Users.Where(u => u.Id == userId)
            .Select(u => new XboxVerificationDto { Gamertag = u.XboxUser != null ? u.XboxUser.Gamertag : null })
            .FirstOrDefaultAsync(ct);

    /// <summary>A user with no main Xbox account gets the one they signed in with. One that can't be given (a merge conflict) doesn't
    /// stop the sign-in.</summary>
    private async Task ProveAfterSignIn(int userId, long xuid, CancellationToken ct)
    {
        var proof = await _proofs.Prove(userId, xuid, asked: false, ct);
        if (proof.Outcome is XboxProofOutcome.HeldByAccount or XboxProofOutcome.Refused)
            _logger.LogWarning("User {UserId} signed in with Xbox but it is not their main account: {Outcome} {Reason}", userId, proof.Outcome, proof.Refusal);
    }

    /// <summary>A first Xbox sign-in: a new player named after the gamertag, with the login, and the account as their main. All or nothing.</summary>
    private async Task<string?> RegisterAsync(ExternalLoginInfo info, long xuid, CancellationToken ct)
    {
        var name = await FreeUserName(info.Principal.FindFirstValue(ClaimTypes.Name));
        await _context.StartTransactionAsync(ct);
        var user = User.Register(name);
        if (await CreateAsync(user, info) is { } failure)
        {
            await _context.RollbackTransactionAsync(ct);
            return failure;
        }

        // A refused proof has rolled the account back already
        var proof = await _proofs.Prove(user.Id, xuid, asked: true, ct);
        if (proof.Outcome is not XboxProofOutcome.Verified)
            return proof.Refusal;

        await _context.CommitTransactionAsync(ct);
        return null;
    }

    private async Task<string?> CreateAsync(User user, ExternalLoginInfo info)
    {
        if (!(await _userManager.CreateAsync(user)).Succeeded)
            return "Failed to create user account";
        if (!(await _userManager.AddToRoleAsync(user, SiteRoles.Player)).Succeeded)
            return "Failed to add role";
        return (await _userManager.AddLoginAsync(user, info)).Succeeded ? null : "Failed to add login";
    }

    /// <summary>The gamertag as a user name (the characters Identity allows), numbered when it is taken.</summary>
    private async Task<string> FreeUserName(string? gamertag)
    {
        var allowed = _userManager.Options.User.AllowedUserNameCharacters;
        var stem = new string((gamertag ?? "").Where(c => string.IsNullOrEmpty(allowed) || allowed.Contains(c)).ToArray());
        if (stem.Length == 0)
            stem = "player";
        var name = stem;
        var number = 1;
        while (await _userManager.FindByNameAsync(name) is not null)
            name = stem + ++number;
        return name;
    }
}
