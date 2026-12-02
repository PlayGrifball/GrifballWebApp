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
    /// the login already; else the one tied to the XUID, typed or proven, whatever other ways in it has; else a new one. Returns
    /// why not, or null.
    /// </summary>
    Task<string?> PrepareSignInAsync(ExternalLoginInfo info, CancellationToken ct = default);

    /// <summary>Links the Xbox sign-in to the signed-in user, verifying the account. Returns why not, or null.</summary>
    Task<XboxLinkResult> LinkAsync(int userId, UserLoginInfo info, CancellationToken ct = default);

    /// <summary>
    /// Proves the user's Xbox account from the Xbox connection Discord has verified on the Discord account that gave
    /// <paramref name="accessToken"/>. Returns why not, or null. With replacesATiedAccount false (a proof made as they sign in,
    /// unasked) it never swaps the gamertag they have for another.
    /// </summary>
    Task<XboxLinkResult> VerifyWithDiscordAsync(int userId, string accessToken, bool replacesATiedAccount = true, CancellationToken ct = default);

    /// <summary>The user's gamertag and whether its Xbox account is proven theirs; null when there is no such user.</summary>
    Task<XboxVerificationDto?> StatusAsync(int userId, CancellationToken ct = default);
}

/// <summary>Whether a user's Xbox account is verified.</summary>
public class XboxVerificationDto
{
    /// <summary>This server offers Sign in with Xbox, the way to verify.</summary>
    public bool Offered { get; set; }
    /// <summary>This server can also prove it from the Xbox account connected to their Discord.</summary>
    public bool DiscordOffered { get; set; }
    public string? Gamertag { get; set; }
    /// <summary>How it was proven; null while unverified.</summary>
    public XboxProof? Proof { get; set; }
}

/// <param name="Refusal">Why it wasn't linked; null when it was.</param>
/// <param name="Conflict">Refused because another account has the login or the Xbox account.</param>
public record XboxLinkResult(string? Refusal = null, bool Conflict = false);

/// <inheritdoc/>
public class XboxSignInService : IXboxSignInService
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

        var holder = await _context.Users.FirstOrDefaultAsync(u => u.XboxUserID == xuid && !u.IsDummyUser, ct);
        if (holder is not null)
        {
            // Whatever other ways in it has: a gamertag typed onto it counts, as the Discord account the bot linked does (owner, 2026-12-02)
            if (await _userManager.IsLockedOutAsync(holder))
                return "Locked";
            if (!(await _userManager.AddLoginAsync(holder, info)).Succeeded)
                return "Failed to add the Xbox login to your existing account";
            await ProveAfterSignIn(holder.Id, xuid, ct);
            return null;
        }

        return await RegisterAsync(info, xuid, ct);
    }

    public async Task<XboxLinkResult> LinkAsync(int userId, UserLoginInfo info, CancellationToken ct = default)
    {
        if (!long.TryParse(info.ProviderKey, out var xuid))
            return new("That sign-in has no Xbox account");
        var owner = await _userManager.FindByLoginAsync(info.LoginProvider, info.ProviderKey);
        if (owner is not null && owner.Id != userId)
            return new(LinkedToAnotherUser, Conflict: true);

        var proof = await _proofs.Prove(userId, xuid, XboxProof.XboxSignIn, replacesATiedAccount: true, ct);
        if (proof.Outcome is not XboxProofOutcome.Verified)
            return new(proof.Refusal, proof.Outcome is XboxProofOutcome.HeldByAccount or XboxProofOutcome.OtherAccountVerified);

        if (owner is null)
        {
            var user = await _userManager.FindByIdAsync(userId.ToString());
            if (user is null || !(await _userManager.AddLoginAsync(user, info)).Succeeded)
                return new("Failed to link Xbox");
        }
        return new();
    }

    public const string NoXboxConnection = "Your Discord has no verified Xbox account connected. Connect one in Discord (Settings, Connections), or sign in with Xbox instead.";
    public const string DiscordUnavailable = "Couldn't ask Discord for your connections just now. Try again in a few minutes.";

    public async Task<XboxLinkResult> VerifyWithDiscordAsync(int userId, string accessToken, bool replacesATiedAccount = true, CancellationToken ct = default)
    {
        DiscordXboxConnection? connection;
        try
        {
            connection = await _discord.VerifiedXboxAsync(accessToken, ct);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            _logger.LogWarning(e, "Could not list the Discord connections of user {UserId}", userId);
            return new(DiscordUnavailable);
        }
        if (connection is null)
            return new(NoXboxConnection);

        var proof = await _proofs.ProveDiscordConnection(userId, connection.Id, connection.Name, replacesATiedAccount, ct);
        return proof.Outcome is XboxProofOutcome.Verified
            ? new()
            : new(proof.Refusal, proof.Outcome is XboxProofOutcome.HeldByAccount or XboxProofOutcome.OtherAccountVerified);
    }

    public Task<XboxVerificationDto?> StatusAsync(int userId, CancellationToken ct = default)
        => _context.Users.Where(u => u.Id == userId)
            .Select(u => new XboxVerificationDto { Gamertag = u.XboxUser != null ? u.XboxUser.Gamertag : null, Proof = u.XboxVerification })
            .FirstOrDefaultAsync(ct);

    /// <summary>The proof a sign-in brings. One that can't be recorded (a merge conflict) doesn't stop the sign-in.</summary>
    private async Task ProveAfterSignIn(int userId, long xuid, CancellationToken ct)
    {
        // Unasked: it never swaps a gamertag they have (a sysadmin's change, say) for the login's
        var proof = await _proofs.Prove(userId, xuid, XboxProof.XboxSignIn, replacesATiedAccount: false, ct);
        if (proof.Outcome is not XboxProofOutcome.Verified)
            _logger.LogWarning("User {UserId} signed in with Xbox but was not verified: {Outcome} {Reason}", userId, proof.Outcome, proof.Refusal);
    }

    /// <summary>A first Xbox sign-in: a new player named after the gamertag, with the login, verified. All or nothing.</summary>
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
        var proof = await _proofs.Prove(user.Id, xuid, XboxProof.XboxSignIn, replacesATiedAccount: true, ct);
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
