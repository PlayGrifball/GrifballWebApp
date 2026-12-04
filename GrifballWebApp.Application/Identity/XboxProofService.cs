using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.HaloInfinite;
using GrifballWebApp.Application.Historical;
using GrifballWebApp.Application.Profile;
using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace GrifballWebApp.Application.Identity;

/// <summary>An Xbox account connected to someone's Discord, as Discord says: its id, and its name (the gamertag).</summary>
public record DiscordXboxConnection(string Id, string Gamertag);

public enum XboxProofOutcome
{
    /// <summary>The Xbox account is the user's main one: it was already, or they had none and it is now.</summary>
    Verified,
    /// <summary>The user has another main Xbox account, which stays: this one is theirs to sign in with and to make the main.</summary>
    HasAnother,
    /// <summary>Another user holds the account: the person confirms with that account's sign-in, and the two are merged.</summary>
    HeldByAccount,
    /// <summary>It couldn't be done; the message says why.</summary>
    Refused,
}

/// <param name="Outcome">What happened.</param>
/// <param name="Refusal">What the person is told, null when verified.</param>
public record XboxProofResult(XboxProofOutcome Outcome, string? Refusal = null);

public interface IXboxProofService
{
    /// <summary>
    /// The person signed in as <paramref name="userId"/> owns the Xbox account <paramref name="xuid"/> (they signed in with it, or
    /// Discord has it connected to them). A user with no Xbox account is tied to it: it is their main one. A placeholder of the
    /// import that holds it is merged into them, as are the account's past gamertags' placeholders. A user who has a main Xbox
    /// account keeps it (<see cref="XboxProofOutcome.HasAnother"/>): which one is the main is theirs to choose, and only a
    /// placeholder holding this one is merged into them (the caller adds the login, or they have it). <see cref="XboxProofOutcome.HeldByAccount"/> and <see cref="XboxProofOutcome.Refused"/> roll back the whole
    /// transaction, a caller's included (nested ones are one), so the caller neither commits nor rolls back after them.
    /// <paramref name="asked"/> is false for one made without the person asking (as they sign in): claims a sysadmin rejected
    /// aren't made again.
    /// </summary>
    Task<XboxProofResult> Prove(int userId, long xuid, bool asked = true, CancellationToken ct = default);

    /// <summary>
    /// The person has verified Xbox connections on the Discord account they just signed in with. Finds the Xbox account each is
    /// and proves the first that can be, as <see cref="Prove"/> does, but changes nothing for a user whose main is none of them
    /// (<see cref="XboxProofOutcome.HasAnother"/>).
    /// </summary>
    Task<XboxProofResult> ProveDiscordConnections(int userId, IReadOnlyList<DiscordXboxConnection> connections, bool asked = true, CancellationToken ct = default);
}

/// <inheritdoc/>
public partial class XboxProofService : IXboxProofService
{
    public const string HeldByAccount = "That Xbox account is on another Grifball account. Sign out and use Sign in with Xbox to reach it; "
        + "from its profile you can link your Discord or merge the two. If that account isn't yours, ask a sysadmin.";
    public const string HasAnother = "You already have a gamertag, which stays. To add this Xbox account too, link Xbox under Linked accounts on your profile, then choose which one is your main.";
    public const string HolderNeedsSysadmin = "That Xbox account is on an account only a sysadmin can change. Ask a sysadmin.";
    public const string StaleConnection = "The Xbox account connected to your Discord is out of date (it shows a gamertag the account no longer has). Reconnect it in Discord (Settings, Connections), or sign in with Xbox instead.";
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

