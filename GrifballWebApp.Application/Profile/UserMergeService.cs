using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Identity;
using GrifballWebApp.Domain.Archive;
using GrifballWebApp.Domain.LateLeague;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using Microsoft.EntityFrameworkCore;
using System.Reflection;
using GrifballWebApp.Application.Queries;

namespace GrifballWebApp.Application.Profile;

/// <summary>
/// Useful for when multiple accounts are mistakely made for the same person
/// </summary>
public interface IUserMergeService
{
    /// <summary>
    /// Useful for when multiple accounts are mistakely made for the same person
    /// </summary>
    /// <param name="mergeToId">The user to transfer owned entities to</param>
    /// <param name="mergeFromId">The user to take owned entities from, this account will be deleted</param>
    /// <param name="options">Options for the merge operation, such as whether to transfer Discord/Xbox IDs, team players, etc. Defaults to transfer all and delete merge from.</param>
    /// <param name="ct"></param>
    /// <returns></returns>
    Task Merge(int mergeToId, int mergeFromId, MergeOptions? options = null, CancellationToken ct = default);

    /// <summary>Why a merge with the default options would be refused for what the two users have, or null.</summary>
    Task<string?> ConflictAsync(int mergeToId, int mergeFromId, CancellationToken ct = default);
}

/// <inheritdoc/>
public class UserMergeService : IUserMergeService
{
    private readonly IApplicationDbContext _context;
    private readonly TimeProvider _time;
    private readonly ICurrentUserService _currentUser;
    private readonly IDatabaseLocks? _locks;
    /// <summary>The merge in progress: every SaveChanges of it goes through this, so the audit record has all it changed.</summary>
    private MergeManifestRecorder _recorder = null!;

    /// <summary><paramref name="currentUser"/> is who a merge is audited as triggered by, when its options name nobody.
    /// A personal access token may merge, as its user: the audit record and Undo are the safety net. <paramref name="locks"/> are
    /// the seasons' locks, which a merge holds for a bid draft's player and for award votes: always there in the app; none, no lock.</summary>
    public UserMergeService(IApplicationDbContext context, ICurrentUserService currentUser, TimeProvider? time = null, IDatabaseLocks? locks = null)
    {
        _locks = locks;
        _context = context;
        _time = time ?? TimeProvider.System;
        _currentUser = currentUser;
    }

