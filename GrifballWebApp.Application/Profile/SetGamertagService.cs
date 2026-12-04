using GrifballWebApp.Application.Database;
using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;
using GrifballWebApp.Application.HaloInfinite;
using GrifballWebApp.Application.Historical;
using GrifballWebApp.Application.Identity;

namespace GrifballWebApp.Application.Profile;

public interface ISetGamertagService
{
    Task<string?> SetGamertag(int userID, string gamertag, CancellationToken ct = default);
}

/// <summary>
/// Sets the gamertag of a Discord user a sysadmin names: their site account, the one signed in
/// with their Discord, or a new one made for them (a placeholder linked to them is merged into it), then the player's rules. The Discord host
/// has it; any other host refuses.
/// </summary>
public interface IDiscordGamertagSetter
{
    /// <param name="discordUserId">The Discord user.</param>
    /// <param name="discordUsername">Needed only when the user has no account yet: the new account is named after it.</param>
    /// <param name="gamertag">The Xbox gamertag to set.</param>
    /// <param name="ct">Cancels the work.</param>
    /// <returns>The refusal, null when it is set.</returns>
    Task<string?> SetGamertagForDiscordUser(ulong discordUserId, string? discordUsername, string gamertag, CancellationToken ct = default);
}

/// <summary>The setter of a host that runs no Discord bot.</summary>
public sealed class NoDiscordGamertagSetter : IDiscordGamertagSetter
{
    public const string Refusal = "Only the Discord bot makes an account for a Discord user: name the user by their site user ID, or do it in Discord.";

    public Task<string?> SetGamertagForDiscordUser(ulong discordUserId, string? discordUsername, string gamertag, CancellationToken ct = default)
        => Task.FromResult<string?>(Refusal);
}

public class SetGamertagService : ISetGamertagService
{
    private const string AttachedToAUser = "That gamertag is already attached to a user. Contact sysadmin if you believe this is incorrect";

    /// <summary>Whether another account signs in with the Xbox account beside its main: it is theirs. A placeholder holding it as its
    /// main is merged in, its logins with it.</summary>
    private Task<bool> IsAnothersSignIn(XboxUser xboxUser, int userID, CancellationToken ct)
        => _context.SignsInAnotherWithXbox(xboxUser.XboxUserID, userID, xboxUser.User is { IsDummyUser: true } placeholder ? placeholder.Id : null, ct);

    private readonly IApplicationDbContext _context;
    private readonly IGetsertXboxUserService _getsertXboxUserService;
    private readonly IUserMergeService _userMergeService;
    private readonly GamertagMatching _matching;
    public SetGamertagService(IApplicationDbContext context, IGetsertXboxUserService getsertXboxUserService, IUserMergeService userMergeService, GamertagMatching matching)
    {
        _context = context;
        _getsertXboxUserService = getsertXboxUserService;
        _userMergeService = userMergeService;
        _matching = matching;
    }

    public async Task<string?> SetGamertag(int userID, string gamertag, CancellationToken ct = default)
    {
        await _context.StartTransactionAsync(ct);

        var user = await _context.Users
            .Include(x => x.XboxUser)
            .Where(x => x.Id == userID)
            .FirstOrDefaultAsync(ct);

        if (user is null)
        {
            await _context.RollbackTransactionAsync(ct);
            return "User does not exist";
        }

        // Before the lookup, which may call Halo: a user with a gamertag is refused whatever they asked for
        if (user.XboxUserID is not null)
        {
            await _context.RollbackTransactionAsync(ct);
            return "Gamertag is already set for this user. Contact sysadmin if it needs to be changed";
        }

        var (xboxUser, result) = await _getsertXboxUserService.GetsertXboxUserByGamertag(gamertag, ct);

        if (xboxUser is null)
        {
            await _context.RollbackTransactionAsync(ct);
            return "Failed to set gamertag, reason: " + result;
        }

        if (xboxUser.User is not { IsDummyUser: false } && await IsAnothersSignIn(xboxUser, userID, ct))
        {
            await _context.RollbackTransactionAsync(ct);
            return AttachedToAUser;
        }

        await _context.LoadLogins(user, ct);

        // Nobody holds it: simply take the gamertag. Refused when someone else holds it, or the user was given one during
        // the lookup (a race)
        var tie = user.TieToXbox(xboxUser);
        if (tie is XboxTie.AlreadyTied or XboxTie.TiedToOther)
        {
            await _context.RollbackTransactionAsync(ct);
            return "Gamertag is already set for this user. Contact sysadmin if it needs to be changed";
        }

        if (tie is XboxTie.HeldByOther) // Must check if this is a dummy account
        {
            var existingUser = xboxUser.User!;

            if (existingUser.IsDummyUser is false)
            {
                await _context.RollbackTransactionAsync(ct);
                return AttachedToAUser;
            }

            try
            {
                // The placeholder holding the XUID (the import tied it to the account) is merged, the XUID with it
                await _userMergeService.Merge(userID, existingUser.Id, MergeOptions.For(MergeTrigger.SetGamertag, $"set gamertag {xboxUser.Gamertag}", userID), ct);
            }
            catch (MergeConflictException e)
            {
                await _context.RollbackTransactionAsync(ct);
                return "That gamertag's placeholder account could not be merged into yours: " + e.Message + " Contact a commissioner.";
            }
            catch (MergeDeniedToAccessTokenException e)
            {
                await _context.RollbackTransactionAsync(ct);
                return e.Message;
            }
        }

        // The user owns the XUID now, either way: the account's past gamertags' placeholders follow
        var error = await PastGamertagPlaceholders.Reconcile(_context, _matching, _userMergeService, userID, xboxUser, MergeTrigger.SetGamertag, ct);
        if (error is not null)
        {
            await _context.RollbackTransactionAsync(ct);
            return error;
        }

        await _context.SaveChangesAsync(ct);
        await _context.CommitTransactionAsync(ct);

        return null; // Success, no error message
    }
}
