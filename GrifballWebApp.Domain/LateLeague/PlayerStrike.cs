using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using System.Linq.Expressions;

namespace GrifballWebApp.Domain.LateLeague;

/// <summary>
/// A strike staff gave a Late League player, with the reason, and optionally a ban from the queue. The ban is in force from the
/// strike until it ends (<see cref="BanEndsAt"/>) or staff lift it (<see cref="Lift"/>); while it is, the player can't join the
/// queue (<see cref="QueuedPlayer.CheckJoin"/>). A strike without a ban is a warning on record. Its history stays: a lifted
/// ban is marked, not deleted.
/// </summary>
/// <remarks>
/// The staff member who gave and who lifted it are kept as user IDs, with no foreign key, as the audit columns' are: a staff
/// member's account may go (a merge), the record of what they did must not.
/// </remarks>
[AggregateRoot]
public class PlayerStrike : AuditableEntity
{
    /// <summary>The longest reason kept.</summary>
    public const int ReasonMaxLength = 500;

    /// <summary>The longest a ban for a time lasts: a year. A longer one is <see cref="StrikeBanKind.UntilLifted"/>.</summary>
    public static readonly TimeSpan MaxBan = TimeSpan.FromDays(MaxBanDays);

    /// <summary>The longest a ban for a time lasts, in days (<see cref="MaxBan"/>).</summary>
    public const int MaxBanDays = 365;

    /// <summary>The longest a ban for a time lasts, in hours (<see cref="MaxBan"/>).</summary>
    public const int MaxBanHours = MaxBanDays * 24;

    /// <summary>For EF. A strike is given through <see cref="Give"/>.</summary>
    private PlayerStrike() { }

    /// <summary>
    /// Staff <paramref name="givenByUserID"/> giving the user <paramref name="userID"/> a strike at <paramref name="givenAt"/>
    /// (UTC) for <paramref name="reason"/> (required, trimmed, at most <see cref="ReasonMaxLength"/>), with the ban given.
    /// </summary>
    public static PlayerStrike Give(int userID, string reason, DateTime givenAt, int givenByUserID, StrikeBan ban)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(userID);
        ArgumentNullException.ThrowIfNull(ban);
        var strike = new PlayerStrike
        {
            UserID = userID,
            Reason = CleanReason(reason),
            GivenAt = givenAt,
            GivenByUserID = givenByUserID,
            BanKind = ban.Kind,
            BanEndsAt = ban.Kind is StrikeBanKind.ForATime ? givenAt + ban.Duration!.Value : null,
        };
        strike.Raise(new PlayerStruck(strike));
        return strike;
    }

    /// <summary>The reason, trimmed: refused when blank or longer than <see cref="ReasonMaxLength"/>.</summary>
    public static string CleanReason(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        var trimmed = reason.Trim();
        ArgumentOutOfRangeException.ThrowIfGreaterThan(trimmed.Length, ReasonMaxLength, nameof(reason));
        return trimmed;
    }

    public int PlayerStrikeID { get; internal set; }
    public int UserID { get; private set; }
    public User User { get; private set; } = null!;
    public string Reason { get; private set; } = null!;
    public DateTime GivenAt { get; private set; }
    /// <summary>The staff member who gave it (a user ID, no foreign key).</summary>
    public int GivenByUserID { get; private set; }
    public StrikeBanKind BanKind { get; private set; }
    /// <summary>When a ban for a time ends (UTC); null for no ban, and for one until lifted.</summary>
    public DateTime? BanEndsAt { get; private set; }
    /// <summary>When staff lifted the ban early; null while not lifted.</summary>
    public DateTime? LiftedAt { get; private set; }
    /// <summary>The staff member who lifted it (a user ID, no foreign key).</summary>
    public int? LiftedByUserID { get; private set; }

    /// <summary>Whether its ban keeps the player out of the queue at <paramref name="now"/>.</summary>
    public bool BansAt(DateTime now)
        => BanKind != StrikeBanKind.None && LiftedAt is null && (BanKind == StrikeBanKind.UntilLifted || BanEndsAt > now);

    /// <summary>A strike whose ban is in force at <paramref name="now"/>: it has one, staff haven't lifted it, and it hasn't ended.
    /// For queries.</summary>
    public static Expression<Func<PlayerStrike, bool>> InForceAt(DateTime now)
        => s => s.BanKind != StrikeBanKind.None && s.LiftedAt == null && (s.BanKind == StrikeBanKind.UntilLifted || s.BanEndsAt > now);

    /// <summary>The user <paramref name="userID"/>'s strikes (for queries).</summary>
    public static Expression<Func<PlayerStrike, bool>> Of(int userID) => s => s.UserID == userID;

    /// <summary>
    /// Staff <paramref name="liftedByUserID"/> lifting the ban at <paramref name="now"/>, before it would end. False, and
    /// nothing changed, when no ban is in force (none was given, it ended, or it was lifted).
    /// </summary>
    public bool Lift(DateTime now, int liftedByUserID)
    {
        if (!BansAt(now))
            return false;
        LiftedAt = now;
        LiftedByUserID = liftedByUserID;
        Raise(new PlayerBanLifted(this));
        return true;
    }

    /// <summary>A user merge: the strike is the target user's.</summary>
    public void ReassignTo(int userID) => UserID = userID;
}

/// <summary>What kind of ban a strike carries.</summary>
public enum StrikeBanKind
{
    /// <summary>No ban: the strike is a warning on record.</summary>
    None = 0,
    /// <summary>Banned until a time (<see cref="PlayerStrike.BanEndsAt"/>).</summary>
    ForATime = 1,
    /// <summary>Banned until staff lift it. Kept as a kind of its own, not a far-off date, which no provider stores alike.</summary>
    UntilLifted = 2,
}

/// <summary>The ban a strike is given with: none, for a time, or until lifted.</summary>
public sealed record StrikeBan
{
    private StrikeBan(StrikeBanKind kind, TimeSpan? duration)
    {
        Kind = kind;
        Duration = duration;
    }

    public StrikeBanKind Kind { get; }
    /// <summary>How long a ban for a time lasts; null for the others.</summary>
    public TimeSpan? Duration { get; }

    public static StrikeBan None { get; } = new(StrikeBanKind.None, null);
    public static StrikeBan UntilLifted { get; } = new(StrikeBanKind.UntilLifted, null);

    /// <summary>A ban for a time: more than nothing, at most <see cref="PlayerStrike.MaxBan"/>.</summary>
    public static StrikeBan For(TimeSpan duration)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(duration, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(duration, PlayerStrike.MaxBan);
        return new(StrikeBanKind.ForATime, duration);
    }
}
