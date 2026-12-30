using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Identity;
using GrifballWebApp.Domain.League;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.Queries;

/// <summary>A season's bid draft with what its rules read: the season's teams with their rosters, and whether its captains are locked.</summary>
public sealed record BidDraftBoard(BidDraft Draft, IReadOnlyCollection<Team> Teams, bool CaptainsLocked)
{
    public BidDraftStage Stage => Draft.StageOf(Teams, CaptainsLocked);

    /// <summary>Whose pick it is of the players left over; null while they are up for bids.</summary>
    public Team? OnDeck => Draft.OnDeck(Teams);

    /// <summary>The team <paramref name="captainID"/> captains; null: none.</summary>
    public Team? TeamOf(int captainID) => Teams.FirstOrDefault(t => t.IsCaptainedBy(captainID));
}

/// <summary>How a <see cref="BidDraft"/> is read: always with all it needs to decide (<see cref="BidDraftBoard"/>).</summary>
public static class BidDraftQueries
{
    /// <summary>
    /// <paramref name="seasonID"/>'s bid draft, to read or to change (under the season's draft lock); null for a season drafted in
    /// turns, or no such season.
    /// </summary>
    public static async Task<BidDraftBoard?> BidDraftBoardAsync(this IApplicationDbContext context, int seasonID, CancellationToken ct = default)
    {
        var season = await context.Seasons.AsNoTracking().Where(s => s.SeasonID == seasonID)
            .Select(s => new { s.DraftType, s.CaptainsLocked }).FirstOrDefaultAsync(ct);
        if (season?.DraftType is not DraftType.Bid)
            return null;
        var draft = await context.BidDrafts.Include(d => d.Players).FirstOrDefaultAsync(d => d.SeasonID == seasonID, ct);
        if (draft is null)
            context.BidDrafts.Add(draft = BidDraft.Of(seasonID));
        var teams = await context.Teams.WithRoster().Where(t => t.SeasonID == seasonID).ToListAsync(ct);
        return new BidDraftBoard(draft, teams, season.CaptainsLocked);
    }

    /// <summary>
    /// Ends the bidding of a draft under way when no one can bid any more (<see cref="BidDraft.EndIfNoOneCanBid"/>): after each change
    /// that may leave it so, before it is saved. Nothing for a season drafted in turns.
    /// </summary>
    public static async Task EndIfNoOneCanBidAsync(this IApplicationDbContext context, BidDraftBoard? board, CancellationToken ct = default)
    {
        if (board is { CaptainsLocked: true })
            board.Draft.EndIfNoOneCanBid(board.Teams, await context.BidDraftPoolAsync(board, ct));
    }

    /// <summary>The players of the draft on no team: signed up, and not on <paramref name="board"/>'s rosters as they are now.</summary>
    public static async Task<List<int>> BidDraftPoolAsync(this IApplicationDbContext context, BidDraftBoard board, CancellationToken ct = default)
    {
        var rostered = board.Teams.SelectMany(t => t.TeamPlayers).Select(p => p.UserID).ToHashSet();
        var seasonID = board.Draft.SeasonID;
        return (await context.SeasonSignups.AsNoTracking().Where(s => s.SeasonID == seasonID).Select(s => s.UserID).ToListAsync(ct))
            .Where(u => !rostered.Contains(u)).ToList();
    }

    /// <summary>Whether <paramref name="userID"/> is a commissioner or sysadmin.</summary>
    public static Task<bool> IsStaffAsync(this IApplicationDbContext context, int userID, CancellationToken ct = default)
        => context.Users.AnyAsync(u => u.Id == userID && u.UserRoles.Any(r => SiteRoles.Staff.Contains(r.Role.Name!)), ct);
}