    public async Task Merge(int mergeToId, int mergeFromId, MergeOptions? options = null, CancellationToken ct = default)
    {
        if (mergeToId == mergeFromId)
            throw new ArgumentException("Cannot merge a user into itself");

        options ??= new MergeOptions();

        // Look both users up before starting the transaction, so a missing user (for example a second click
        // after the first merge already deleted the source) fails cleanly without leaving a transaction open.
        var mergeTo = await _context.Users
            .Where(u => u.Id == mergeToId)
            .FirstOrDefaultAsync(ct) ?? throw new UserNotFoundException(mergeToId);

        var mergeFrom = await _context.Users
            .Where(u => u.Id == mergeFromId)
            .FirstOrDefaultAsync(ct) ?? throw new UserNotFoundException(mergeFromId);

        // So are the conflicts no merge rule can settle.
        await ThrowIfUnsettled(mergeToId, mergeFromId, options, ct);

        await _context.StartTransactionAsync(ct);

        // What the caller left unsaved (a claim it just added) is its own change, not the merge's: saved before the
        // merge starts recording
        await _context.SaveChangesAsync(ct);
        var bidDrafts = await LockSeasons(mergeToId, mergeFromId, ct);
        if (options.TransferTeamPlayers)
            await RefuseTeamsSoldMeanwhile(mergeToId, mergeFromId, ct);
        _recorder = new MergeManifestRecorder(_context);
        var sourceUserName = mergeFrom.UserName;
        var targetUserName = mergeTo.UserName;

        var logins = await _context.UserLogins.Where(l => l.UserId == mergeFromId).ToListAsync(ct);
        await _context.LoadLogins(mergeTo, ct);
        var sourceDiscord = mergeFrom.DiscordUserID;

        // The main accounts first, each with its login; then the rest of the logins
        await TransferAccounts(mergeTo, mergeFrom, options, ct);
        MoveLogins(mergeTo, mergeFrom, logins, options);
        await LinkDiscordFromLogin(mergeTo, logins, sourceDiscord, options, ct);

        if (options.TransferTeamPlayers)
            await TransferTeamPlayers(mergeToId, mergeFromId, ct);

        if (options.TransferExperiences)
            await TransferExperiences(mergeTo, mergeFrom, ct);

        if (options.TransferSignups)
            await TransferSignups(mergeToId, mergeFromId, ct);

        // What the source is worth in a bid draft, and an open bid on them: always, as their foreign key is restricted
        foreach (var (draft, kept) in bidDrafts)
            draft.MergePlayer(mergeFromId, mergeToId, kept);

        // Matchmaking history and reschedule requests always move: deleting the source would otherwise take its
        // matched players (and their votes) with it, or fail on the reschedules' restricted foreign keys.
        await TransferMatchmaking(mergeTo, mergeFrom, ct);
        await TransferReschedules(mergeToId, mergeFromId, ct);
        await TransferTrades(mergeToId, mergeFromId, ct);
        // What a staff member did stays on the log, whichever account: its actor key is restricted, so it moves too
        await TransferStaffActions(mergeToId, mergeFromId, ct);
        // Recorded games are what the player played, whichever account: they always move (their user key is restricted)
        foreach (var game in await _context.RecordedGames.Where(g => g.Participants.Any(p => p.UserID == mergeFromId)).Include(g => g.Participants).ToListAsync(ct))
            game.ReassignPlayer(mergeFromId, mergeToId);
        // So are a season's awards: what the player won, whichever account (their user key is restricted too)
        foreach (var season in await _context.Seasons.WithAwards().Where(s => s.Awards.Any(a => a.UserID == mergeFromId)).ToListAsync(ct))
            season.MergeAwards(mergeFromId, mergeToId);
        await MergeVotes(mergeFromId, mergeToId, ct);

        // Historical stats and championships: their foreign keys to the user are restricted, so they move
        // before the source is deleted (a merge that would leave them on a deleted source was refused above).
        if (options.TransferSeasonStats)
            await TransferSeasonStats(mergeToId, mergeFromId, ct);

        if (options.TransferChampionships)
            await TransferChampionships(mergeToId, mergeFromId, ct);

        await SettleClaims(mergeTo, mergeFromId, options.TriggeredByUserID ?? _currentUser.GetCurrentUserId(), ct);

        // Delete just in case it doesnt cascade
        var rolesToDelete = await _context.UserRoles.Where(x => x.UserId == mergeFromId).ToArrayAsync(ct);
        _context.UserRoles.RemoveRange(rolesToDelete);
        //ExecuteDeleteAsync does not work in with in memory test
        //await _context.UserRoles.Where(x => x.UserId == existingUserID).ExecuteDeleteAsync(ct);

        // Transfer entities
        await _recorder.SaveChangesAsync(ct);

        // Delete user
        if (options.DeleteMergeFrom)
        {
            // What the database would cascade to (or set null in) is loaded first, so the manifest sees it go and an
            // undo can bring it back
            await LoadWhatDeletingCascadesTo(mergeFromId, ct);
            _context.Users.Remove(mergeFrom);
            await _recorder.SaveChangesAsync(ct);
            // Not recorded: saved with the audit record, after the manifest is done
            await TransferChat(mergeToId, mergeFromId, ct);
        }

        // The audit record, in the same transaction: every path to a merge writes one
        var manifest = _recorder.Manifest;
        _context.UserMerges.Add(UserMerge.Record(
            mergedAt: _time.GetUtcNow().UtcDateTime,
            trigger: options.Trigger,
            triggeredByUserID: options.TriggeredByUserID ?? _currentUser.GetCurrentUserId(),
            reason: options.Reason,
            sourceUserID: mergeFromId,
            sourceUserName: sourceUserName,
            targetUserID: mergeToId,
            targetUserName: targetUserName,
            manifest: manifest.Serialize(),
            rowsMoved: manifest.Entries.Count(e => e.Op == MergeManifestOp.Modified),
            rowsRemoved: manifest.Entries.Count(e => e.Op == MergeManifestOp.Deleted),
            rowsAdded: manifest.Entries.Count(e => e.Op == MergeManifestOp.Added)));
        await _context.SaveChangesAsync(ct);

        await _context.CommitTransactionAsync(ct);
    }

    /// <summary>
    /// Takes the locks of the seasons a merge changes that others write at the same time: the bid drafts the source is in (so a bid
    /// made meanwhile isn't lost) and every season with award voting (so a vote or a count isn't). Returns those bid drafts, and with each, whether
    /// one of the two is on a team of it, or captains one.
    /// </summary>
    private async Task<List<(BidDraft Draft, MergedInto Kept)>> LockSeasons(int mergeToId, int mergeFromId, CancellationToken ct)
    {
        var seasons = await _context.BidDrafts.AsNoTracking()
            .Where(d => d.Players.Any(p => p.UserID == mergeFromId) || _context.SeasonSignups.Any(s => s.SeasonID == d.SeasonID && s.UserID == mergeFromId))
            .OrderBy(d => d.SeasonID).Select(d => d.SeasonID).ToListAsync(ct);
        var voting = await _context.Seasons.Where(s => s.Ballots.Any()).Select(s => s.SeasonID).ToListAsync(ct);
        // All of them in one order, so two merges never wait for each other
        foreach (var seasonID in seasons.Union(voting).Order().ToList())
            await (_locks?.LockSeasonRowAsync(seasonID, ct) ?? Task.CompletedTask);
        // Read again under the locks, not what the caller's context had of them
        foreach (var known in _context.ChangeTracker.Entries().Where(e => e.Entity is BidDraft or BidDraftPlayer).ToList())
            known.State = EntityState.Detached;

        var onTeams = await _context.Teams.Rosters()
            .Where(p => seasons.Contains(p.Team.SeasonID) && (p.UserID == mergeToId || p.UserID == mergeFromId))
            .Select(p => new { p.Team.SeasonID, IsCaptain = p.Team.CaptainID == p.TeamPlayerID }).ToListAsync(ct);
        var drafts = await _context.BidDrafts.Include(d => d.Players).Where(d => seasons.Contains(d.SeasonID)).ToListAsync(ct);
        return drafts.ConvertAll(d =>
        {
            var on = onTeams.FindAll(p => p.SeasonID == d.SeasonID);
            if (on.Exists(p => p.IsCaptain))
                return (d, MergedInto.ACaptain);
            return (d, on.Count > 0 ? MergedInto.ATeamsPlayer : MergedInto.APlayerUp);
        });
    }

