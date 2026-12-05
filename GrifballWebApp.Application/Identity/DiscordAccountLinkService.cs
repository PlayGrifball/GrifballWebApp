using GrifballWebApp.Application.Database;
using GrifballWebApp.Domain.Archive;
using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;
using GrifballWebApp.Application.Profile;

namespace GrifballWebApp.Application.Identity;

/// <summary>
/// Ties "Sign in with Discord" to the bot's Discord link (<see cref="User.DiscordUserID"/>, a <see cref="DiscordUser"/> row).
/// The two record the same Discord account: the login's provider key is the Discord user id the bot knows the player by.
/// </summary>
public interface IDiscordAccountLinkService
{
    /// <summary>The user the bot has already linked to this Discord login's id, or null (also for another provider).</summary>
    Task<User?> FindBotLinkedUserAsync(string loginProvider, string providerKey, CancellationToken ct = default);

    /// <summary>
    /// Links the user to the Discord account of this login: sets <see cref="User.DiscordUserID"/>, creating the
    /// <see cref="DiscordUser"/> row when the bot has not seen this id yet, and refreshes its username from the sign-in.
    /// Never moves a link: a user already linked to another Discord id, or an id already linked to another user, is left alone.
    /// Throws when the save fails (e.g. a concurrent sign-in created the same row); see <see cref="TryLinkAsync"/>.
    /// </summary>
    Task<DiscordLinkResult> LinkAsync(User user, string loginProvider, string providerKey, string? discordUsername, CancellationToken ct = default);

    /// <summary>
    /// A signed-in person proved the sign-in a placeholder holds: the placeholder is merged into them (audited), the login
    /// with it, their own main accounts kept. False when only a sysadmin may (locked, staff roles, or the records conflict).
    /// </summary>
    Task<bool> AbsorbPlaceholderAsync(User user, User placeholder, string loginProvider, CancellationToken ct = default);

    /// <summary><see cref="LinkAsync"/> for a backfill that must not stop a sign-in: a failed save is logged and undone.</summary>
    Task<DiscordLinkResult> TryLinkAsync(User user, string loginProvider, string providerKey, string? discordUsername, CancellationToken ct = default);

    /// <summary>Runs <paramref name="work"/> in one database transaction: committed when it returns true, rolled back otherwise.</summary>
    Task<bool> InTransactionAsync(Func<Task<bool>> work, CancellationToken ct = default);
}

public enum DiscordLinkResult
{
    /// <summary>The login is not a Discord login with a numeric id.</summary>
    NotDiscord,
    Linked,
    /// <summary>The user was already linked to this id (its username may have been refreshed).</summary>
    AlreadyLinked,
    /// <summary>The user is linked to a different Discord id; nothing changed.</summary>
    UserLinkedToOtherDiscord,
    /// <summary>Another user holds this Discord id; nothing changed.</summary>
    DiscordLinkedToAnotherUser,
    /// <summary>The save failed (<see cref="IDiscordAccountLinkService.TryLinkAsync"/> only); nothing changed.</summary>
    Failed,
}

/// <inheritdoc/>
public class DiscordAccountLinkService : IDiscordAccountLinkService
{
    public const string DiscordProvider = "Discord";

    private readonly IApplicationDbContext _context;
    private readonly ILogger<DiscordAccountLinkService> _logger;
    private readonly IUserMergeService _merges;

    private readonly TimeProvider _time;

    public DiscordAccountLinkService(IApplicationDbContext context, ILogger<DiscordAccountLinkService> logger, IUserMergeService merges, TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        _context = context;
        _logger = logger;
        _merges = merges;
    }

    public static bool TryGetDiscordUserId(string loginProvider, string providerKey, out long discordUserId)
    {
        discordUserId = 0;
        return loginProvider == DiscordProvider && long.TryParse(providerKey, out discordUserId);
    }

    /// <summary>The real user the bot links to the id, who has no login for it yet. A placeholder holding it has the login
    /// itself, and the sign-in takes it over.</summary>
    public async Task<User?> FindBotLinkedUserAsync(string loginProvider, string providerKey, CancellationToken ct = default)
    {
        if (!TryGetDiscordUserId(loginProvider, providerKey, out var discordUserId))
            return null;
        return await _context.Users.FirstOrDefaultAsync(u => u.DiscordUserID == discordUserId && !u.IsDummyUser, ct);
    }

