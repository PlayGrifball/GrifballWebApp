using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Identity;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.Queries;

/// <summary>A season's bid draft with what its rules read: the season's teams with their rosters, whether its captains are locked, and who signed up (<see cref="SeasonSignup.InTheDraft"/>).</summary>
public sealed record BidDraftBoard(BidDraft Draft, IReadOnlyCollection<Team> Teams, bool CaptainsLocked, IReadOnlyCollection<int> SignedUp)
{
    /// <summary>The players of the draft on no team: signed up, and not on the rosters as they are now.</summary>
    public IReadOnlyList<int> Pool()
    {
        var rostered = Teams.SelectMany(t => t.TeamPlayers).Select(p => p.UserID).ToHashSet();
        return [.. SignedUp.Where(u => !rostered.Contains(u))];
    }

    public BidDraftStage Stage => Draft.StageOf(Teams, Pool(), CaptainsLocked);

    /// <summary>Whose pick it is of the players left over; null while they are up for bids, and once no one is left.</summary>
    public Team? OnDeck => Draft.OnDeck(Teams, Pool());

    /// <summary>Whether the players are up for bids, its captains locked or not.</summary>
    public bool IsBidding => Draft.IsBidding(Teams);

    /// <summary>
    /// Ends the bidding of a draft under way when no one can bid any more (<see cref="BidDraft.EndIfNoOneCanBid"/>): after each change
    /// that may leave it so, before it is saved. A change that takes a pick away may put the players up again instead, when they
    /// weren't before it (<paramref name="wasBidding"/> false).
    /// </summary>
    public void EndIfNoOneCanBid(bool wasBidding = true)
    {
        if (CaptainsLocked)
            Draft.EndIfNoOneCanBid(Teams, Pool(), wasBidding);
    }

    /// <summary>
    /// After a pick is off its team, or on another, before it is saved: bidding that ended by itself opens again when the player was
    /// bought (<paramref name="bought"/>: <see cref="BidDraft.ReopenIfSomeoneCanBid"/>), and bidding that a free place has put on again
    /// is told of or ended (<see cref="EndIfNoOneCanBid"/>).
    /// </summary>
    public void AfterAPickLeft(bool wasBidding, bool bought)
    {
        if (!bought || !Draft.ReopenIfSomeoneCanBid(Teams, Pool()))
            EndIfNoOneCanBid(wasBidding);
    }

    /// <summary>
    /// What staff are told before they lock the captains (<see cref="BidDraft.CheckBeforeLocking"/>), and the players no team can pay for, by
    /// their <paramref name="names"/>.
    /// </summary>
    public IReadOnlyList<string> CheckBeforeLocking(IReadOnlyDictionary<int, string?> names)
    {
        var pool = Pool();
        var lines = Draft.CheckBeforeLocking(Teams, pool.Count).ToList();
        var players = Draft.PlayersNoTeamCanPayFor(Teams, pool)
            .Select(u => $"{names.GetValueOrDefault(u) ?? "Unknown Spartan"} ({Draft.ValueOf(u)})").Order(StringComparer.OrdinalIgnoreCase).ToList();
        if (players.Count > 0)
            lines.Add($"No team can pay for {string.Join(", ", players)}: the most a team can bid is {Draft.HighestBidPossible(Teams)}.");
        return lines;
    }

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
        return new BidDraftBoard(draft ?? BidDraft.Of(seasonID), teams, captainsLocked, await SignedUpAsync(context, seasonID, ct));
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
        return new BidDraftBoard(draft, teams, captainsLocked, await SignedUpAsync(context, seasonID, ct));
    }

    private static Task<List<int>> SignedUpAsync(IApplicationDbContext context, int seasonID, CancellationToken ct)
        => context.SeasonSignups.AsNoTracking().Where(s => s.SeasonID == seasonID).Where(SeasonSignup.InTheDraft).Select(s => s.UserID).ToListAsync(ct);

    /// <summary>The names the app shows for <paramref name="users"/>, by user; null: none.</summary>
    public static Task<Dictionary<int, string?>> NamesOfAsync(this IApplicationDbContext context, IReadOnlyCollection<int> users, CancellationToken ct = default)
        => context.Users.AsNoTracking().Where(u => users.Contains(u.Id)).Select(User.Named).ToDictionaryAsync(n => n.UserID, n => n.Name, ct);

    /// <summary>Whether <paramref name="userID"/> is a commissioner or sysadmin.</summary>
    public static Task<bool> IsStaffAsync(this IApplicationDbContext context, int userID, CancellationToken ct = default)
        => context.Users.AnyAsync(u => u.Id == userID && u.UserRoles.Any(r => SiteRoles.Staff.Contains(r.Role.Name!)), ct);
}