    /// <summary>
    /// The check for different teams again, now that the draft locks are held: a sale may have finished since the first one. Refused
    /// as <see cref="MergeRacedException"/>, with the same reason, and the rollback left to whoever began the transaction (the
    /// callers that have one of their own count on the merge not ending it).
    /// </summary>
    private async Task RefuseTeamsSoldMeanwhile(int mergeToId, int mergeFromId, CancellationToken ct)
    {
        try
        {
            await ThrowIfOnDifferentTeamsInASeason(mergeToId, mergeFromId, ct);
        }
        catch (MergeConflictException e)
        {
            throw new MergeRacedException($"{e.Message} A sale finished while they were being merged; nothing was merged.", e);
        }
    }

    /// <summary>The conflicts no merge rule can settle, for what the options transfer: thrown.</summary>
    private async Task ThrowIfUnsettled(int mergeToId, int mergeFromId, MergeOptions options, CancellationToken ct)
    {
        if (options.TransferTeamPlayers)
            await ThrowIfOnDifferentTeamsInASeason(mergeToId, mergeFromId, ct);
        if (options.TransferSeasonStats)
            await ThrowIfBothHaveStatsForASeason(mergeToId, mergeFromId, ct);
        if (options.DeleteMergeFrom)
            await ThrowIfHistoricalRecordsWouldBeLeft(mergeFromId, options, ct);
        await ThrowIfBothInAnActiveMatch(mergeToId, mergeFromId, ct);
    }

    /// <summary>The source's main accounts become the target's, as the sysadmin's options say, each with its sign-in.</summary>
    private async Task TransferAccounts(User mergeTo, User mergeFrom, MergeOptions options, CancellationToken ct)
    {
        // The sign-ins of the source's mains, whoever has them (the source, or someone beside their own main)
        var signIns = new Dictionary<string, UserLogin?>();
        foreach (var (provider, key) in AccountLogins.AccountsOf(mergeFrom))
            signIns[provider] = await _context.LoginOf(provider, key, ct);
        if (options.TransferDiscord)
            mergeTo.TakeDiscordFrom(mergeFrom, signIns.GetValueOrDefault(User.DiscordLoginProvider));
        if (options.TransferXbox)
            mergeTo.TakeXboxFrom(mergeFrom, signIns.GetValueOrDefault(User.XboxLoginProvider));
    }

    /// <summary>
    /// External logins (Auth.UserLogins) are what an external sign-in such as "Sign in with Discord" looks up. The source's move
    /// in the same SaveChanges as the other transfers, before the source is deleted, so a failed merge never loses them; the
    /// target can hold any number, including several for one provider. One that signs in a main account the source keeps (that
    /// account isn't transferred) stays with it, unless the source is removed: then it lets the account go.
    /// </summary>
    private static void MoveLogins(User mergeTo, User mergeFrom, List<UserLogin> logins, MergeOptions options)
    {
        // Those a transferred account took along are the target's already
        foreach (var login in logins.Where(l => options.TransferLogins && l.User != mergeTo))
        {
            if (mergeFrom.IsMainAccountLogin(login.LoginProvider, login.ProviderKey))
            {
                if (!options.DeleteMergeFrom)
                    continue;
                LetGo(mergeFrom, login.LoginProvider);
            }
            mergeTo.TakeLogin(login, mergeFrom);
        }
    }

    private static void LetGo(User user, string loginProvider)
    {
        if (loginProvider == User.XboxLoginProvider)
            user.UntieXbox();
        else
            user.UnlinkDiscord();
    }

    /// <summary>
    /// The votes on awards: a voter's, and those for them (their user keys are restricted too). Each season that has a ballot is locked first, in
    /// order, as its votes and count are (a vote cast meanwhile by the user going would block deleting them), and nobody is told which
    /// vote moved: no table summary, count or wording of the merge says so, and the manifest keeps none (see MergeManifestRecorder).
    /// </summary>
    private async Task MergeVotes(int mergeFromId, int mergeToId, CancellationToken ct)
    {
        // Their locks are held (LockSeasons)
        foreach (var seasonID in await _context.Seasons.Where(s => s.Ballots.Any()).Select(s => s.SeasonID).ToListAsync(ct))
        {
            var season = await _context.Seasons.WithVoting().FirstAsync(s => s.SeasonID == seasonID, ct);
            season.MergeVotes(mergeFromId, mergeToId);
        }
    }

    /// <summary>Why a merge with the default options would be refused (different teams in a season, clashing stats, both
    /// in a match being played), or null: the same rules <see cref="Merge"/> applies, for suggesting merges without making them.</summary>
    public async Task<string?> ConflictAsync(int mergeToId, int mergeFromId, CancellationToken ct = default)
    {
        try
        {
            await ThrowIfOnDifferentTeamsInASeason(mergeToId, mergeFromId, ct);
            await ThrowIfBothHaveStatsForASeason(mergeToId, mergeFromId, ct);
            await ThrowIfBothInAnActiveMatch(mergeToId, mergeFromId, ct);
            return null;
        }
        catch (MergeConflictException e)
        {
            return e.Message;
        }
    }

