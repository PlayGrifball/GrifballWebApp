using GrifballWebApp.Application.Identity;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Infrastructure.Audit;

/// <summary>
/// Writes the staff audit log for a change as it commits (the <c>*StaffActions</c> handlers call it): one
/// <see cref="StaffAction"/> for a change made by a staff member, added to the change's own transaction, so it commits with
/// the change or not at all. The current user is asked once a commit and whether they are staff once (kept as long as the
/// handlers are given the same commit); a change with no current user (a background job, the queue's tick) or by a user
/// who is not a commissioner or sysadmin writes nothing. One entry for each action and subject of a commit.
/// </summary>
public sealed class StaffActionLog(GrifballContext context, ICurrentUserService currentUser, TimeProvider time)
{
    private IReadOnlyList<IDomainEvent>? _commit;
    private int? _actor;
    private HashSet<int>? _named;
    private HashSet<string> _written = [];

    /// <summary>
    /// Adds the entry for <paramref name="entry"/> to the context, unless the commit's change is not a staff member's or it is
    /// already written. <paramref name="isActorsOwn"/>, given the staff member's user ID, says the event is something they did as
    /// a player (their own claim, their own pick as a captain, their own reschedule request): that is not a staff action.
    /// </summary>
    internal async Task Record(IReadOnlyList<IDomainEvent> commit, StaffActionEntry entry, CancellationToken cancellationToken, Func<int, bool>? isActorsOwn = null)
    {
        if (await StaffActorOf(commit, cancellationToken) is not { } actor || isActorsOwn?.Invoke(actor) == true || !_written.Add($"{entry.Action}|{entry.Subject}"))
            return;
        context.StaffActions.Add(StaffAction.Record(actor, time.GetUtcNow().UtcDateTime, entry.Action, entry.Summary, entry.Link));
    }

    /// <summary>
    /// A user's change (<see cref="UserChanged"/>), when it is made by a staff member who is not that user and no more specific
    /// event of the commit names them (a player drafted, a merge, a claim: they say it better). Not a placeholder the commit made
    /// (a Halo pull's, a side effect: new in this save, its audit columns the same time).
    /// </summary>
    internal async Task RecordUserChange(IReadOnlyList<IDomainEvent> commit, UserChanged change, CancellationToken cancellationToken)
    {
        if (await StaffActorOf(commit, cancellationToken) is not { } actor || actor == change.User.Id
            || (change.User.IsDummyUser && change.User.CreatedAt == change.User.ModifiedAt)
            || (_named ??= StaffActionDescriptions.UsersNamed(commit)).Contains(change.User.Id))
            return;
        await Record(commit, StaffActionDescriptions.Of(change), cancellationToken);
    }

    /// <summary>The staff member who made the commit, or null: no current user, or one who isn't staff.</summary>
    private async Task<int?> StaffActorOf(IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken)
    {
        if (ReferenceEquals(commit, _commit))
            return _actor;
        _commit = commit;
        _written = [];
        _named = null;
        _actor = null;
        if (currentUser.GetCurrentUserId() is not { } userID)
            return null;
        string[] staff = [.. SiteRoles.Staff];
        if (await context.UserRoles.AsNoTracking().AnyAsync(r => r.UserId == userID && staff.Contains(r.Role.Name!), cancellationToken))
            _actor = userID;
        return _actor;
    }
}
