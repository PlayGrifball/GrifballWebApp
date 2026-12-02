using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.HaloInfinite;
using GrifballWebApp.Application.Profile;
using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;
using System.Globalization;

namespace GrifballWebApp.Application.Identity;

public interface IMainAccountService
{
    /// <summary>
    /// Makes one of the user's own logins their main Xbox or Discord account (<see cref="User.XboxUserID"/>, <see cref="User.DiscordUserID"/>):
    /// the one the site plays, shows and matches them by. Their other logins of that provider still sign them in. A placeholder of
    /// the import that holds the account is merged into them. All or nothing. Returns why not, or null.
    /// </summary>
    Task<string?> SetMain(int userId, string loginProvider, string providerKey, CancellationToken ct = default);

    /// <summary>
    /// A sysadmin gives the user a login by its Xbox XUID or Discord user ID, so they can sign in with it, and makes it their main one
    /// when <paramref name="main"/>. Refused for a login another account has. All or nothing: a main that is refused adds no login.
    /// Returns why not, or null.
    /// </summary>
    Task<string?> AddLogin(int userId, string loginProvider, string providerKey, bool main, CancellationToken ct = default);
}

/// <inheritdoc/>
public class MainAccountService : IMainAccountService
{
    public const string Xbox = User.XboxLoginProvider;
    public const string Discord = User.DiscordLoginProvider;
    public const string NotTheirs = "That sign-in isn't linked to this account.";
    public const string NoMainForProvider = "Only an Xbox or a Discord account can be a main account.";
    public const string NotAnId = "Give the account's numeric ID: an Xbox XUID or a Discord user ID.";
    public const string NoSuchXbox = "No Xbox account has that XUID, or it couldn't be looked up just now.";
    public const string MainOfAnother = "That account is the main one of another user. Merge the two, or change it there first.";

    private readonly IApplicationDbContext _context;
    private readonly IGetsertXboxUserService _xboxUsers;
    private readonly IUserMergeService _merges;

    public MainAccountService(IApplicationDbContext context, IGetsertXboxUserService xboxUsers, IUserMergeService merges)
    {
        _context = context;
        _xboxUsers = xboxUsers;
        _merges = merges;
    }

    public async Task<string?> SetMain(int userId, string loginProvider, string providerKey, CancellationToken ct = default)
    {
        if (loginProvider is not (Xbox or Discord))
            return NoMainForProvider;
        if (!TryParseId(providerKey, out var id))
            return NotAnId;
        await _context.StartTransactionAsync(ct);
        return await Finish(await SetMainInTransaction(userId, loginProvider, id, ct), ct);
    }

    public async Task<string?> AddLogin(int userId, string loginProvider, string providerKey, bool main, CancellationToken ct = default)
    {
        if (loginProvider is not (Xbox or Discord))
            return NoMainForProvider;
        if (!TryParseId(providerKey.Trim(), out var id))
            return NotAnId;
        // The key as the sign-in gives it: a number written any other way (leading zeros) would never be found
        var key = Key(id);
        if (!await _context.Users.AnyAsync(u => u.Id == userId, ct))
            return "User not found";
        // A typo would be a sign-in for a stranger: the Xbox account has to exist
        if (loginProvider == Xbox && await XboxAccount(id, ct) is null)
            return NoSuchXbox;

        await _context.StartTransactionAsync(ct);
        var login = await _context.UserLogins.FirstOrDefaultAsync(l => l.LoginProvider == loginProvider && l.ProviderKey == key, ct);
        if (login is not null && login.UserId != userId)
            return await Finish($"That {loginProvider} account is a sign-in of another user ({login.UserId}). Merge the two, or remove it there first.", ct);
        if (login is null)
        {
            _context.UserLogins.Add(new UserLogin { UserId = userId, LoginProvider = loginProvider, ProviderKey = key, ProviderDisplayName = loginProvider });
            await _context.SaveChangesAsync(ct);
        }
        return await Finish(main ? await SetMainInTransaction(userId, loginProvider, id, ct) : null, ct);
    }