    private static readonly MethodInfo LoadReferencingMethod = typeof(UserMergeService).GetMethod(nameof(LoadReferencing), BindingFlags.NonPublic | BindingFlags.Instance)!;

    /// <summary>
    /// Loads every row whose foreign key to the user cascades or sets null on delete (roles, logins, claims, tokens,
    /// lookups, ...), read from the model so a new table is covered without changing the merge. Restricted keys are
    /// left: the merge moved those rows, or refused.
    /// </summary>
    private async Task LoadWhatDeletingCascadesTo(int userId, CancellationToken ct)
    {
        foreach (var fk in UserReferences.ForeignKeys(_context.Model))
        {
            if (fk.DeleteBehavior is DeleteBehavior.Restrict or DeleteBehavior.NoAction or DeleteBehavior.ClientNoAction)
                continue;
            var dependent = fk.DeclaringEntityType;
            var property = fk.Properties[0];
            var load = (Task)LoadReferencingMethod.MakeGenericMethod(dependent.ClrType)
                .Invoke(this, [property.Name, property.ClrType == typeof(int?), userId, ct])!;
            await load;
        }
    }

    private Task LoadReferencing<T>(string property, bool nullable, int userId, CancellationToken ct) where T : class
        => nullable
            ? _context.Set<T>().Where(e => EF.Property<int?>(e, property) == userId).LoadAsync(ct)
            : _context.Set<T>().Where(e => EF.Property<int>(e, property) == userId).LoadAsync(ct);

    /// <summary>
    /// One user can't be on two teams of a season at the same time, now or earlier (<see cref="TeamQueries.Memberships"/>), and
    /// which of the two the merged user should keep is a commissioner's call: refused before anything changes.
    /// </summary>
    private async Task ThrowIfOnDifferentTeamsInASeason(int mergeToId, int mergeFromId, CancellationToken ct)
    {
        var target = await _context.Teams.Rosters().Where(tp => tp.UserID == mergeToId)
            .Select(tp => new { tp.TeamID, tp.Team.SeasonID, tp.Team.Season.SeasonName })
            .ToListAsync(ct);
        var source = await _context.Teams.Rosters().Where(tp => tp.UserID == mergeFromId)
            .Select(tp => new { tp.TeamID, tp.Team.SeasonID })
            .ToListAsync(ct);
        var clash = target.FirstOrDefault(t => source.Any(s => s.SeasonID == t.SeasonID && s.TeamID != t.TeamID));
        if (clash is not null)
            throw new MergeConflictException($"Both users are on different teams in season {clash.SeasonName}. Remove one of them from their team first.");
        await ThrowIfOnDifferentTeamsAtTheSameTime(mergeToId, mergeFromId, ct);
    }

    /// <summary>Taking one of them off their team keeps that they were on it, so times that are over can clash too.</summary>
    private async Task ThrowIfOnDifferentTeamsAtTheSameTime(int mergeToId, int mergeFromId, CancellationToken ct)
    {
        var times = await _context.Teams.Memberships().Where(m => m.UserID == mergeToId || m.UserID == mergeFromId)
            .Join(_context.Teams, m => m.TeamID, t => t.TeamID, (m, t) => new { m.UserID, m.TeamID, m.SeasonID, m.From, m.Until, t.TeamName, t.Season.SeasonName })
            .ToListAsync(ct);
        var clash = (from kept in times.Where(t => t.UserID == mergeToId)
                     from gone in times.Where(t => t.UserID == mergeFromId)
                     where kept.SeasonID == gone.SeasonID && kept.TeamID != gone.TeamID
                         && (kept.From is null || gone.Until is null || kept.From < gone.Until) && (gone.From is null || kept.Until is null || gone.From < kept.Until)
                     select new { kept, gone }).FirstOrDefault();
        if (clash is not null)
            throw new MergeConflictException($"The two were on different teams of season {clash.kept.SeasonName} at the same time: {clash.kept.TeamName} and {clash.gone.TeamName}.",
                $"To merge them all the same, turn off Transfer Team Players on the merge page: the one kept stays with their own teams, and the other's time on {clash.gone.TeamName} is not taken over.");
    }

    /// <summary>
    /// Two rows for one player, stint and phase of a season can't both be kept, and which is right is a commissioner's
    /// call: refused before anything changes.
    /// </summary>
    private async Task ThrowIfBothHaveStatsForASeason(int mergeToId, int mergeFromId, CancellationToken ct)
    {
        var clash = await _context.PlayerSeasonStats
            .Where(PlayerSeasonStat.ClashesOnMerge(_context.PlayerSeasonStats, mergeFromId, mergeToId))
            .OrderBy(s => s.SeasonID).ThenBy(s => s.IsPlayoffs).ThenBy(s => s.StintIndex)
            .Select(s => new { s.StintIndex, s.IsPlayoffs, s.Season.SeasonName })
            .FirstOrDefaultAsync(ct);
        if (clash is not null)
            throw new MergeConflictException($"Both users have historical stats for {(clash.IsPlayoffs ? "the playoffs of " : "")}season {clash.SeasonName} (stint {clash.StintIndex}). Remove or fix one of them first.");
        var matchmaking = await _context.MatchmakingPlayerStats
            .Where(MatchmakingPlayerStat.ClashesOnMerge(_context.MatchmakingPlayerStats, mergeFromId, mergeToId))
            .OrderBy(s => s.MatchmakingSeasonID)
            .Select(s => s.MatchmakingSeason.Name)
            .FirstOrDefaultAsync(ct);
        if (matchmaking is not null)
            throw new MergeConflictException($"Both users have historical stats for {matchmaking}. Remove or fix one of them first.");
        var ladder = await _context.MatchmakingLadderRanks
            .Where(MatchmakingLadderRank.ClashesOnMerge(_context.MatchmakingLadderRanks, mergeFromId, mergeToId))
            .OrderBy(r => r.MatchmakingSeasonID)
            .Select(r => r.MatchmakingSeason.Name)
            .FirstOrDefaultAsync(ct);
        if (ladder is not null)
            throw new MergeConflictException($"Both users have a place on the ladder of {ladder}. Remove or fix one of them first.");
    }

