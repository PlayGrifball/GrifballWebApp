using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Historical;
using GrifballWebApp.Application.Identity;
using GrifballWebApp.Application.Profile;
using GrifballWebApp.Domain.Archive;
using GrifballWebApp.Domain.Players;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Server.Identity;

public interface IPlaceholderTakeover
{
    /// <summary>
    /// The person who just signed in with a placeholder's login takes it over: it is their account from now on, with its past
    /// where it is. Nothing happens to a real user. Returns why not, or null.
    /// </summary>
    /// <param name="userId">The placeholder.</param>
    /// <param name="name">The name their sign-in gives, for the account's user name.</param>
    /// <param name="provenXuid">The Xbox account the sign-in proved (an Xbox sign-in); null for any other.</param>
    /// <param name="ct"></param>
    Task<string?> TakeOver(int userId, string? name, long? provenXuid, CancellationToken ct = default);
}

/// <inheritdoc/>
public partial class PlaceholderTakeover : IPlaceholderTakeover
{
    public const string NeedsSysadmin = "A placeholder account of past seasons has this sign-in, and it is locked or has roles of its own. Contact a sysadmin.";

    private readonly UserManager<User> _userManager;
    private readonly IApplicationDbContext _context;
    private readonly IUserMergeService _merges;
    private readonly GamertagMatching _matching;
    private readonly TimeProvider _time;
    private readonly ILogger<PlaceholderTakeover> _logger;

    public PlaceholderTakeover(UserManager<User> userManager, IApplicationDbContext context, IUserMergeService merges, GamertagMatching matching,
        TimeProvider time, ILogger<PlaceholderTakeover> logger)
    {
        _userManager = userManager;
        _context = context;
        _merges = merges;
        _matching = matching;
        _time = time;
        _logger = logger;
    }

    public async Task<string?> TakeOver(int userId, string? name, long? provenXuid, CancellationToken ct = default)
    {
        var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null || !user.IsPlaceholderToTakeOver)
            return null;
        var now = _time.GetUtcNow();
        if (user.LockoutEnd > now
            || await _context.UserRoles.AnyAsync(r => r.UserId == userId && r.Role.Name != SiteRoles.Player, ct))
            return NeedsSysadmin;

        var userName = await _userManager.FreeUserName(name ?? user.DisplayName);
        await _context.StartTransactionAsync(ct);
        try
        {
            if (await TakeOverInTransaction(user, userName, provenXuid, now.UtcDateTime, ct) is { } refusal)
            {
                await _context.RollbackTransactionAsync(ct);
                _context.ChangeTracker.Clear();
                return refusal;
            }
            await _context.CommitTransactionAsync(ct);
        }
        catch
        {
            await _context.RollbackTransactionAsync(CancellationToken.None);
            _context.ChangeTracker.Clear();
            throw;
        }
        LogTakenOver(userId);
        return null;
    }

    private async Task<string?> TakeOverInTransaction(User user, string userName, long? provenXuid, DateTime now, CancellationToken ct)
    {
        await _context.LoadLogins(user, ct);
        // A main account someone else signs in with is theirs: a real user can't hold it without its sign-in
        if (user.XboxUserID is long xuid && !await _context.CanGivePlaceholder(user, User.XboxLoginProvider, xuid, ct))
            user.UntieXbox();
        if (user.DiscordUserID is long discordId && !await _context.CanGivePlaceholder(user, User.DiscordLoginProvider, discordId, ct))
            user.UnlinkDiscord();
        user.TakeOver(userName, _userManager.NormalizeName(userName));

        // Claims about the placeholder are settled as a merge into its person would: theirs approved, anyone else's rejected
        var claims = await _context.GamertagClaims
            .Where(c => c.PlaceholderUserID == user.Id && c.Status == GamertagClaimStatus.Pending)
            .ToListAsync(ct);
        foreach (var claim in claims)
            claim.PlaceholderMergedInto(user, user.Id, now);
        await _context.SaveChangesAsync(ct);

        // Every account plays, and may be locked out, as a registered one
        if (!await _userManager.IsInRoleAsync(user, SiteRoles.Player) && !(await _userManager.AddToRoleAsync(user, SiteRoles.Player)).Succeeded)
            return "Failed to add role";
        if (!(await _userManager.SetLockoutEnabledAsync(user, true)).Succeeded)
            return "Failed to set up the account";

        // The Xbox account they proved brings its past gamertags' placeholders, as when a gamertag is first gained
        if (provenXuid is long proven && user.XboxUserID == proven)
        {
            var account = await _context.XboxUsers.FirstAsync(x => x.XboxUserID == proven, ct);
            return await PastGamertagPlaceholders.Reconcile(_context, _matching, _merges, user.Id, account, MergeTrigger.XboxProof, ct, evenIfRejected: false);
        }
        return null;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Placeholder {UserId} was taken over by the person who signed in with its login")]
    private partial void LogTakenOver(int userId);
}
