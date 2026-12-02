using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.HaloInfinite;
using GrifballWebApp.Application.Historical;
using GrifballWebApp.Application.Profile;
using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace GrifballWebApp.Application.Identity;

public enum XboxProofOutcome
{
    /// <summary>The user is tied to the account, verified.</summary>
    Verified,
    /// <summary>Another user with a way to sign in holds the account: the person confirms with that sign-in first.</summary>
    HeldByAccount,
    /// <summary>The user has proven another Xbox account already: a sysadmin's change.</summary>
    OtherAccountVerified,
    /// <summary>It couldn't be done; the message says why.</summary>
    Refused,
}

/// <param name="Outcome">What happened.</param>
/// <param name="Refusal">What the person is told, null when verified.</param>
public record XboxProofResult(XboxProofOutcome Outcome, string? Refusal = null);

public interface IXboxProofService
{
    /// <summary>
    /// The person signed in as <paramref name="userId"/> proved they own the Xbox account <paramref name="xuid"/>: the user is
    /// tied to it and verified. A typed (unverified) tie to another account is replaced. A holder with no way to sign in
    /// (the import's placeholder) is merged into the user, as are the account's past gamertags' placeholders. All or
    /// nothing: anything but <see cref="XboxProofOutcome.Verified"/> rolls back the whole transaction, a caller's
    /// included (nested ones are one), so the caller neither commits nor rolls back after it. An account already proven theirs as
    /// strongly is left as it is. With replacesATiedAccount false (a proof made without the person asking, as they sign in) it
    /// only confirms the Xbox account they have tied or ties one to a player with none: another tied account is theirs to change.
    /// A stronger proof they ask for replaces a weaker one of another account (<see cref="XboxProof"/>'s order).
    /// </summary>
    Task<XboxProofResult> Prove(int userId, long xuid, XboxProof proof, bool replacesATiedAccount = true, CancellationToken ct = default);

    /// <summary>
    /// The person has a verified Xbox connection on the Discord account they just signed in with: <paramref name="connectionId"/>
    /// and <paramref name="gamertag"/> are what Discord says of it. Finds the Xbox account it is and proves it
    /// (<see cref="XboxProof.DiscordConnection"/>), as <see cref="Prove"/> does, replacesATiedAccount meaning the same.
    /// </summary>
    Task<XboxProofResult> ProveDiscordConnection(int userId, string connectionId, string gamertag, bool replacesATiedAccount = true, CancellationToken ct = default);
}

/// <inheritdoc/>
public class XboxProofService : IXboxProofService
{
    public const string HeldByAccount = "That Xbox account is on another Grifball account. Sign in to that one the way you usually do "
        + "(Discord or password), then link Xbox on its profile to confirm it. If that account isn't yours, ask a sysadmin.";
    public const string OtherAccountVerified = "You have verified a different Xbox account already. Ask a sysadmin to change it.";
    public const string HolderNeedsSysadmin = "That Xbox account is on an account only a sysadmin can change. Ask a sysadmin.";
    public const string StaleConnection = "The Xbox account connected to your Discord is out of date (it shows a gamertag the account no longer has). Reconnect it in Discord (Settings, Connections), or sign in with Xbox instead.";
    public const string NotReplacedUnasked = "Your Xbox account connected to Discord isn't the gamertag you have. Verify it yourself to change it.";
    public const string ChangedMeanwhile = "That Xbox account was changed just now by another sign-in. Try again.";
    public const string LookupFailed = "Couldn't look up your gamertag just now. Try again in a few minutes.";

    private readonly IApplicationDbContext _context;
    private readonly IGetsertXboxUserService _xboxUsers;
    private readonly IUserMergeService _merges;
    private readonly GamertagMatching _matching;
    private readonly TimeProvider _time;
    private readonly ILogger<XboxProofService> _logger;

    public XboxProofService(IApplicationDbContext context, IGetsertXboxUserService xboxUsers, IUserMergeService merges,
        GamertagMatching matching, TimeProvider time, ILogger<XboxProofService> logger)
    {
        _context = context;
        _xboxUsers = xboxUsers;
        _merges = merges;
        _matching = matching;
        _time = time;
        _logger = logger;
    }