    /// <summary>
    /// Both users playing one Late League match that is still going: one person twice, voting twice, and which of the two
    /// stays in it would change the vote. Refused until the match ends (<see cref="MatchedMatch.ReassignPlayer"/>).
    /// </summary>
    private async Task ThrowIfBothInAnActiveMatch(int mergeToId, int mergeFromId, CancellationToken ct)
    {
        var match = await _context.MatchedMatches
            .Where(m => m.Status == MatchedMatchStatus.Active)
            .Where(MatchedMatch.HasPlayer(mergeToId))
            .Where(MatchedMatch.HasPlayer(mergeFromId))
            .Select(m => (int?)m.Id)
            .FirstOrDefaultAsync(ct);
        if (match is not null)
            throw new MergeConflictException($"Both users are in Late League match {match}, which is still being played. Wait for it to end first.");
    }

    /// <summary>
    /// A user is never deleted with historical records left on it (their foreign keys are restricted): a merge that
    /// is told to delete the source but not to move them is refused before anything changes.
    /// </summary>
    private async Task ThrowIfHistoricalRecordsWouldBeLeft(int mergeFromId, MergeOptions options, CancellationToken ct)
    {
        var left = (!options.TransferSeasonStats && (await _context.PlayerSeasonStats.AnyAsync(x => x.UserID == mergeFromId, ct) || await _context.MatchmakingPlayerStats.AnyAsync(x => x.UserID == mergeFromId, ct)
                || await _context.MatchmakingLadderRanks.AnyAsync(x => x.UserID == mergeFromId, ct)))
            || (!options.TransferChampionships && await _context.Seasons.Championships().AnyAsync(x => x.UserID == mergeFromId, ct));
        if (left)
            throw new UserHasHistoricalStatsException(mergeFromId);
    }

    /// <summary>The source's season stats move to the target; a clash was refused before the merge. Its matchmaking
    /// seasons' too, and its places on their ladders.</summary>
    private async Task TransferSeasonStats(int mergeToId, int mergeFromId, CancellationToken ct)
    {
        var stats = await _context.PlayerSeasonStats.Where(x => x.UserID == mergeFromId).ToListAsync(ct);
        foreach (var stat in stats)
            stat.ReassignUser(mergeFromId, mergeToId);
        foreach (var stat in await _context.MatchmakingPlayerStats.Where(x => x.UserID == mergeFromId).ToListAsync(ct))
            stat.ReassignUser(mergeFromId, mergeToId);
        foreach (var rank in await _context.MatchmakingLadderRanks.Where(x => x.UserID == mergeFromId).ToListAsync(ct))
            rank.ReassignUser(mergeFromId, mergeToId);
        await _recorder.SaveChangesAsync(ct);
    }

    /// <summary>
    /// The source's championships move to the target, through each season that has one (<see cref="Season.MergeTitles"/>),
    /// except titles the target already holds for that season and tier ((SeasonID, Tier, UserID) is unique): one person
    /// listed twice on a roster under two gamertags.
    /// </summary>
    private async Task TransferChampionships(int mergeToId, int mergeFromId, CancellationToken ct)
    {
        var seasons = await _context.Seasons.WithChampionships()
            .Where(s => s.PlayerChampionships.Any(c => c.UserID == mergeFromId))
            .ToListAsync(ct);
        foreach (var season in seasons)
            season.MergeTitles(mergeFromId, mergeToId);
    }