    public async Task<XboxProofResult> Prove(int userId, long xuid, bool asked = true, CancellationToken ct = default)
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
            return await ProveInTransaction(userId, xboxUser, asked, ct);
        }
        catch (DbUpdateException e)
        {
            // Two sign-ins proving the same Xbox account at once: the unique index lets one, and the other finds the account taken.
            // Any other failure of the database is a failure
            if (!await LostARace(userId, xuid, ct))
                throw;
            _logger.LogWarning(e, "A proof of Xbox account {Xuid} for user {UserId} lost a race", xuid, userId);
            return new(XboxProofOutcome.Refused, ChangedMeanwhile);
        }
        catch
        {
            // Anything else is a failure: the transaction and what it changed don't outlive it
            await RollbackAfterAFailure(ct);
            throw;
        }
    }

    private async Task<XboxProofResult> ProveInTransaction(int userId, XboxUser xboxUser, bool asked, CancellationToken ct)
    {
        var xuid = xboxUser.XboxUserID;
        var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null || user.IsDummyUser)
            return await Rollback(XboxProofOutcome.Refused, "Only a signed-up user can have an Xbox account", ct);
        // Theirs already: nothing to change
        if (user.XboxUserID == xuid)
        {
            await _context.CommitTransactionAsync(ct);
            return new(XboxProofOutcome.Verified);
        }

        var holder = await _context.Users.FirstOrDefaultAsync(u => u.XboxUserID == xuid && u.Id != userId, ct);
        if (await TakenRefusal(user, holder, xuid, ct) is { } refusal)
            return await Rollback(refusal.Outcome, refusal.Refusal!, ct);

        // They have another main, which stays (which one is the main is theirs to choose): only the account's past comes to them
        var hasAnother = user.XboxUserID is not null;
        await _context.LoadLogins(user, ct);
        try
        {
            if (holder is not null)
                await _merges.Merge(userId, holder.Id, PlaceholderMerge(xboxUser, userId, takesTheAccount: !hasAnother), ct);
            else if (!hasAnother)
                user.TieToXbox(xboxUser);
        }
        catch (MergeConflictException e)
        {
            return await Rollback(XboxProofOutcome.Refused, "Your past records could not be joined to your account: " + e.Message + " Contact a commissioner.", ct);
        }
        catch (MergeDeniedToAccessTokenException e)
        {
            return await Rollback(XboxProofOutcome.Refused, e.Message, ct);
        }
        if (hasAnother)
        {
            await _context.SaveChangesAsync(ct);
            await _context.CommitTransactionAsync(ct);
            return new(XboxProofOutcome.HasAnother, HasAnother);
        }

        if (await PastGamertagPlaceholders.Reconcile(_context, _matching, _merges, userId, xboxUser, MergeTrigger.XboxProof, ct, evenIfRejected: asked) is { } error)
            return await Rollback(XboxProofOutcome.Refused, error, ct);

        await _context.SaveChangesAsync(ct);
        await _context.CommitTransactionAsync(ct);
        return new(XboxProofOutcome.Verified);
    }

    /// <summary>The merge of the placeholder that holds the account: its past is the person's. The account itself comes too, as their main,
    /// unless they have one already.</summary>
    private static MergeOptions PlaceholderMerge(XboxUser xboxUser, int userId, bool takesTheAccount)
    {
        var options = MergeOptions.For(MergeTrigger.XboxProof, $"proved {xboxUser.Gamertag}", userId);
        options.TransferXbox = takesTheAccount;
        return options;
    }

    public async Task<XboxProofResult> ProveDiscordConnections(int userId, IReadOnlyList<DiscordXboxConnection> connections, bool asked = true, CancellationToken ct = default)
    {
        var main = await _context.Users.Where(u => u.Id == userId).Select(u => u.XboxUserID).FirstOrDefaultAsync(ct);
        LogProofStarted(userId, connections.Count, main, asked);

        // Every one is looked up before any is proved, so each is in the log even when an earlier one settles it
        var found = new List<(long? Xuid, string? Refusal)>();
        for (var i = 0; i < connections.Count; i++)
        {
            var connection = connections[i];
            LogConnection(i + 1, userId, connection.Id, connection.Gamertag);
            var verdict = await XuidOfConnection(connection, ct);
            LogConnectionSettled(i + 1, userId, verdict.Xuid, verdict.Refusal);
            found.Add(verdict);
        }

        var xuids = found.Select(f => f.Xuid).OfType<long>().Distinct().ToList();
        var result = await ProveOneOf(userId, main, xuids, found.Select(f => f.Refusal).FirstOrDefault(r => r is not null), asked, ct);
        LogProofEnded(userId, result.Outcome, result.Refusal);
        return result;
    }

    /// <summary>Proves the first of the accounts that isn't somebody else's; when all are, says why, naming another account that holds
    /// one over any other reason. Only one is attempted: a rolled back proof leaves no transaction for another in the same request.</summary>
    private async Task<XboxProofResult> ProveOneOf(int userId, long? main, List<long> xuids, string? refusal, bool asked, CancellationToken ct)
    {
        if (xuids.Count == 0)
            return await RefusedWithoutATransaction(XboxProofOutcome.Refused, refusal ?? LookupFailed, ct);
        if (main is long mainXuid)
        {
            // Another account than their main: adding one is their own move (linking Xbox), so a connection changes nothing for them
            return xuids.Contains(mainXuid) ? await Prove(userId, mainXuid, asked, ct) : new(XboxProofOutcome.HasAnother, HasAnother);
        }

        var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        XboxProofResult? refused = null;
        foreach (var xuid in xuids)
        {
            var holder = await _context.Users.FirstOrDefaultAsync(u => u.XboxUserID == xuid && u.Id != userId, ct);
            var taken = user is null ? null : await TakenRefusal(user, holder, xuid, ct);
            LogXuidChecked(userId, xuid, holder?.Id, taken?.Outcome, taken?.Refusal);
            if (taken is null)
                return await Prove(userId, xuid, asked, ct);
            if (refused is null || (taken.Outcome is XboxProofOutcome.HeldByAccount && refused.Outcome is not XboxProofOutcome.HeldByAccount))
                refused = taken;
        }
        return await RefusedWithoutATransaction(refused!.Outcome, refused.Refusal!, ct);
    }

    /// <summary>Why the Xbox account is somebody else's to the user, or null.</summary>
    private async Task<XboxProofResult?> TakenRefusal(User user, User? holder, long xuid, CancellationToken ct)
    {
        if (holder is not null && await HolderRefusal(user, holder, ct) is { } refusal)
            return refusal;
        // Nor one another account signs in with beside its main: tying it would take that sign-in from them
        return await _context.SignsInAnotherWithXbox(xuid, user.Id, holder?.Id, ct) ? new(XboxProofOutcome.HeldByAccount, HeldByAccount) : null;
    }

    /// <summary>A refusal that has no transaction of its own to roll back: the caller's, when it has one, goes with it, as with every refusal.</summary>
    private async Task<XboxProofResult> RefusedWithoutATransaction(XboxProofOutcome outcome, string refusal, CancellationToken ct)
    {
        await _context.StartTransactionAsync(ct);
        return await Rollback(outcome, refusal, ct);
    }

    /// <summary>
    /// The Xbox account of a Discord connection. Discord documents the connection's id only as "id of the connection account". When it
    /// is a number it is taken for the XUID, and the name alone never settles it (it may be out of date, and someone else's now): the
    /// account of that XUID has the connection's gamertag, or (renamed since the site last saw it) the gamertag looked up is that same
    /// XUID; anything else is refused. Only an id that is no number at all is settled by the gamertag Discord verified. The id, the
    /// gamertag and what each lookup found are logged, to learn what Discord's id is.
    /// </summary>
    private async Task<(long? Xuid, string? Refusal)> XuidOfConnection(DiscordXboxConnection connection, CancellationToken ct)
    {
        var (connectionId, gamertag) = connection;
        var numeric = long.TryParse(connectionId, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var asXuid);
        var length = connectionId.Length;
        LogConnectionId(connectionId, numeric, length);

        if (numeric)
        {
            var known = await GamertagOf(asXuid, ct);
            LogIdReadAsXuid(connectionId, known, gamertag);
            if (known is not null && known.Equals(gamertag, StringComparison.OrdinalIgnoreCase))
                return (asXuid, null);
        }

        long? byName;
        try
        {
            var (account, message) = await _xboxUsers.GetsertXboxUserByGamertag(gamertag, ct);
            byName = account?.XboxUserID;
            LogGamertagLookup(gamertag, byName, message);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _logger.LogWarning(e, "Could not look up the gamertag {Gamertag} of Discord Xbox connection {ConnectionId}", gamertag, connectionId);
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
            LogIdIsNoAccount(e, xuid);
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Discord Xbox proof for user {UserId}: {Count} verified connections, main XUID {MainXuid}, asked {Asked}")]
    private partial void LogProofStarted(int userId, int count, long? mainXuid, bool asked);

    [LoggerMessage(Level = LogLevel.Information, Message = "Discord Xbox connection {Number} of user {UserId}: id {ConnectionId}, gamertag {Gamertag}")]
    private partial void LogConnection(int number, int userId, string connectionId, string gamertag);

    [LoggerMessage(Level = LogLevel.Information, Message = "Discord Xbox connection {Number} of user {UserId}: settled as XUID {Xuid}, refusal {Refusal}")]
    private partial void LogConnectionSettled(int number, int userId, long? xuid, string? refusal);

    [LoggerMessage(Level = LogLevel.Information, Message = "Discord Xbox proof for user {UserId}: XUID {Xuid} is held by user {HolderId}, outcome {Outcome}, refusal {Refusal}")]
    private partial void LogXuidChecked(int userId, long xuid, int? holderId, XboxProofOutcome? outcome, string? refusal);

    [LoggerMessage(Level = LogLevel.Information, Message = "Discord Xbox proof for user {UserId}: {Outcome}, refusal {Refusal}")]
    private partial void LogProofEnded(int userId, XboxProofOutcome outcome, string? refusal);

    [LoggerMessage(Level = LogLevel.Information, Message = "Discord Xbox connection id {ConnectionId}: numeric {Numeric}, {Length} characters")]
    private partial void LogConnectionId(string connectionId, bool numeric, int length);

    [LoggerMessage(Level = LogLevel.Information, Message = "Discord Xbox connection id {ConnectionId} read as a XUID has gamertag {KnownGamertag}; Discord says {Gamertag}")]
    private partial void LogIdReadAsXuid(string connectionId, string? knownGamertag, string gamertag);

    [LoggerMessage(Level = LogLevel.Information, Message = "Discord Xbox gamertag {Gamertag} is XUID {Xuid}, lookup said {Message}")]
    private partial void LogGamertagLookup(string gamertag, long? xuid, string? message);

    [LoggerMessage(Level = LogLevel.Information, Message = "Discord Xbox connection id {Xuid} is not an Xbox account the site can look up")]
    private partial void LogIdIsNoAccount(Exception exception, long xuid);

    /// <summary>Why the holder can't be merged into the user, or null. Only a placeholder of the import is: an account someone
    /// signs in to is theirs, and owning the Xbox account says nothing about who that is.</summary>
    private async Task<XboxProofResult?> HolderRefusal(User user, User holder, CancellationToken ct)
    {
        if (!holder.IsDummyUser)
            return new(XboxProofOutcome.HeldByAccount, HeldByAccount);
        var locked = holder.LockoutEnd > _time.GetUtcNow();
        var staff = await _context.UserRoles.AnyAsync(r => r.UserId == holder.Id && SiteRoles.Staff.Contains(r.Role.Name!), ct);
        // Two Discord accounts: a merge would drop one
        var otherDiscord = user.DiscordUserID is not null && holder.DiscordUserID is not null && user.DiscordUserID != holder.DiscordUserID;
        return locked || staff || otherDiscord ? new(XboxProofOutcome.Refused, HolderNeedsSysadmin) : null;
    }

    /// <summary>Rolls back after a failure, whose error is the one to report: one of the rollback itself (a connection that is gone) is
    /// only logged. Returns whether it rolled back.</summary>
    private async Task<bool> RollbackAfterAFailure(CancellationToken ct)
    {
        try
        {
            await RollbackQuietly(ct);
            return true;
        }
        catch (Exception e)
        {
            _logger.LogWarning(e, "Could not roll back after a failed proof of an Xbox account");
            return false;
        }
    }

    /// <summary>Whether a save was refused because another user took the Xbox account as their main meanwhile (what the unique index
    /// allows one of). Rolls back first; when the database can't even be asked, it was no race.</summary>
    private async Task<bool> LostARace(int userId, long xuid, CancellationToken ct)
    {
        if (!await RollbackAfterAFailure(ct))
            return false;
        try
        {
            return await _context.Users.AnyAsync(u => u.XboxUserID == xuid && u.Id != userId, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _logger.LogWarning(e, "Could not check whether a proof of an Xbox account lost a race");
            return false;
        }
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
