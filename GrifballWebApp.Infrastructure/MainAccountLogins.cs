using GrifballWebApp.Application.Database;
using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace GrifballWebApp.Infrastructure;

/// <summary>
/// Checks the users' rule at every save, on every context (<see cref="DatabaseProviderExtensions"/>): a user's main Xbox and Discord
/// accounts are always ones they sign in with (<see cref="User.MainAccountLogins"/>). The user keeps the rule; this only refuses
/// (<see cref="MainAccountRuleException"/>), changing nothing, a save that would break it: a main set without its login, or a login
/// deleted or moved from under the main account it signs in. Not while a merge is being undone
/// (<see cref="IApplicationDbContext.AccountRuleDeferred"/>).
/// </summary>
public sealed class MainAccountLogins : SaveChangesInterceptor
{
    public static MainAccountLogins Instance { get; } = new();

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        if (eventData.Context is { } context && Checks(context))
        {
            foreach (var (user, provider, key) in NewMains(context))
                ThrowUnlessSignedIn(user, context.Set<UserLogin>().Find(provider, key), context, provider, key);
            foreach (var login in DeletedLogins(context))
                ThrowIfMainOf(context.Set<User>().Find(login.UserId), context, login);
            foreach (var (login, from) in MovedLogins(context))
                ThrowIfMovedFromItsMain(context.Set<User>().Find(from), context.Set<User>().Find(login.UserId), context, login);
        }
        return base.SavingChanges(eventData, result);
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        if (eventData.Context is { } context && Checks(context))
        {
            foreach (var (user, provider, key) in NewMains(context))
                ThrowUnlessSignedIn(user, await context.Set<UserLogin>().FindAsync([provider, key], cancellationToken), context, provider, key);
            foreach (var login in DeletedLogins(context))
                ThrowIfMainOf(await context.Set<User>().FindAsync([login.UserId], cancellationToken), context, login);
            foreach (var (login, from) in MovedLogins(context))
                ThrowIfMovedFromItsMain(await context.Set<User>().FindAsync([from], cancellationToken),
                    await context.Set<User>().FindAsync([login.UserId], cancellationToken), context, login);
        }
        return await base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    /// <summary>A context whose model has no logins (a test's cut-down one) has no rule to keep; nor has one undoing a merge, for now.</summary>
    private static bool Checks(DbContext context)
        => context.Model.FindEntityType(typeof(UserLogin)) is not null && context is not IApplicationDbContext { AccountRuleDeferred: true };

    /// <summary>The main accounts this save gives: a new user's, and those a change of the account or the dummy flag made one. Mains
    /// the save leaves as they were are not its doing (and a change that only marks them modified, as Identity's update does, gives none).</summary>
    private static List<(User User, string Provider, string Key)> NewMains(DbContext context)
        => context.ChangeTracker.Entries<User>()
            .Where(e => e.State is EntityState.Added
                || (e.State is EntityState.Modified && (Changed(e, u => u.XboxUserID) || Changed(e, u => u.DiscordUserID) || Changed(e, u => u.IsDummyUser))))
            .SelectMany(e => e.Entity.MainAccountLogins().Select(m => (e.Entity, m.Provider, m.Key)))
            .ToList();

    private static bool Changed<T>(EntityEntry<User> entry, System.Linq.Expressions.Expression<Func<User, T>> property)
    {
        var value = entry.Property(property);
        return !Equals(value.OriginalValue, value.CurrentValue);
    }

    private static void ThrowUnlessSignedIn(User user, UserLogin? login, DbContext context, string provider, string key)
    {
        var theirs = login is not null && context.Entry(login).State is not EntityState.Deleted
            && (ReferenceEquals(login.User, user) || (login.User is null && login.UserId == user.Id));
        // A placeholder whose account someone else signs in with leaves them that sign-in
        var anothers = user.IsDummyUser && login is not null && context.Entry(login).State is not EntityState.Deleted;
        if (!theirs && !anothers)
            throw new MainAccountRuleException($"User {user.Id} would have {provider} {key} as a main account without its sign-in.");
    }

    private static List<UserLogin> DeletedLogins(DbContext context)
        => context.ChangeTracker.Entries<UserLogin>().Where(e => e.State is EntityState.Deleted).Select(e => e.Entity).ToList();

    /// <summary>The logins this save gives another user, with who had each.</summary>
    private static List<(UserLogin Login, int From)> MovedLogins(DbContext context)
        => context.ChangeTracker.Entries<UserLogin>()
            .Where(e => e.State is EntityState.Modified && e.Property(l => l.UserId).OriginalValue != e.Property(l => l.UserId).CurrentValue)
            .Select(e => (e.Entity, e.Property(l => l.UserId).OriginalValue))
            .ToList();

    /// <summary>Nor moved from under it. A login the new owner has as their main is their own account's: two users with one main account
    /// are the database's to refuse (its unique index).</summary>
    private static void ThrowIfMovedFromItsMain(User? from, User? to, DbContext context, UserLogin login)
    {
        // A placeholder's sign-in may go to a real account that proved it (User.GiveSignInTo)
        if (from is { IsDummyUser: true } && to is { IsDummyUser: false })
            return;
        if (to?.IsMainAccountLogin(login.LoginProvider, login.ProviderKey) != true)
            ThrowIfMainOf(from, context, login);
    }

    /// <summary>A login is never taken from under the main account it signs in: the main is changed or cleared first.</summary>
    private static void ThrowIfMainOf(User? owner, DbContext context, UserLogin login)
    {
        if (owner is not null && context.Entry(owner).State is not EntityState.Deleted && owner.IsMainAccountLogin(login.LoginProvider, login.ProviderKey))
            throw new MainAccountRuleException($"{login.LoginProvider} {login.ProviderKey} is the main {login.LoginProvider} account of user {owner.Id}: change or clear the main before removing or moving its login.");
    }
}

/// <summary>A save would leave a user with a main Xbox or Discord account they can't sign in with (<see cref="User.MainAccountLogins"/>).</summary>
public class MainAccountRuleException(string message) : InvalidOperationException(message);
