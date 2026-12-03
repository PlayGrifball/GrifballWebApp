using GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Domain.Players;

// The Players context's domain events (IDomainEvent): what the site shows of a user and their accounts changed, and the
// merges of users. Each carries the aggregate it happened to, read once the change is saved.

/// <summary>
/// Something the site shows of the user changed: their name, their Xbox or Discord account, their region, whether they
/// are a dummy, their Late League record. A new placeholder of the import too.
/// </summary>
public sealed record UserChanged(User User) : IDomainEvent;

/// <summary>
/// The user's Late League low priority changed: staff put them on it for <paramref name="Games"/> games, changed how many
/// are left or took them off it (0), they served a game, or a merge brought one over. <paramref name="MmrForfeited"/> is
/// what the forfeit going on it took (0 for none).
/// </summary>
public sealed record LowPriorityChanged(User User, int Games, int MmrForfeited, LowPriorityChangeKind Kind) : IDomainEvent;

/// <summary>Why a user's low priority changed (<see cref="LowPriorityChanged"/>): staff's hand, or the game's own rules.</summary>
public enum LowPriorityChangeKind
{
    /// <summary>Staff put the user on it.</summary>
    Given,
    /// <summary>Staff changed how many games are left.</summary>
    Changed,
    /// <summary>Staff took the user off it.</summary>
    Lifted,
    /// <summary>The user served a game.</summary>
    Served,
    /// <summary>A merge brought one over.</summary>
    Merged,
}

/// <summary>Staff adjusted the user's Late League MMR (<see cref="User.AdjustMmr"/>); the record of it is <paramref name="Adjustment"/>.</summary>
public sealed record MmrAdjusted(User User, MmrAdjustment Adjustment) : IDomainEvent;

/// <summary>The Xbox account was found, renamed, or its past gamertags changed.</summary>
public sealed record XboxUserChanged(XboxUser XboxUser) : IDomainEvent;

/// <summary>The Discord account was found or renamed.</summary>
public sealed record DiscordUserChanged(DiscordUser DiscordUser) : IDomainEvent;

/// <summary>Two users were merged into one, or a merge was undone.</summary>
public sealed record UserMergeChanged(UserMerge Merge) : IDomainEvent;

/// <summary>A pair of users was dismissed as no duplicates.</summary>
public sealed record DuplicateDismissed(DuplicateDismissal Dismissal) : IDomainEvent;
