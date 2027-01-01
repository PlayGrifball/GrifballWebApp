using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.EventOrganizer;
using GrifballWebApp.Application.Queries;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GrifballWebApp.Application.Seasons;

/// <summary>
/// The season's players voting on its awards (#885). Staff set the awards up, open voting with a closing time they can change, and
/// close it early; a player on a team's roster votes once an award and may change it until voting closes; whoever has the most votes
/// wins, and the winners become drafts staff publish (<see cref="SeasonAwardService"/>). The rules are the season's
/// (<see cref="Season.CastVote"/>); this reads the roll (who is on a roster), saves and words a refusal. Nothing here, nor
/// anywhere, shows a count while voting is open, or who voted for whom.
/// </summary>
public class SeasonAwardVotingService
{
    private readonly IApplicationDbContext _context;
    private readonly TimeProvider _time;
    private readonly IDatabaseLocks _locks;

    public SeasonAwardVotingService(IApplicationDbContext context, IDatabaseLocks locks, TimeProvider? time = null)
    {
        _context = context;
        _locks = locks;
        _time = time ?? TimeProvider.System;
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    /// <summary>The season's voting as staff set it up.</summary>
    public async Task<AwardVotingDto> GetAsync(int seasonID, CancellationToken ct = default)
    {
        var season = await ReadAsync(seasonID, ct);
        return new AwardVotingDto
        {
            Stage = season.VotingStageAt(Now),
            OpenedAt = season.AwardVotingOpenedAt,
            ClosesAt = season.AwardVotingClosesAt,
            ClosedAt = season.AwardVotingClosedAt ?? (season.VotingIsDue(Now) ? season.AwardVotingClosesAt : null),
            IsCounted = season.AwardVotingClosedAt is not null,
            Awards = [.. season.Ballots.OrderBy(b => b.Position).Select(b => new AwardBallotDto { Name = b.Name, Candidates = b.Candidates })],
            IsSeasonOver = season.IsOverAt(Now),
            SeasonEndsAt = season.SeasonEnd,
            IsReopened = season.AwardVotingReopenedAt is not null,
            AnnouncedWinners = [.. season.AnnouncedVoteWinners()],
            LeftOff = season.VotingStageAt(Now) is AwardVotingStage.Open ? [.. season.AwardsLeftOffBallot()] : [],
        };
    }

    public async Task SetUpAsync(int seasonID, SetUpAwardVoteRequestDto request, CancellationToken ct = default)
    {
        await using var transaction = await LockAsync(seasonID, ct);
        var season = await LoadAsync(seasonID, ct);
        Require(season, season.SetUpVoting(request.Name, request.Candidates), request.Name);
        await _context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task RemoveAsync(int seasonID, string name, CancellationToken ct = default)
    {
        await using var transaction = await LockAsync(seasonID, ct);
        var season = await LoadAsync(seasonID, ct);
        Require(season, season.RemoveFromVoting(name), name);
        await _context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task OpenAsync(int seasonID, DateTime closesAt, CancellationToken ct = default)
    {
        await using var transaction = await LockAsync(seasonID, ct);
        var season = await LoadAsync(seasonID, ct);
        Require(season, season.OpenVoting(Utc(closesAt), Now), "");
        await _context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task ChangeCloseAsync(int seasonID, DateTime closesAt, CancellationToken ct = default)
    {
        await using var transaction = await LockAsync(seasonID, ct);
        var season = await LoadAsync(seasonID, ct);
        Require(season, season.ChangeVotingClose(Utc(closesAt), Now), "");
        await _context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>
    /// Opens closed voting again until <paramref name="closesAt"/> (<see cref="Season.ReopenVoting"/>): the votes are kept and the winners counted
    /// again. Refused without <paramref name="confirmAnnounced"/> when winners of the vote are announced already.
    /// </summary>
    public async Task ReopenAsync(int seasonID, DateTime closesAt, bool confirmAnnounced, CancellationToken ct = default)
    {
        await using var transaction = await LockAsync(seasonID, ct);
        var season = await LoadAsync(seasonID, ct);
        Require(season, season.ReopenVoting(Utc(closesAt), Now, confirmAnnounced), "");
        await _context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>What a voter is told who tries an award a reopened vote leaves off (an old ballot, a Discord command).</summary>
    public static string LeftOffBallot(string award) => $"{award.Trim()} isn't on the ballot: staff gave or changed that award by hand, and their choice stands.";

    /// <summary>What staff are told of the awards a reopened vote leaves off; empty when none are.</summary>
    public static string LeftOffNote(IReadOnlyCollection<string> awards)
        => awards.Count == 0 ? "" : $"Left off the ballot, as staff gave or changed them by hand: {string.Join(", ", awards)}.";

    /// <summary>What staff are told when they close a reopened vote by hand, or set it to end too soon.</summary>
    public const string ReopenedRunsItsTime = "A reopened vote can't be closed by hand: it ends at its closing time, which must be at least a day away.";

    /// <summary>What reopening a vote whose winners are announced means, for staff to confirm.</summary>
    public static string AnnouncedWarning(IEnumerable<string> awards)
        => $"The winners of {string.Join(", ", awards)} are announced already. They stay shown until you publish the new result, which then replaces them.";

    /// <summary>Closes open voting now and counts it: the winners are drafts. Under the season's lock, so a vote at that moment is counted or refused, never lost, and closing twice counts once.</summary>
    public async Task CloseAsync(int seasonID, CancellationToken ct = default)
    {
        await using var transaction = await LockAsync(seasonID, ct);
        var season = await LoadAsync(seasonID, ct);
        Require(season, season.CloseVoting(Now, await RollAsync(seasonID, ct)), "");
        await _context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>Counts the voting of every season whose closing time has passed; how many it closed. The job that runs every minute.</summary>
    public async Task<int> CloseDueAsync(CancellationToken ct = default)
    {
        var now = Now;
        var due = await _context.Seasons.AsNoTracking()
            .Where(s => s.AwardVotingOpenedAt != null && s.AwardVotingClosedAt == null && s.AwardVotingClosesAt <= now)
            .Select(s => s.SeasonID).ToListAsync(ct);
        var closed = 0;
        var failures = new List<Exception>();
        foreach (var seasonID in due)
        {
            try
            {
                // Under the lock the season is read again: staff may have closed it, or moved its closing time, meanwhile
                await using var transaction = await LockAsync(seasonID, ct);
                var season = await LoadAsync(seasonID, ct);
                if (season.CloseVotingIfDue(now, await RollAsync(seasonID, ct)))
                {
                    await _context.SaveChangesAsync(ct);
                    await transaction.CommitAsync(ct);
                    closed++;
                }
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // One season that can't be counted doesn't keep the others waiting: the job reports it once the rest are done
                failures.Add(new InvalidOperationException($"Season {seasonID}'s award voting could not be counted", e));
            }
            _context.ChangeTracker.Clear();
        }
        if (failures.Count > 0)
            throw new AggregateException("Award voting could not be counted", failures);
        return closed;
    }

    /// <summary>
    /// A transaction holding the season's row, so staff's changes, votes and the count of one season run one after the other. The context forgets
    /// what it read before: EF gives a tracked row back as it was, and another change may have been saved until now (a command reads, then changes).
    /// </summary>
    private async Task<IDbContextTransaction> LockAsync(int seasonID, CancellationToken ct)
    {
        var transaction = await _context.Database.BeginTransactionAsync(ct);
        await _locks.LockSeasonRowAsync(seasonID, ct);
        _context.ChangeTracker.Clear();
        return transaction;
    }

    /// <summary>The voting as <paramref name="userID"/> sees it: whether it is open, whether they may vote, and while it is open its awards, who they may choose and their own choices.</summary>
    public async Task<MyAwardVotingDto> GetMineAsync(int seasonID, int userID, CancellationToken ct = default)
    {
        var season = await ReadAsync(seasonID, ct);
        var stage = season.VotingStageAt(Now);
        var mine = new MyAwardVotingDto { Stage = stage, ClosesAt = season.AwardVotingClosesAt };
        if (stage is not AwardVotingStage.Open)
            return mine;
        var roll = await RollAsync(seasonID, ct);
        mine.CanVote = roll.Players.ContainsKey(userID);
        var players = roll.Players.OrderBy(p => p.Value.Name, StringComparer.OrdinalIgnoreCase)
            .Select(p => new AwardCandidateDto { UserID = p.Key, TeamID = p.Value.Team.TeamID, Name = p.Value.Name, TeamName = p.Value.Team.TeamName }).ToList();
        var teams = roll.Teams.Values.OrderBy(t => t.TeamName, StringComparer.OrdinalIgnoreCase)
            .Select(t => new AwardCandidateDto { TeamID = t.TeamID, Name = t.TeamName }).ToList();
        mine.LeftOff = [.. season.AwardsLeftOffBallot()];
        mine.Awards = [.. season.Ballots.Where(b => !mine.LeftOff.Contains(b.Name)).OrderBy(b => b.Position).Select(b =>
        {
            var choice = season.VoteOf(userID, b.Name);
            return new MyAwardBallotDto
            {
                Name = b.Name,
                Candidates = b.Candidates,
                Options = b.Candidates is AwardCandidates.Player ? players : teams,
                MyUserID = choice?.UserID,
                MyTeamID = choice?.TeamID,
            };
        })];
        return mine;
    }

    /// <summary>The player's vote on an award, or their changed vote.</summary>
    public async Task CastAsync(int seasonID, int userID, CastAwardVoteRequestDto request, CancellationToken ct = default)
    {
        await using var transaction = await LockAsync(seasonID, ct);
        var season = await LoadAsync(seasonID, ct);
        var result = season.CastVote(userID, request.Award, request.UserID, request.TeamID, await RollAsync(seasonID, ct), Now);
        var refusal = result switch
        {
            AwardVoteResult.Done => null,
            AwardVoteResult.NotOpen => "Voting on awards hasn't opened.",
            AwardVoteResult.Closed => "Voting on awards is closed.",
            AwardVoteResult.LeftOff => LeftOffBallot(request.Award),
            AwardVoteResult.NoSuchAward => $"There is no award called {request.Award.Trim()} to vote on.",
            AwardVoteResult.NotAVoter => "Only the season's players, those on a team's roster, vote on its awards.",
            _ => "Choose a player or team of the season, the kind this award takes.",
        };
        if (refusal is not null)
            throw new SeasonRefusedException(refusal, result is AwardVoteResult.NotAVoter ? StatusCodes.Status403Forbidden : StatusCodes.Status400BadRequest);
        await _context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private static DateTime Utc(DateTime time) => time.Kind is DateTimeKind.Local ? time.ToUniversalTime() : DateTime.SpecifyKind(time, DateTimeKind.Utc);

    /// <summary>The season for a change, under its lock.</summary>
    private Task<Season> LoadAsync(int seasonID, CancellationToken ct) => FindAsync(_context.Seasons, seasonID, ct);

    /// <summary>The season to read only: nothing of it is tracked.</summary>
    private Task<Season> ReadAsync(int seasonID, CancellationToken ct) => FindAsync(_context.Seasons.AsNoTrackingWithIdentityResolution(), seasonID, ct);

    private static async Task<Season> FindAsync(IQueryable<Season> seasons, int seasonID, CancellationToken ct)
        => await seasons.WithVoting().Include(s => s.PlayerChampionships).FirstOrDefaultAsync(s => s.SeasonID == seasonID, ct)
            ?? throw new SeasonRefusedException(SeasonAwardService.NoSuchSeason, StatusCodes.Status404NotFound);

    /// <summary>The season's players, those on a team's roster (captains included), by the names they are shown by, and its teams.</summary>
    private async Task<VotingRoll> RollAsync(int seasonID, CancellationToken ct)
    {
        var teams = await _context.Teams.Where(t => t.SeasonID == seasonID).ToListAsync(ct);
        var rows = await _context.Teams.Where(t => t.SeasonID == seasonID).Rosters().Select(p => new { p.UserID, p.TeamID }).ToListAsync(ct);
        var ids = rows.Select(r => r.UserID).Distinct().ToList();
        var names = await _context.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).Select(User.Named).ToListAsync(ct);
        var players = new Dictionary<int, VotingPlayer>();
        foreach (var row in rows)
            players.TryAdd(row.UserID, new VotingPlayer(names.Find(n => n.UserID == row.UserID)?.Name ?? $"User {row.UserID}", teams.First(t => t.TeamID == row.TeamID)));
        return new VotingRoll(players, teams.ToDictionary(t => t.TeamID));
    }

    private static void Require(Season season, AwardVotingResult result, string name)
    {
        var refusal = result switch
        {
            AwardVotingResult.Done => null,
            AwardVotingResult.NameNeeded => "An award needs a name.",
            AwardVotingResult.NameTaken => $"The season has an award called {name.Trim()} already.",
            AwardVotingResult.NoSuchAward => $"There is no award called {name.Trim()} on the ballot.",
            AwardVotingResult.VotingStarted => "Voting has opened: awards can't be set up or taken off now.",
            AwardVotingResult.AlreadyOpened => "Voting has been opened already.",
            AwardVotingResult.NothingToVoteOn => "Set up an award to vote on first.",
            AwardVotingResult.ClosingInThePast => "Voting must close later than now.",
            AwardVotingResult.Imported => "A season imported from the archive has no award voting.",
            AwardVotingResult.SeasonNotOver => SeasonAwardService.NotOverYet(season),
            AwardVotingResult.NotClosed => "Only voting that has closed can be reopened.",
            AwardVotingResult.ReopenedRunsItsTime or AwardVotingResult.ClosingTooSoon => ReopenedRunsItsTime,
            AwardVotingResult.AlreadyAnnounced => AnnouncedWarning(season.AnnouncedVoteWinners()) + " Confirm to reopen the vote.",
            _ => "Voting isn't open.",
        };
        if (refusal is not null)
            throw new SeasonRefusedException(refusal, result is AwardVotingResult.NoSuchAward ? StatusCodes.Status404NotFound : StatusCodes.Status400BadRequest);
    }
}
