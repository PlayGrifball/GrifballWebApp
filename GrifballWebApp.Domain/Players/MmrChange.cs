using GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Domain.Players;

/// <summary>What moved a player's Late League MMR outside a game and a staff adjustment, as an <see cref="MmrChange"/> keeps it.</summary>
public enum MmrChangeReason
{
    /// <summary>Going on low priority forfeits a game: a loss (<see cref="User.SetLowPriority"/>).</summary>
    LowPriorityForfeit = 1,
    /// <summary>A merge weighs the two users' MMR by their games (<see cref="User.TakeLateLeagueRecordFrom"/>).</summary>
    Merge = 2,
}

/// <summary>
/// A change of a user's Late League MMR that no game and no staff adjustment records: a low-priority forfeit or a merge, with
/// the MMR before and after it, kept so the MMR's history can be drawn whole (the game's change is on its match, a staff
/// adjustment is an <see cref="MmrAdjustment"/>). When is its creation's time. Never changed once made, but by a merge.
/// </summary>
[AggregateRoot]
public class MmrChange : AuditableEntity
{
    /// <summary>For EF. A change is made by the user's own methods, through <see cref="Record"/>.</summary>
    private MmrChange() { }

    /// <summary>The record of the user <paramref name="userID"/>'s MMR moved from <paramref name="before"/> to <paramref name="after"/>.</summary>
    internal static MmrChange Record(int userID, MmrChangeReason reason, int before, int after)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(before);
        ArgumentOutOfRangeException.ThrowIfNegative(after);
        ArgumentOutOfRangeException.ThrowIfEqual(before, after);
        return new MmrChange { UserID = userID, Reason = reason, MmrBefore = before, MmrAfter = after };
    }

    public int MmrChangeID { get; internal set; }
    public int UserID { get; private set; }
    public User User { get; private set; } = null!;
    public MmrChangeReason Reason { get; private set; }
    public int MmrBefore { get; private set; }
    public int MmrAfter { get; private set; }

    /// <summary>A user merge: the change is the target user's.</summary>
    public void ReassignTo(int userID) => UserID = userID;
}