    /// <summary>
    /// Pending gamertag claims about the source (its placeholder) can't stay as they are once it is gone: merged into
    /// another placeholder, they are about that one; merged into a real user, the user's own claim is settled as approved
    /// (the placeholder is theirs now) and anyone else's as rejected (it can't be theirs any more), so approving one never
    /// writes history onto the wrong account.
    /// </summary>
    private async Task SettleClaims(User mergeTo, int mergeFromId, int? decidedBy, CancellationToken ct)
    {
        // Decided by whoever made the merge, when it was made: the claims' own rules (GamertagClaim) say how
        var decidedAt = _time.GetUtcNow().UtcDateTime;
        var claims = await _context.GamertagClaims
            .Where(c => c.PlaceholderUserID == mergeFromId && c.Status == GamertagClaimStatus.Pending)
            .ToListAsync(ct);
        foreach (var claim in claims)
            claim.PlaceholderMergedInto(mergeTo, decidedBy, decidedAt);

        // Claims the source made (its own past gamertags, a Discord match about it) are the target's now; one the target
        // already has open or approved stays the only one (one per kind, user and gamertag)
        var made = await _context.GamertagClaims.Where(c => c.ClaimantUserID == mergeFromId).ToListAsync(ct);
        var targets = await _context.GamertagClaims.Where(GamertagClaim.Open).Where(c => c.ClaimantUserID == mergeTo.Id).ToListAsync(ct);
        foreach (var claim in made)
            claim.ClaimantMergedInto(mergeTo, targets, decidedBy, decidedAt);

        // Claims the source decided (a sysadmin's, or settled by a merge it made, this one included) were decided by the
        // target now: the decider has no foreign key, so nothing else would move it
        var decided = await _context.GamertagClaims.Where(c => c.DecidedByUserID == mergeFromId).ToListAsync(ct);
        foreach (var claim in decided.Concat(claims).Concat(made))
            claim.ReassignDecider(mergeFromId, mergeTo.Id);
    }

    /// <summary>
    /// The source's team memberships, those over too, move to the target. Where both are on the same team the target keeps its own row
    /// (which becomes the captain's if the source's was), and the source's goes: (UserID, TeamID) is unique.
    /// </summary>
    private async Task TransferTeamPlayers(int mergeToId, int mergeFromId, CancellationToken ct)
    {
        var teams = await _context.Teams.WithRosterHistory()
            .Where(t => t.TeamPlayers.Any(tp => tp.UserID == mergeFromId) || t.FormerPlayers.Any(tp => tp.UserID == mergeFromId)).ToListAsync(ct);
        // Where both are on a team the target's spot is kept and the source's goes: its provenance moves to the kept one
        var goneToKept = new Dictionary<string, string>();
        foreach (var team in teams)
        {
            var gone = team.TeamPlayers.FirstOrDefault(p => p.UserID == mergeFromId);
            var kept = team.TeamPlayers.FirstOrDefault(p => p.UserID == mergeToId);
            team.MergePlayer(mergeFromId, mergeToId);
            if (gone is not null && kept is not null)
                goneToKept[KeyOf(gone.TeamPlayerID)] = KeyOf(kept.TeamPlayerID);
        }
        // The captain moves before the source's row goes (Teams.CaptainID has no cascade).
        await _recorder.SaveChangesAsync(ct);

        // Saved on its own, not through the recorder: the import replaces the Read rows of what it reads again, so a row it
        // took since is not one an undo may need (it would be refused). An undo leaves them on the kept spot.
        if (goneToKept.Count > 0)
        {
            var keys = goneToKept.Keys.ToList();
            var entity = nameof(TeamPlayer);
            foreach (var row in await _context.HistoricalProvenance.Where(p => p.Entity == entity && keys.Contains(p.EntityKey)).ToListAsync(ct))
                row.MovedTo(goneToKept[row.EntityKey]);
            await _context.SaveChangesAsync(ct);
        }
    }

    private static string KeyOf(int id) => id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// UserExperience is only which game versions a user has played, keyed (UserID, GameVersionID): the key can't be
    /// changed, so the source's rows are removed and the target gets any versions it doesn't already have.
    /// </summary>
    private async Task TransferExperiences(User mergeTo, User mergeFrom, CancellationToken ct)
    {
        await _context.Entry(mergeTo).Collection(u => u.PersonExperiences).LoadAsync(ct);
        await _context.Entry(mergeFrom).Collection(u => u.PersonExperiences).LoadAsync(ct);
        mergeTo.TakeExperiencesFrom(mergeFrom);
    }

    /// <summary>
    /// The source's signups move to the target, except for seasons the target signed up for itself: (UserID, SeasonID)
    /// is unique, and the target's own signup (and availability) is the one kept. Withdrawals staff chose that the player can't sign up again from
    /// move the same way (the stricter wins: one is kept, the target's when both have one).
    /// </summary>
    private async Task TransferSignups(int mergeToId, int mergeFromId, CancellationToken ct)
    {
        var signups = await _context.SeasonSignups.Where(x => x.UserID == mergeFromId).ToListAsync(ct);
        var targetSeasons = await _context.SeasonSignups.Where(x => x.UserID == mergeToId).Select(x => x.SeasonID).ToListAsync(ct);
        foreach (var signup in signups)
        {
            if (targetSeasons.Contains(signup.SeasonID))
            {
                signup.Withdraw();
                _context.SeasonSignups.Remove(signup);
            }
            else
                signup.MoveToUser(mergeToId);
        }

        // A withdrawal staff chose they can't sign up again from keeps: the stricter one wins, so it moves to the target, or the target's own stays
        var withdrawals = await _context.SignupWithdrawals.Where(x => x.UserID == mergeFromId).ToListAsync(ct);
        var targetWithdrawn = await _context.SignupWithdrawals.Where(x => x.UserID == mergeToId).Select(x => x.SeasonID).ToListAsync(ct);
        foreach (var withdrawal in withdrawals)
        {
            if (targetWithdrawn.Contains(withdrawal.SeasonID))
                _context.SignupWithdrawals.Remove(withdrawal);
            else
                withdrawal.MoveToUser(mergeToId);
        }
    }

