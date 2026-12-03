using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Profile;
using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.Identity;

/// <param name="OtherUserID">The other account, which a merge removes.</param>
/// <param name="Name">What it is shown as: its gamertag, Discord name or display name, never its login name.</param>
/// <param name="Refusal">Why only a sysadmin can merge the two; null when the person can.</param>
public record SelfMergeOffer(int OtherUserID, string Name, string? Refusal);

public interface ISelfMergeService
{
    /// <summary>
    /// What a person gets when the external sign-in they proved (<paramref name="loginProvider"/>) belongs to another
    /// account than the one they are signed in to: the offer to merge it into this one. Null when no other account has it.
    /// </summary>
    Task<SelfMergeOffer?> Offer(int userId, string loginProvider, string providerKey, CancellationToken ct = default);

    /// <summary>
    /// Merges <paramref name="otherUserId"/> into <paramref name="userId"/> (audited, and a sysadmin can undo it). The
    /// caller has checked that the person signed in to both. The rules are checked again; returns why not, or null.
    /// </summary>
    Task<string?> Merge(int userId, int otherUserId, CancellationToken ct = default);
}

/// <summary>
/// A person who signed in to two accounts joins them (owner, 2026-12-01). Only what loses nothing and takes no call: the
/// rest is a sysadmin's, as every other merge of two accounts is.
/// </summary>
public class SelfMergeService : ISelfMergeService
{
    public const string Gone = "That account no longer exists.";
    public const string Locked = "One of the accounts is locked.";
    public const string RolesLost = "The other account has roles this one doesn't, which a merge would remove. Sign in to that one and link this one's sign-in instead.";
    public const string TwoDiscords = "The two accounts have different Discord accounts.";
    public const string TwoXboxes = "The two accounts have different Xbox accounts.";

    private readonly IApplicationDbContext _context;
    private readonly IUserMergeService _merges;
    private readonly TimeProvider _time;

    public SelfMergeService(IApplicationDbContext context, IUserMergeService merges, TimeProvider time)
    {
        _context = context;
        _merges = merges;
        _time = time;
    }

    public async Task<SelfMergeOffer?> Offer(int userId, string loginProvider, string providerKey, CancellationToken ct = default)
    {
        var otherId = await _context.UserLogins
            .Where(l => l.LoginProvider == loginProvider && l.ProviderKey == providerKey)
            .Select(l => (int?)l.UserId)
            .FirstOrDefaultAsync(ct);
        // The bot's link is the same proof for a Discord account: an account may hold it with no login yet
        if (otherId is null && DiscordAccountLinkService.TryGetDiscordUserId(loginProvider, providerKey, out var discordId))
            otherId = await _context.Users.Where(u => u.DiscordUserID == discordId && !u.IsDummyUser).Select(u => (int?)u.Id).FirstOrDefaultAsync(ct);
        if (otherId is not { } other || other == userId)
            return null;

        var name = await _context.Users.Where(u => u.Id == other)
            .Select(u => u.XboxUser != null ? u.XboxUser.Gamertag : u.DiscordUser != null ? u.DiscordUser.DiscordUsername : u.DisplayName)
            .FirstOrDefaultAsync(ct);
        return new(other, name ?? "your other account", await Refusal(userId, other, ct));
    }

    public async Task<string?> Merge(int userId, int otherUserId, CancellationToken ct = default)
    {
        if (await Refusal(userId, otherUserId, ct) is { } refusal)
            return refusal;
        try
        {
            await _merges.Merge(userId, otherUserId, MergeOptions.For(MergeTrigger.SelfService, "signed in to both", userId), ct);
            return null;
        }
        catch (MergeConflictException e)
        {
            return e.Message;
        }
    }

    private async Task<string?> Refusal(int userId, int otherUserId, CancellationToken ct)
    {
        var users = await _context.Users.AsNoTracking().Where(u => u.Id == userId || u.Id == otherUserId).ToListAsync(ct);
        var mine = users.FirstOrDefault(u => u.Id == userId);
        var other = users.FirstOrDefault(u => u.Id == otherUserId);
        if (mine is null || other is null || userId == otherUserId)
            return Gone;
        var now = _time.GetUtcNow();
        if (mine.LockoutEnd > now || other.LockoutEnd > now)
            return Locked;
        // A merge deletes the roles of the account merged away: any that this one lacks (staff, the blog's Writer) would be lost
        if (await _context.UserRoles.AnyAsync(r => r.UserId == otherUserId && !_context.UserRoles.Any(m => m.UserId == userId && m.RoleId == r.RoleId), ct))
            return RolesLost;

        var logins = await _context.UserLogins.AsNoTracking().Where(l => l.UserId == userId || l.UserId == otherUserId).ToListAsync(ct);
        // The accounts of a provider a side knows: its link and its logins. Several are allowed; two sides with different ones take a
        // call (which is the main)
        HashSet<string> Accounts(User user, long? main, string provider) => logins.Where(l => l.UserId == user.Id && l.LoginProvider == provider).Select(l => l.ProviderKey)
            .Concat(new[] { main }.OfType<long>().Select(id => id.ToString(System.Globalization.CultureInfo.InvariantCulture)))
            .ToHashSet();
        bool Differ(long? myMain, long? theirMain, string provider)
        {
            var own = Accounts(mine, myMain, provider);
            return own.Count > 0 && !Accounts(other, theirMain, provider).IsSubsetOf(own);
        }
        if (Differ(mine.DiscordUserID, other.DiscordUserID, DiscordAccountLinkService.DiscordProvider))
            return TwoDiscords;
        if (Differ(mine.XboxUserID, other.XboxUserID, XboxProvider))
            return TwoXboxes;

        return await _merges.ConflictAsync(userId, otherUserId, ct);
    }

    /// <summary>The Xbox sign-in's provider name, whose key is the XUID.</summary>
    public const string XboxProvider = "Xbox";
}