    public async Task<DiscordLinkResult> LinkAsync(User user, string loginProvider, string providerKey, string? discordUsername, CancellationToken ct = default)
    {
        if (!TryGetDiscordUserId(loginProvider, providerKey, out var discordUserId))
            return DiscordLinkResult.NotDiscord;

        // The archive linked this Discord account to a placeholder: it is this person's, merged into them (audited)
        var mergedPlaceholder = false;
        if (user.DiscordUserID is null && !user.IsDummyUser
            && await _context.Users.FirstOrDefaultAsync(u => u.DiscordUserID == discordUserId && u.IsDummyUser && u.Id != user.Id, ct) is { } placeholder)
        {
            try
            {
                await _merges.Merge(user.Id, placeholder.Id, MergeOptions.For(MergeTrigger.DiscordMatch, "Discord sign-in", user.Id), ct);
                mergedPlaceholder = true;
            }
            catch (MergeConflictException e)
            {
                // A sysadmin settles it; the person signs in meanwhile
                _logger.LogWarning("Placeholder {PlaceholderId} with Discord user {DiscordUserId} could not be merged into {UserId}: {Reason}", placeholder.Id, discordUserId, user.Id, e.Message);
                var gamertag = User.PlaceholderGamertagOf(placeholder.UserName) ?? placeholder.DisplayName ?? placeholder.Id.ToString();
                await new Historical.GamertagMatching(_context).ClaimForUserAsync(GamertagClaimKind.DiscordMatch, user.Id, user.XboxUserID, gamertag, placeholder.Id, evenIfRejected: false, ct);
                await _context.SaveChangesAsync(ct);
                return DiscordLinkResult.DiscordLinkedToAnotherUser;
            }
        }

        // A user linked already goes to the link: the same account again, or refused below for another one
        if (user.DiscordUserID is null && await _context.Users.AnyAsync(u => u.DiscordUserID == discordUserId && u.Id != user.Id, ct))
            return DiscordLinkResult.DiscordLinkedToAnotherUser;

        // Refused for a user linked to another account (and nothing was merged: only an unlinked user merges a placeholder)
        await _context.LoadLogins(user, ct);
        var linking = user.LinkDiscord(discordUserId);
        if (linking is DiscordLinking.LinkedToOther)
            return DiscordLinkResult.UserLinkedToOtherDiscord;

        // Like the bot (MessageCreateHandler, DiscordSetGamertag): the Discord username, which the sign-in's name claim carries.
        var discordUser = await _context.DiscordUsers.FirstOrDefaultAsync(d => d.DiscordUserID == discordUserId, ct);
        if (discordUser is null)
            _context.DiscordUsers.Add(DiscordUser.FromDiscord(discordUserId, discordUsername));
        else
            // The bot only adds rows, never renames them; a sign-in is a fresh word from Discord.
            discordUser.Rename(discordUsername);

        await _context.SaveChangesAsync(ct);
        return linking is DiscordLinking.AlreadyLinked && !mergedPlaceholder ? DiscordLinkResult.AlreadyLinked : DiscordLinkResult.Linked;
    }

    public async Task<bool> AbsorbPlaceholderAsync(User user, User placeholder, string loginProvider, CancellationToken ct = default)
    {
        if (user.IsDummyUser || !placeholder.IsPlaceholderToTakeOver || user.Id == placeholder.Id)
            return false;
        // A locked placeholder, or one with roles of its own, is a sysadmin's to merge
        if (placeholder.LockoutEnd > _time.GetUtcNow()
            || await _context.UserRoles.AnyAsync(r => r.UserId == placeholder.Id && r.Role.Name != SiteRoles.Player, ct))
            return false;
        // Their main accounts stay theirs: the placeholder's come only where they have none, else as sign-ins beside them
        var options = MergeOptions.For(MergeTrigger.DiscordMatch, $"linked its {loginProvider} sign-in", user.Id);
        options.TransferDiscord = user.DiscordUserID is null;
        options.TransferXbox = user.XboxUserID is null;
        // Only what comes as a main brings its sign-in: the placeholder's other logins were never proved, and go with it
        options.TransferLogins = false;
        try
        {
            await _merges.Merge(user.Id, placeholder.Id, options, ct);
            return true;
        }
        catch (MergeConflictException e)
        {
            _logger.LogWarning("Placeholder {PlaceholderId} could not be merged into {UserId} as they linked its sign-in: {Reason}", placeholder.Id, user.Id, e.Message);
            return false;
        }
    }

    public async Task<DiscordLinkResult> TryLinkAsync(User user, string loginProvider, string providerKey, string? discordUsername, CancellationToken ct = default)
    {
        try
        {
            return await LinkAsync(user, loginProvider, providerKey, discordUsername, ct);
        }
        catch (DbUpdateException ex)
        {
            _logger.LogWarning(ex, "Could not link user {UserId} to Discord user {DiscordUserId}", user.Id, providerKey);
            // Undo the pending changes so the next save (e.g. the sign-in itself) does not retry them.
            foreach (var entry in _context.ChangeTracker.Entries().Where(e => e.State is EntityState.Added or EntityState.Modified).ToList())
            {
                if (entry.State == EntityState.Added)
                {
                    entry.State = EntityState.Detached;
                }
                else
                {
                    entry.CurrentValues.SetValues(entry.OriginalValues);
                    entry.State = EntityState.Unchanged;
                }
            }
            return DiscordLinkResult.Failed;
        }
    }

    public async Task<bool> InTransactionAsync(Func<Task<bool>> work, CancellationToken ct = default)
    {
        await _context.StartTransactionAsync(ct);
        bool ok;
        try
        {
            ok = await work();
        }
        catch
        {
            await _context.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }

        if (ok)
            await _context.CommitTransactionAsync(ct);
        else
            await _context.RollbackTransactionAsync(ct);
        return ok;
    }
}