    /// <summary>
    /// The source's matched players (and through them its winner and kick votes) move to the target, each by its match
    /// (<see cref="MatchedMatch.ReassignPlayer"/>): in an ended match the target played too, the source's player goes. Its record
    /// is combined: wins and losses add up, MMR is the average of the two weighted by games played (the target's if
    /// neither played), and the streaks are those of whichever account has the games (the target's if both).
    /// A queued source leaves the queue.
    /// </summary>
    private async Task TransferMatchmaking(User mergeTo, User mergeFrom, CancellationToken ct)
    {
        var matches = await _context.MatchedMatches
            .Where(MatchedMatch.HasPlayer(mergeFrom.Id))
            .WithPlayersAndVotes()
            .ToListAsync(ct);
        foreach (var match in matches)
        {
            // Refused before the merge began (ThrowIfBothInAnActiveMatch): only a match the queue started since gets here. A race,
            // not a conflict to settle: not a MergeConflictException, which callers take to mean nothing changed and carry
            // on. This fails the request, and its context rolls the transaction back.
            if (match.ReassignPlayer(mergeFrom.Id, mergeTo.Id) is PlayerReassignment.BothInActiveMatch)
                throw new InvalidOperationException($"Both users joined Late League match {match.Id} while they were being merged; nothing was merged.");
        }

        // The MMR the weighing moved, kept for the MMR's history
        if (mergeTo.TakeLateLeagueRecordFrom(mergeFrom) is { } weighed)
            _context.MmrChanges.Add(weighed);

        // Staff's strikes against the source, their MMR adjustments of it and its other MMR changes are the target's (their
        // user keys are restricted)
        foreach (var strike in await _context.PlayerStrikes.Where(PlayerStrike.Of(mergeFrom.Id)).ToListAsync(ct))
            strike.ReassignTo(mergeTo.Id);
        foreach (var adjustment in await _context.MmrAdjustments.Where(a => a.UserID == mergeFrom.Id).ToListAsync(ct))
            adjustment.ReassignTo(mergeTo.Id);
        foreach (var change in await _context.MmrChanges.Where(c => c.UserID == mergeFrom.Id).ToListAsync(ct))
            change.ReassignTo(mergeTo.Id);

        var queued = await _context.QueuedPlayer.FirstOrDefaultAsync(QueuedPlayer.Of(mergeFrom.Id), ct);
        if (queued is not null)
        {
            queued.Leave();
            _context.QueuedPlayer.Remove(queued);
        }
    }

    /// <summary>
    /// A deleted source's chat spend joins the target's, month by month (<see cref="ChatMonth.TakeFrom"/>), so the target's monthly limit
    /// counts it; the source's chosen model is the target's when the target chose none. Only when the source is deleted (they have no
    /// foreign key, so it would leave them behind): a source kept keeps its own month and choice. Kept out of the merge's manifest
    /// (saved with the audit record, not through the recorder): the target's month and choice change with every paid reply and pick,
    /// and an undo refuses rows changed since, so they would soon block it. An undo therefore leaves the moved spend (and choice) with
    /// the target: the restored source starts the month again at none spent.
    /// </summary>
    private async Task TransferChat(int mergeToId, int mergeFromId, CancellationToken ct)
    {
        var months = await _context.ChatMonths.Where(m => m.UserID == mergeFromId || m.UserID == mergeToId).ToListAsync(ct);
        foreach (var from in months.Where(m => m.UserID == mergeFromId))
        {
            var to = months.FirstOrDefault(m => m.UserID == mergeToId && m.Month == from.Month);
            if (to is null)
            {
                to = ChatMonth.Begin(mergeToId, from.Month);
                _context.ChatMonths.Add(to);
            }
            to.TakeFrom(from);
            _context.ChatMonths.Remove(from);
        }

        var choices = await _context.ChatChoices.Where(c => c.UserID == mergeFromId || c.UserID == mergeToId).ToListAsync(ct);
        if (choices.FirstOrDefault(c => c.UserID == mergeFromId) is not { } chosen)
            return;
        if (choices.All(c => c.UserID != mergeToId))
        {
            var moved = ChatChoice.Make(mergeToId);
            if (chosen.Model is { } model)
                moved.Choose(model);
            moved.SetAutoApprove(chosen.AutoApprove);
            _context.ChatChoices.Add(moved);
        }
        _context.ChatChoices.Remove(chosen);
    }

    /// <summary>The staff audit log's entries the source made are the target's (its actor key is restricted).</summary>
    private async Task TransferStaffActions(int mergeToId, int mergeFromId, CancellationToken ct)
    {
        foreach (var action in await _context.StaffActions.Where(x => x.ActorUserID == mergeFromId).ToListAsync(ct))
            action.ReassignActor(mergeFromId, mergeToId);
    }

    /// <summary>Reschedule requests the source made or decided are the target's (both foreign keys are restricted).</summary>
    private async Task TransferReschedules(int mergeToId, int mergeFromId, CancellationToken ct)
    {
        var reschedules = await _context.MatchReschedules
            .Where(x => x.RequestedByUserID == mergeFromId || x.ApprovedByUserID == mergeFromId)
            .ToListAsync(ct);
        foreach (var reschedule in reschedules)
            reschedule.ReassignUser(mergeFromId, mergeToId);
    }

