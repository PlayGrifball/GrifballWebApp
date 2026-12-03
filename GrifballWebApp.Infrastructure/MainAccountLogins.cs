using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace GrifballWebApp.Infrastructure;

/// <summary>
/// Keeps the users' rule at every save, on every context (<see cref="DatabaseProviderExtensions"/>): a user's main Xbox and Discord
/// accounts are always ones they sign in with (<see cref="User.MainAccountLogins"/>). The rule is the user's own; a user can't
/// see the logins table, so this hands each user that a save changes the logins its mains need as the database has them
/// (<see cref="User.SignInWithMain"/> adds or takes them), and refuses a save that deletes or moves a login from under the main account it
/// signs in (<see cref="MainAccountRuleException"/>): so no save leaves a user with a main they can't sign in with.
/// </summary>
public sealed class MainAccountLogins : SaveChangesInterceptor
{
    public static MainAccountLogins Instance { get; } = new();

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        if (eventData.Context is { } context && HasLogins(context))
        {
            foreach (var (user, provider, key) in Mains(context))
                user.SignInWithMain(provider, key, context.Set<UserLogin>().Find(provider, key));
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
        if (eventData.Context is { } context && HasLogins(context))
        {
            foreach (var (user, provider, key) in Mains(context))
                user.SignInWithMain(provider, key, await context.Set<UserLogin>().FindAsync([provider, key], cancellationToken));
            foreach (var login in DeletedLogins(context))
                ThrowIfMainOf(await context.Set<User>().FindAsync([login.UserId], cancellationToken), context, login);
            foreach (var (login, from) in MovedLogins(context))
                ThrowIfMovedFromItsMain(await context.Set<User>().FindAsync([from], cancellationToken),
                    await context.Set<User>().FindAsync([login.UserId], cancellationToken), context, login);
        }
        return await base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    /// <summary>A context whose model has no logins (a test's cut-down one) has no rule to keep.</summary>
    private static bool HasLogins(DbContext context) => context.Model.FindEntityType(typeof(UserLogin)) is not null;

    /// <summary>The users this save may leave without a login of a main: new ones, and those whose main account or dummy flag changed.</summary>
    private static List<EntityEntry<User>> Touched(DbContext context)
        => context.ChangeTracker.Entries<User>()
            .Where(e => e.State is EntityState.Added
                || (e.State is EntityState.Modified
                    && (e.Property(u => u.XboxUserID).IsModified || e.Property(u => u.DiscordUserID).IsModified || e.Property(u => u.IsDummyUser).IsModified)))
            .ToList();

    private static List<(User User, string Provider, string Key)> Mains(DbContext context)
        => Touched(context).SelectMany(e => e.Entity.MainAccountLogins().Select(m => (e.Entity, m.Provider, m.Key))).ToList();

    private static List<UserLogin> DeletedLogins(DbContext context)
        => context.ChangeTracker.Entries<UserLogin>().Where(e => e.State is EntityState.Deleted).Select(e => e.Entity).ToList();

    /// <summary>The logins this save gives another user, with who had each.</summary>
    private static List<(UserLogin Login, int From)> MovedLogins(DbContext context)
        => context.ChangeTracker.Entries<UserLogin>()
            .Where(e => e.State is EntityState.Modified && e.Property(l => l.UserId).OriginalValue != e.Property(l => l.UserId).CurrentValue)
            .Select(e => (e.Entity, e.Property(l => l.UserId).OriginalValue))
            .ToList();

    /// <summary>Nor moved from under it. A login the new owner has as their main is the rule's own move: two users with one main account
    /// are the database's to refuse (its unique index).</summary>
    private static void ThrowIfMovedFromItsMain(User? from, User? to, DbContext context, UserLogin login)
    {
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
