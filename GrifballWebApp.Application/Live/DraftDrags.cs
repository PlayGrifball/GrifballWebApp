using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Identity;
using GrifballWebApp.Application.Teams;
using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;
using Tapper;

namespace GrifballWebApp.Application.Live;

/// <summary>
/// What someone is dragging on a season's draft board right now: a whole team (the person is its captain) or one player,
/// and what it is over, a team (by its captain) or the draft pool; neither: over nothing that would take it.
/// </summary>
[TranspilationSource]
public sealed record DraftDrag(bool IsTeam, int PersonID, int? OverCaptainID, bool OverPool);

/// <summary>
/// Someone else's drag, as the others watching the draft see it: whose (the name the site shows, never a login name), from
/// which of their tabs, and what. Shown only; nothing is saved.
/// </summary>
[TranspilationSource]
public sealed record DraftDragSeen(int SeasonID, string ConnectionID, string Name, DraftDrag Drag);

/// <summary>
/// Whose drags the draft board shows the others: those who could make the move. A commissioner, any; the captain on deck,
/// once the captains are locked, a player's (their pick).
/// </summary>
public class DraftDragAccess(TeamService teams, IApplicationDbContext context)
{
    /// <summary>The name to show <paramref name="drag"/> by; null for one that isn't shown.</summary>
    public virtual async Task<string?> Dragger(int seasonID, int userID, IReadOnlyCollection<string> roles, DraftDrag drag, CancellationToken ct = default)
    {
        if (!roles.Contains(SiteRoles.Commissioner) && !await IsPicking(seasonID, userID, roles, drag, ct))
            return null;
        return await context.Users.AsNoTracking()
            .Where(u => u.Id == userID)
            .Select(User.Named)
            .Select(n => n.Name)
            .FirstOrDefaultAsync(ct);
    }

    private async Task<bool> IsPicking(int seasonID, int userID, IReadOnlyCollection<string> roles, DraftDrag drag, CancellationToken ct)
        => !drag.IsTeam
            && roles.Contains(SiteRoles.Player)
            && await teams.AreCaptainsLocked(seasonID, ct)
            && await teams.OnDeck(seasonID, ct) is { } onDeck
            && onDeck.IsCaptainedBy(userID);
}
