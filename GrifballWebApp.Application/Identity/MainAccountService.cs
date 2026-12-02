using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.HaloInfinite;
using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.Identity;

public interface IMainAccountService
{
    /// <summary>
    /// Makes one of the user's own logins their main Xbox or Discord account (<see cref="User.XboxUserID"/>, <see cref="User.DiscordUserID"/>):
    /// the one the site plays, shows and matches them by. Their other logins of that provider still sign them in. Returns why not, or null.
    /// </summary>
    Task<string?> SetMain(int userId, string loginProvider, string providerKey, CancellationToken ct = default);

    /// <summary>
    /// A sysadmin gives the user a login by its Xbox XUID or Discord user ID, so they can sign in with it, and makes it their main one
    /// when <paramref name="main"/>. Refused for a login another account has. Returns why not, or null.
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
    public const string MainOfAnother = "That account is the main account of another user. Merge the two, or change it there first.";

    private readonly IApplicationDbContext _context;
    private readonly IGetsertXboxUserService _xboxUsers;

    public MainAccountService(IApplicationDbContext context, IGetsertXboxUserService xboxUsers)
    {
        _context = context;
        _xboxUsers = xboxUsers;
    }

    public async Task<string?> SetMain(int userId, string loginProvider, string providerKey, CancellationToken ct = default)
    {
        if (loginProvider is not (Xbox or Discord))
            return NoMainForProvider;
        if (!long.TryParse(providerKey, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id))
            return NotAnId;
        if (!await _context.UserLogins.AnyAsync(l => l.UserId == userId && l.LoginProvider == loginProvider && l.ProviderKey == providerKey, ct))
            return NotTheirs;
        var user = await _context.Users.Include(u => u.XboxUser).FirstAsync(u => u.Id == userId, ct);
        var refusal = loginProvider == Xbox ? await MakeXboxMain(user, id, ct) : await MakeDiscordMain(user, id, ct);
        if (refusal is null)
            await _context.SaveChangesAsync(ct);
        return refusal;
    }

    public async Task<string?> AddLogin(int userId, string loginProvider, string providerKey, bool main, CancellationToken ct = default)
    {
        if (loginProvider is not (Xbox or Discord))
            return NoMainForProvider;
        providerKey = providerKey.Trim();
        if (!long.TryParse(providerKey, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id))
            return NotAnId;
        if (!await _context.Users.AnyAsync(u => u.Id == userId, ct))
            return "User not found";
        // A typo would be a sign-in for a stranger: the Xbox account has to exist
        if (loginProvider == Xbox && await XboxAccount(id, ct) is null)
            return NoSuchXbox;

        var login = await _context.UserLogins.FirstOrDefaultAsync(l => l.LoginProvider == loginProvider && l.ProviderKey == providerKey, ct);
        if (login is not null && login.UserId != userId)
            return $"That {loginProvider} account is a sign-in of another user ({login.UserId}). Merge the two, or remove it there first.";
        if (login is null)
        {
            _context.UserLogins.Add(new UserLogin { UserId = userId, LoginProvider = loginProvider, ProviderKey = providerKey, ProviderDisplayName = loginProvider });
            await _context.SaveChangesAsync(ct);
        }
        return main ? await SetMain(userId, loginProvider, providerKey, ct) : null;
    }

    private async Task<string?> MakeXboxMain(User user, long xuid, CancellationToken ct)
    {
        if (user.XboxUserID == xuid)
            return null;
        if (await XboxAccount(xuid, ct) is not { } account)
            return NoSuchXbox;
        if (await _context.Users.AnyAsync(u => u.XboxUserID == xuid && u.Id != user.Id, ct))
            return MainOfAnother;
        // Their choice of which account they play as: nothing was proven by choosing, so the old proof goes with the old account
        user.UntieXbox();
        user.TieToXbox(account);
        return null;
    }

    private async Task<string?> MakeDiscordMain(User user, long discordId, CancellationToken ct)
    {
        if (user.DiscordUserID == discordId)
            return null;
        if (await _context.Users.AnyAsync(u => u.DiscordUserID == discordId && u.Id != user.Id, ct))
            return MainOfAnother;
        if (!await _context.DiscordUsers.AnyAsync(d => d.DiscordUserID == discordId, ct))
            _context.DiscordUsers.Add(DiscordUser.FromDiscord(discordId, null));
        user.UnlinkDiscord();
        user.LinkDiscord(discordId);
        return null;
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
