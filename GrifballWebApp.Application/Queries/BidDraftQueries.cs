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

    /// <summary>Whether the players are up for bids, its captains locked or not.</summary>
    public bool IsBidding => Draft.IsBidding(Teams);

    /// <summary>The team <paramref name="captainID"/> captains; null: none.</summary>
    public Team? TeamOf(int captainID) => Teams.FirstOrDefault(t => t.IsCaptainedBy(captainID));
}

/// <summary>How a <see cref="BidDraft"/> is read: always with all it needs to decide (<see cref="BidDraftBoard"/>).</summary>
public static class BidDraftQueries
{
    /// <summary>
    /// Takes the season's draft lock (<see cref="IDatabaseLocks.LockSeasonRowAsync"/>) for a change of its draft, and has the context
    /// forget what it read before: EF gives a tracked row back as it was, and another change may have been saved until now. The first
    /// thing in the change's transaction.
    /// </summary>
    public static async Task LockSeasonDraftAsync(this IApplicationDbContext context, IDatabaseLocks locks, int seasonID, CancellationToken ct = default)
    {
        await locks.LockSeasonRowAsync(seasonID, ct);
        context.ChangeTracker.Clear();
    }

    /// <summary>
    /// <paramref name="seasonID"/>'s bid draft, only to read: nothing of it is tracked. Null for a season drafted in turns, or no such
    /// season.
    /// </summary>
    public static async Task<BidDraftBoard?> ReadBidDraftBoardAsync(this IApplicationDbContext context, int seasonID, CancellationToken ct = default)
    {
        if (await CaptainsLockedAsync(context, seasonID, ct) is not bool captainsLocked)
            return null;
        var draft = await context.BidDrafts.AsNoTracking().Include(d => d.Players).FirstOrDefaultAsync(d => d.SeasonID == seasonID, ct);
        var teams = await context.Teams.AsNoTracking().WithRoster().Where(t => t.SeasonID == seasonID).ToListAsync(ct);
        return new BidDraftBoard(draft ?? BidDraft.Of(seasonID), teams, captainsLocked);
    }

    /// <summary>Whether the captains of a season drafted by bids are locked; null for any other season.</summary>
    private static async Task<bool?> CaptainsLockedAsync(IApplicationDbContext context, int seasonID, CancellationToken ct)
        => await context.Seasons.AsNoTracking().Where(s => s.SeasonID == seasonID && s.DraftType == DraftType.Bid)
            .Select(s => (bool?)s.CaptainsLocked).FirstOrDefaultAsync(ct);

    /// <summary>
    /// <paramref name="seasonID"/>'s bid draft, to change under the season's draft lock (<see cref="LockSeasonDraftAsync"/>); null for a
    /// season drafted in turns, or no such season.
    /// </summary>
    public static async Task<BidDraftBoard?> BidDraftBoardAsync(this IApplicationDbContext context, int seasonID, CancellationToken ct = default)
    {
        if (await CaptainsLockedAsync(context, seasonID, ct) is not bool captainsLocked)
            return null;
        var draft = await context.BidDrafts.Include(d => d.Players).FirstOrDefaultAsync(d => d.SeasonID == seasonID, ct);
        if (draft is null)
            context.BidDrafts.Add(draft = BidDraft.Of(seasonID));
        var teams = await context.Teams.WithRoster().Where(t => t.SeasonID == seasonID).ToListAsync(ct);
        return new BidDraftBoard(draft, teams, captainsLocked);
    }

    /// <summary>
    /// Ends the bidding of a draft under way when no one can bid any more (<see cref="BidDraft.EndIfNoOneCanBid"/>): after each change
    /// that may leave it so, before it is saved. A change that takes a pick away may put the players up again instead, when they
    /// weren't before it (<paramref name="wasBidding"/> false). Nothing for a season drafted in turns.
    /// </summary>
    public static async Task EndIfNoOneCanBidAsync(this IApplicationDbContext context, BidDraftBoard? board, bool wasBidding = true, CancellationToken ct = default)
    {
        if (board is { CaptainsLocked: true })
            board.Draft.EndIfNoOneCanBid(board.Teams, await context.BidDraftPoolAsync(board, ct), wasBidding);
    }

    /// <summary>
    /// After a pick is off its team, or on another, before it is saved: bidding that ended by itself opens again when the player was
    /// bought (<paramref name="bought"/>: <see cref="BidDraft.ReopenIfSomeoneCanBid"/>), and bidding that a free place has put on again
    /// is told of or ended (<see cref="EndIfNoOneCanBidAsync"/>).
    /// </summary>
    public static async Task AfterAPickLeftAsync(this IApplicationDbContext context, BidDraftBoard? board, bool wasBidding, bool bought, CancellationToken ct = default)
    {
        if (board is null || (bought && board.Draft.ReopenIfSomeoneCanBid(board.Teams, await context.BidDraftPoolAsync(board, ct))))
            return;
        await context.EndIfNoOneCanBidAsync(board, wasBidding, ct);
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
