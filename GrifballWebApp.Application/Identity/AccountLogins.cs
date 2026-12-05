using GrifballWebApp.Application.Database;
using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;
using System.Globalization;

namespace GrifballWebApp.Application.Identity;

/// <summary>
/// The logins table (Auth.UserLogins): whose sign-in each external account is. The rules are the users' own
/// (<see cref="User.MainAccountLogins"/>, <see cref="User.AddLogin"/>, <see cref="User.TakeLogin"/>); this loads what they need and
/// is the one place the app writes the table, but for Identity's UserManager adding and removing a user's own login.
/// </summary>
public static class AccountLogins
{
    /// <summary>The user's logins, into the user: what a change of their accounts needs, so a sign-in they have isn't added twice.</summary>
    public static Task LoadLogins(this IApplicationDbContext context, User user, CancellationToken ct = default)
        => context.UserLogins.Where(l => l.UserId == user.Id).LoadAsync(ct);

    /// <summary>The sign-in of the account, whoever has it; null when nobody does.</summary>
    public static async Task<UserLogin?> LoginOf(this IApplicationDbContext context, string loginProvider, string providerKey, CancellationToken ct = default)
        => context.UserLogins.Local.FirstOrDefault(l => l.LoginProvider == loginProvider && l.ProviderKey == providerKey)
            ?? await context.UserLogins.FirstOrDefaultAsync(l => l.LoginProvider == loginProvider && l.ProviderKey == providerKey, ct);

    /// <summary>The XUID as a login's key.</summary>
    public static string XboxKey(long xuid) => xuid.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Whether an account other than <paramref name="userId"/> (and <paramref name="besides"/>, the holder being merged in) signs in
    /// with the Xbox account. An account is someone's by a login as much as by being their main: giving it to another user would
    /// take that sign-in from them, which only a sysadmin's own tie does.
    /// </summary>
    public static Task<bool> SignsInAnotherWithXbox(this IApplicationDbContext context, long xuid, int userId, int? besides, CancellationToken ct = default)
    {
        var key = XboxKey(xuid);
        return context.UserLogins.AnyAsync(l => l.LoginProvider == User.XboxLoginProvider && l.ProviderKey == key && l.UserId != userId && l.UserId != (besides ?? userId), ct);
    }

    /// <summary>
    /// Whether a placeholder can be given the account as a main without anyone losing a sign-in: nobody else signs in with
    /// it. Loads the placeholder's logins, which the tie that follows needs.
    /// </summary>
    public static async Task<bool> CanGivePlaceholder(this IApplicationDbContext context, User placeholder, string loginProvider, long accountId, CancellationToken ct = default)
    {
        await context.LoadLogins(placeholder, ct);
        return await context.LoginOf(loginProvider, accountId.ToString(CultureInfo.InvariantCulture), ct) is not { } login || login.UserId == placeholder.Id;
    }

    /// <summary>
    /// A sysadmin gives the account to the user: whoever else signs in with it loses that sign-in to them (cleared as their main
    /// first, by the caller). The user's logins are loaded.
    /// </summary>
    public static async Task TakeSignIn(this IApplicationDbContext context, User user, string loginProvider, string providerKey, CancellationToken ct = default)
    {
        await context.LoadLogins(user, ct);
        if (await context.LoginOf(loginProvider, providerKey, ct) is { } login && login.UserId != user.Id)
        {
            var owner = await context.Users.FirstAsync(u => u.Id == login.UserId, ct);
            user.TakeLogin(login, owner);
        }
    }

    /// <summary>Gives the user a sign-in nobody has.</summary>
    public static async Task AddSignIn(this IApplicationDbContext context, int userId, string loginProvider, string providerKey, CancellationToken ct = default)
    {
        var user = await context.Users.FirstAsync(u => u.Id == userId, ct);
        await context.LoadLogins(user, ct);
        user.AddLogin(loginProvider, providerKey);
    }

    /// <summary>Nobody but <paramref name="besides"/> signs in with the account any more (a sysadmin saying it isn't theirs).</summary>
    public static async Task RemoveSignIn(this IApplicationDbContext context, string loginProvider, string providerKey, int? besides = null, CancellationToken ct = default)
    {
        if (await context.LoginOf(loginProvider, providerKey, ct) is { } login && login.UserId != besides)
            context.UserLogins.Remove(login);
    }

    /// <summary>
    /// After an undo put a merge's two users back as they were: each signs in with their main accounts again. A login of an
    /// account the undo gave back, made after the merge and still on the other user, is one the merge left that its record never
    /// had (a record from before merges recorded them): it follows the account. Returns the main accounts a real user of the two
    /// still can't sign in with.
    /// </summary>
    public static async Task<List<string>> SettleAfterUndo(this IApplicationDbContext context, IReadOnlyCollection<int> userIds, DateTime mergedAt, CancellationToken ct = default)
    {
        var users = await context.Users.Where(u => userIds.Contains(u.Id)).ToListAsync(ct);
        foreach (var user in users)
            await context.LoadLogins(user, ct);
        foreach (var holder in users)
            foreach (var (provider, key) in AccountsOf(holder))
                await ReturnSignIn(context, users, holder, provider, key, mergedAt, ct);
        await context.SaveChangesAsync(ct);

        var without = new List<string>();
        foreach (var user in users.Where(u => !u.IsDummyUser))
        {
            await context.LoadLogins(user, ct);
            without.AddRange(user.MainAccountsWithoutALogin().Select(m => $"{m.Provider} {m.Key} of user {user.Id}"));
        }
        return without;
    }

    /// <summary>The accounts a user holds as mains.</summary>
    public static IEnumerable<(string Provider, string Key)> AccountsOf(User user)
    {
        if (user.XboxUserID is long xuid)
            yield return (User.XboxLoginProvider, XboxKey(xuid));
        if (user.DiscordUserID is long discordUserID)
            yield return (User.DiscordLoginProvider, discordUserID.ToString(CultureInfo.InvariantCulture));
    }

    private static async Task ReturnSignIn(IApplicationDbContext context, List<User> users, User holder, string provider, string key, DateTime mergedAt, CancellationToken ct)
    {
        var login = await context.LoginOf(provider, key, ct);
        if (login is null)
        {
            holder.AddLogin(provider, key);
            return;
        }
        var other = users.FirstOrDefault(u => u.Id == login.UserId && u != holder);
        if (other is null || login.CreatedAt < mergedAt || other.IsMainAccountLogin(provider, key))
            return;
        holder.TakeLogin(login, other);
    }
}
