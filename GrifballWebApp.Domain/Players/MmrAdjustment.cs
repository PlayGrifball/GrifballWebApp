using GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Domain.Players;

/// <summary>
/// A staff adjustment of a user's Late League MMR (<see cref="User.AdjustMmr"/>), kept as history: how much, the MMR before and
/// after (it never goes below 0, so after may be less than before plus the change), why, who and when. Never changed once made.
/// </summary>
/// <remarks>The staff member is a user ID with no foreign key, as the audit columns' are.</remarks>
[AggregateRoot]
public class MmrAdjustment : AuditableEntity
{
    /// <summary>The longest reason kept.</summary>
    public const int ReasonMaxLength = 500;

    /// <summary>For EF. An adjustment is made by <see cref="User.AdjustMmr"/>, through <see cref="Record"/>.</summary>
    private MmrAdjustment() { }

    /// <summary>The record of the user <paramref name="userID"/>'s MMR moved from <paramref name="before"/> to <paramref name="after"/>.</summary>
    public static MmrAdjustment Record(int userID, int change, int before, int after, string reason, int byUserID, DateTime at)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(userID);
        ArgumentOutOfRangeException.ThrowIfNegative(before);
        ArgumentOutOfRangeException.ThrowIfNegative(after);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        var trimmed = reason.Trim();
        ArgumentOutOfRangeException.ThrowIfGreaterThan(trimmed.Length, ReasonMaxLength, nameof(reason));
        return new MmrAdjustment { UserID = userID, Change = change, MmrBefore = before, MmrAfter = after, Reason = trimmed, ByUserID = byUserID, At = at };
    }

    public int MmrAdjustmentID { get; internal set; }
    public int UserID { get; private set; }
    public User User { get; private set; } = null!;
    /// <summary>What staff asked for: positive up, negative down.</summary>
    public int Change { get; private set; }
    public int MmrBefore { get; private set; }
    public int MmrAfter { get; private set; }
    public string Reason { get; private set; } = null!;
    /// <summary>The staff member who made it (a user ID, no foreign key).</summary>
    public int ByUserID { get; private set; }
    public DateTime At { get; private set; }

    /// <summary>A user merge: the adjustment is the target user's.</summary>
    public void ReassignTo(int userID) => UserID = userID;
}