    public async Task<XboxProofResult> Prove(int userId, long xuid, XboxProof proof, bool replacesATiedAccount = true, CancellationToken ct = default)
    {
        // Looked up before the transaction: it may call Halo, and what it adds is true whatever happens next
        XboxUser xboxUser;
        try
        {
            xboxUser = await _xboxUsers.GetsertXboxUserByXuid(xuid, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _logger.LogWarning(e, "Could not look up the Xbox account user {UserId} proved", userId);
            await _context.StartTransactionAsync(ct);
            return await Rollback(XboxProofOutcome.Refused, LookupFailed, ct);
        }

        await _context.StartTransactionAsync(ct);
        try
        {
            return await ProveInTransaction(userId, xuid, proof, xboxUser, replacesATiedAccount, ct);
        }
        catch (DbUpdateException e)
        {
            await RollbackQuietly(ct);
            // Two sign-ins proving the same Xbox account at once: the unique index lets one, and the other finds the account taken.
            // Any other failure of the database is a failure
            if (!await TakenByAnother(userId, xuid, ct))
                throw;
            _logger.LogWarning(e, "A proof of Xbox account {Xuid} for user {UserId} lost a race", xuid, userId);
            return new(XboxProofOutcome.Refused, ChangedMeanwhile);
        }
        catch
        {
            // Anything else is a failure: the transaction and what it changed don't outlive it
            await RollbackQuietly(ct);
            throw;
        }
    }

    private async Task<XboxProofResult> ProveInTransaction(int userId, long xuid, XboxProof proof, XboxUser xboxUser, bool replacesATiedAccount, CancellationToken ct)
    {
        var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null || user.IsDummyUser)
            return await Rollback(XboxProofOutcome.Refused, "Only a signed-up user can verify an Xbox account", ct);
        // Proven theirs already, as strongly: nothing to do (every Xbox sign-in proves, and must not raise the same claims again)
        if (user.XboxUserID == xuid && user.XboxVerification >= proof)
        {
            await _context.CommitTransactionAsync(ct);
            return new(XboxProofOutcome.Verified);
        }
        // Theirs already (a stronger proof of it): the claims were made when it became theirs
        var theirsAlready = user.XboxUserID == xuid;
        if (TiedElsewhereRefusal(user, xuid, proof, replacesATiedAccount) is { } tied)
            return await Rollback(tied.Outcome, tied.Refusal!, ct);

        var holder = await _context.Users.FirstOrDefaultAsync(u => u.XboxUserID == xuid && u.Id != userId, ct);
        if (holder is not null && await HolderRefusal(user, holder, xuid, ct) is { } refusal)
            return await Rollback(refusal.Outcome, refusal.Refusal!, ct);

        await LetGoOfAnotherAccount(user, xuid, ct);

        try
        {
            if (holder is null)
                user.TieToXbox(xboxUser);
            else
                await _merges.Merge(userId, holder.Id, MergeOptions.For(MergeTrigger.XboxProof, $"proved {xboxUser.Gamertag}", userId), ct);
        }
        catch (MergeConflictException e)
        {
            return await Rollback(XboxProofOutcome.Refused, "Your past records could not be joined to your account: " + e.Message + " Contact a commissioner.", ct);
        }
        catch (MergeDeniedToAccessTokenException e)
        {
            return await Rollback(XboxProofOutcome.Refused, e.Message, ct);
        }

        user.VerifyXbox(xuid, proof, _time.GetUtcNow().UtcDateTime);

        if (await PastGamertagPlaceholders.Reconcile(_context, _matching, _merges, userId, xboxUser, MergeTrigger.XboxProof, ct,
                evenIfRejected: replacesATiedAccount && !theirsAlready) is { } error)
            return await Rollback(XboxProofOutcome.Refused, error, ct);

        await _context.SaveChangesAsync(ct);
        await _context.CommitTransactionAsync(ct);
        return new(XboxProofOutcome.Verified);
    }

    public async Task<XboxProofResult> ProveDiscordConnection(int userId, string connectionId, string gamertag, bool replacesATiedAccount = true, CancellationToken ct = default)
    {
        var (xuid, refusal) = await XuidOfConnection(connectionId, gamertag, ct);
        return xuid is null ? await RefusedWithoutATransaction(refusal ?? LookupFailed, ct) : await Prove(userId, xuid.Value, XboxProof.DiscordConnection, replacesATiedAccount, ct);
    }

    /// <summary>A refusal that has no transaction of its own to roll back: the caller's, when it has one, goes with it, as with every refusal.</summary>
    private async Task<XboxProofResult> RefusedWithoutATransaction(string refusal, CancellationToken ct)
    {
        await _context.StartTransactionAsync(ct);
        return await Rollback(XboxProofOutcome.Refused, refusal, ct);
    }

    /// <summary>
    /// The Xbox account of a Discord connection. Discord documents the connection's id only as "id of the connection account". When it
    /// is a number it is taken for the XUID, and the name alone never settles it (it may be out of date, and someone else's now): the
    /// account of that XUID has the connection's gamertag, or (renamed since the site last saw it) the gamertag looked up is that same
    /// XUID; anything else is refused. Only an id that is no number at all is settled by the gamertag Discord verified. The shape of
    /// the id (never its value) is logged, to know which it is.
    /// </summary>
    private async Task<(long? Xuid, string? Refusal)> XuidOfConnection(string connectionId, string gamertag, CancellationToken ct)
    {
        var numeric = long.TryParse(connectionId, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var asXuid);
        if (_logger.IsEnabled(LogLevel.Information))
            _logger.LogInformation("Discord Xbox connection: id numeric {Numeric}, {Length} characters", numeric, connectionId.Length);

        if (numeric && await GamertagOf(asXuid, ct) is { } known && known.Equals(gamertag, StringComparison.OrdinalIgnoreCase))
            return (asXuid, null);

        long? byName;
        try
        {
            byName = (await _xboxUsers.GetsertXboxUserByGamertag(gamertag, ct)).Item1?.XboxUserID;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _logger.LogWarning(e, "Could not look up the gamertag of a Discord Xbox connection");
            return (null, null);
        }
        if (!numeric)
            return (byName, null);
        return byName == asXuid ? (asXuid, null) : (null, StaleConnection);
    }