    /// <summary>Trades the source was in, offered, answered or decided are the target's (their foreign keys are restricted).</summary>
    private async Task TransferTrades(int mergeToId, int mergeFromId, CancellationToken ct)
    {
        var trades = await _context.Trades
            .Where(t => t.PlayerUserID == mergeFromId || t.OtherPlayerUserID == mergeFromId || t.OfferedByUserID == mergeFromId
                || t.AnsweredByUserID == mergeFromId || t.DecidedByUserID == mergeFromId)
            .ToListAsync(ct);
        foreach (var trade in trades)
            trade.ReassignUser(mergeFromId, mergeToId);
    }


    /// <summary>
    /// A login-only account (signed in with Discord, never linked by the bot) has no DiscordUserID. Its Discord login key is the
    /// Discord user ID, so the target is linked from it: when the source had no link of its own, the target has none, the sysadmin
    /// moves Discord and the logins, and that Discord user is known and not linked to anyone else.
    /// </summary>
    private async Task LinkDiscordFromLogin(User mergeTo, List<UserLogin> logins, long? sourceDiscord, MergeOptions options, CancellationToken ct)
    {
        // What the records say first: CodeQL's cs/user-controlled-bypass flags the request's options alone guarding a sign-in
        if (sourceDiscord is not null || mergeTo.DiscordUserID is not null || !(options.TransferDiscord && options.TransferLogins))
            return;
        var discordLogin = logins.FirstOrDefault(l => l.LoginProvider == DiscordProvider);
        if (discordLogin is null || !long.TryParse(discordLogin.ProviderKey, out var discordUserId))
            return;

        var known = await _context.DiscordUsers.AnyAsync(d => d.DiscordUserID == discordUserId, ct);
        var linkedElsewhere = await _context.Users.AnyAsync(u => u.DiscordUserID == discordUserId, ct);
        if (!known || linkedElsewhere)
            return;
        // Linked, or refused (DiscordLinking.LinkedToOther) for a target linked to another Discord account: it keeps that
        // one, and only the login moves. Either way the merge goes on.
        _ = mergeTo.LinkDiscord(discordUserId);
    }

    private const string DiscordProvider = "Discord";
}

/// <summary>A user to merge does not exist, e.g. a second request after the first merge already deleted the source.</summary>
public class UserNotFoundException(int userId) : Exception("Did not find user " + userId)
{
    public int UserId { get; } = userId;
}

public class MergeOptions
{
    /// <summary>Moves the bot's Discord link (DiscordUserID) to the target. When the source has none, the target has none
    /// and <see cref="TransferLogins"/> is on, the link is taken from the source's Discord login if that Discord user is known.</summary>
    public bool TransferDiscord { get; set; } = true;
    /// <summary>Moves every external login (any provider, e.g. "Sign in with Discord") to the target, so it then signs in as the target.
    /// With this off and <see cref="DeleteMergeFrom"/> on, the source's logins are deleted with it.</summary>
    public bool TransferLogins { get; set; } = true;
    public bool TransferXbox { get; set; } = true;
    public bool TransferTeamPlayers { get; set; } = true;
    public bool TransferExperiences { get; set; } = true;
    public bool TransferSignups { get; set; } = true;
    public bool TransferSeasonStats { get; set; } = true;
    public bool TransferChampionships { get; set; } = true;
    public bool DeleteMergeFrom { get; set; } = true;

    /// <summary>What caused the merge, for its audit record (<see cref="UserMerge"/>).</summary>
    public MergeTrigger Trigger { get; set; } = MergeTrigger.Manual;
    /// <summary>Why, e.g. "claim 12", for the audit record.</summary>
    public string? Reason { get; set; }
    /// <summary>Who caused it; the signed-in user when null.</summary>
    public int? TriggeredByUserID { get; set; }

    /// <summary>The default transfers, recorded as caused by <paramref name="trigger"/>.</summary>
    public static MergeOptions For(MergeTrigger trigger, string? reason = null, int? triggeredByUserId = null)
        => new() { Trigger = trigger, Reason = reason, TriggeredByUserID = triggeredByUserId };
}

/// <summary>The two users can't be merged as they are, e.g. both are on different teams in one season.</summary>
/// <param name="message">What clashes: a player joining their own accounts reads it too.</param>
/// <param name="sysadminAdvice">What a sysadmin can do about it, where they merge; null for nothing more.</param>
public class MergeConflictException(string message, string? sysadminAdvice = null) : Exception(message)
{
    /// <summary>What clashes, and what a sysadmin can do: for where they merge.</summary>
    public string ForSysadmins => sysadminAdvice is null ? Message : $"{Message} {sysadminAdvice}";
}

/// <summary>
/// The two users could be merged when it began, but not by the time the draft locks were held: a sale finished meanwhile. Not a
/// <see cref="MergeConflictException"/>, which callers take to mean nothing was changed and the transaction they began is
/// theirs to carry on with; this one fails the request, and whoever began the transaction rolls it back.
/// </summary>
public class MergeRacedException(string message, Exception inner) : InvalidOperationException(message, inner);

/// <summary>
/// A user with historical stats or championships can't be deleted (the foreign keys are restricted): merge it
/// into the account they belong to instead, which moves them.
/// </summary>
public class UserHasHistoricalStatsException(int userId)
    : Exception($"User {userId} has historical stats; merge instead of deleting.")
{
    public int UserId { get; } = userId;
}