    private static bool TryParseId(string text, out long id) => long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out id);

    private static string Key(long id) => id.ToString(CultureInfo.InvariantCulture);

    /// <summary>Done: saved and committed, or (refused) rolled back with what was changed forgotten, so no later save writes it.</summary>
    private async Task<string?> Finish(string? refusal, CancellationToken ct)
    {
        if (refusal is null)
        {
            await _context.SaveChangesAsync(ct);
            await _context.CommitTransactionAsync(ct);
            return null;
        }
        try
        {
            await _context.RollbackTransactionAsync(ct);
        }
        catch (InvalidOperationException)
        {
            // A merge that failed rolled back already
        }
        _context.ChangeTracker.Clear();
        return refusal;
    }

    private async Task<string?> SetMainInTransaction(int userId, string loginProvider, long id, CancellationToken ct)
    {
        var key = Key(id);
        if (!await _context.UserLogins.AnyAsync(l => l.UserId == userId && l.LoginProvider == loginProvider && l.ProviderKey == key, ct))
            return NotTheirs;
        var user = await _context.Users.Include(u => u.XboxUser).FirstAsync(u => u.Id == userId, ct);
        return loginProvider == Xbox ? await MakeXboxMain(user, id, ct) : await MakeDiscordMain(user, id, ct);
    }

    // The login is the user's, so the account is no other real user's main (a main account is always one of its own user's logins):
    // only a placeholder of the import, which has no logins, may hold it
    private async Task<string?> MakeXboxMain(User user, long xuid, CancellationToken ct)
    {
        if (user.XboxUserID == xuid)
            return null;
        if (await XboxAccount(xuid, ct) is not { } account)
            return NoSuchXbox;
        var placeholder = await _context.Users.FirstOrDefaultAsync(u => u.XboxUserID == xuid && u.IsDummyUser, ct);
        // Their choice of which account they play as: nothing was proven by choosing, so the old proof goes with the old account,
        // which stays one they sign in with
        user.UntieXbox(staysALogin: true);
        if (placeholder is not null)
            return await TakeFromPlaceholder(user, placeholder, MergeTrigger.XboxPlaceholder, $"main Xbox account {account.Gamertag}", ct);
        return user.TieToXbox(account) is XboxTie.Tied ? null : MainOfAnother;
    }

    private async Task<string?> MakeDiscordMain(User user, long discordId, CancellationToken ct)
    {
        if (user.DiscordUserID == discordId)
            return null;
        var placeholder = await _context.Users.FirstOrDefaultAsync(u => u.DiscordUserID == discordId && u.IsDummyUser, ct);
        if (!await _context.DiscordUsers.AnyAsync(d => d.DiscordUserID == discordId, ct))
            _context.DiscordUsers.Add(DiscordUser.FromDiscord(discordId, null));
        user.UnlinkDiscord();
        if (placeholder is not null)
            return await TakeFromPlaceholder(user, placeholder, MergeTrigger.DiscordMatch, "main Discord account", ct);
        user.LinkDiscord(discordId);
        return null;
    }

    /// <summary>The placeholder holding the account is this person's past: merged into them, the account with it (audited).</summary>
    private async Task<string?> TakeFromPlaceholder(User user, User placeholder, MergeTrigger trigger, string reason, CancellationToken ct)
    {
        try
        {
            await _merges.Merge(user.Id, placeholder.Id, MergeOptions.For(trigger, reason), ct);
            return null;
        }
        catch (MergeConflictException e)
        {
            return "A placeholder account of past seasons holds that account and could not be merged into this one: " + e.Message;
        }
        catch (MergeDeniedToAccessTokenException e)
        {
            return e.Message;
        }
    }

    private async Task<XboxUser?> XboxAccount(long xuid, CancellationToken ct)
    {
        try
        {
            return await _xboxUsers.GetsertXboxUserByXuid(xuid, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return null;
        }
    }
}