    /// <summary>The gamertag the site has (or Halo gives) for the XUID; null when it can't be looked up.</summary>
    private async Task<string?> GamertagOf(long xuid, CancellationToken ct)
    {
        try
        {
            return (await _xboxUsers.GetsertXboxUserByXuid(xuid, ct)).Gamertag;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _logger.LogInformation(e, "Discord Xbox connection id is not an Xbox account the site can look up");
            return null;
        }
    }

    /// <summary>Why a user tied to another Xbox account can't be proven this one: it is proven theirs already, or the proof wasn't asked for and
    /// so may not change it. Null when it is free, the same account, or may be replaced (untied, or proven only by a weaker proof).</summary>
    private static XboxProofResult? TiedElsewhereRefusal(User user, long xuid, XboxProof proof, bool replacesATiedAccount)
    {
        if (user.XboxUserID is null || user.XboxUserID == xuid)
            return null;
        if (!replacesATiedAccount)
            return new(XboxProofOutcome.Refused, NotReplacedUnasked);
        // A stronger proof replaces a weaker one: signing in with Xbox outranks whatever account their Discord had connected
        return user.XboxVerification is null || proof > user.XboxVerification ? null : new(XboxProofOutcome.OtherAccountVerified, OtherAccountVerified);
    }

    /// <summary>Why the holder can't be merged into the user, or null. Proving the Xbox account proves nothing about a holder
    /// that someone signs in to.</summary>
    private async Task<XboxProofResult?> HolderRefusal(User user, User holder, long xuid, CancellationToken ct)
    {
        // The login of the account itself is no sign-in of the holder's: the rule gave it to a typed gamertag, and the person proving owns it
        var key = xuid.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (holder.PasswordHash is not null
            || await _context.UserLogins.AnyAsync(l => l.UserId == holder.Id && !(l.LoginProvider == User.XboxLoginProvider && l.ProviderKey == key), ct)
            || (!holder.IsDummyUser && holder.DiscordUserID is not null))
            return new(XboxProofOutcome.HeldByAccount, HeldByAccount);
        var locked = holder.LockoutEnd > _time.GetUtcNow();
        var staff = await _context.UserRoles.AnyAsync(r => r.UserId == holder.Id && SiteRoles.Staff.Contains(r.Role.Name!), ct);
        // Two Discord accounts: a merge would drop one
        var otherDiscord = user.DiscordUserID is not null && holder.DiscordUserID is not null && user.DiscordUserID != holder.DiscordUserID;
        return locked || staff || otherDiscord ? new(XboxProofOutcome.Refused, HolderNeedsSysadmin) : null;
    }

    /// <summary>A typed gamertag that wasn't theirs gives way to the one they proved.</summary>
    private async Task LetGoOfAnotherAccount(User user, long xuid, CancellationToken ct)
    {
        if (user.XboxUserID is null || user.XboxUserID == xuid)
            return;
        user.UntieXbox();
        await _context.SaveChangesAsync(ct);
    }

    /// <summary>Whether another user has the Xbox account now, as their main or a login: what a proof that lost a race finds.</summary>
    private async Task<bool> TakenByAnother(int userId, long xuid, CancellationToken ct)
    {
        var key = xuid.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return await _context.Users.AnyAsync(u => u.XboxUserID == xuid && u.Id != userId, ct)
            || await _context.UserLogins.AnyAsync(l => l.LoginProvider == User.XboxLoginProvider && l.ProviderKey == key && l.UserId != userId, ct);
    }

    private async Task<XboxProofResult> Rollback(XboxProofOutcome outcome, string refusal, CancellationToken ct)
    {
        await RollbackQuietly(ct);
        return new(outcome, refusal);
    }

    /// <summary>Rolls back, and forgets what was changed (it is gone from the database, so no later save of the request may write it).
    /// A merge that failed has rolled back already: then there is nothing to do.</summary>
    private async Task RollbackQuietly(CancellationToken ct)
    {
        try
        {
            await _context.RollbackTransactionAsync(ct);
        }
        catch (InvalidOperationException)
        {
            // No transaction left to roll back
        }
        _context.ChangeTracker.Clear();
    }
}
