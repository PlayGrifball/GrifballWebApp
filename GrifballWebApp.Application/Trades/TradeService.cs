using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Queries;
using GrifballWebApp.Application.Teams;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.Trades;

/// <summary>Who is looking at trades: their user (null: signed out), and whether they are staff.</summary>
public sealed record TradeViewer(int? UserID, bool IsStaff)
{
    public static readonly TradeViewer Staff = new(null, true);
}

/// <summary>
/// A season's trades (#24): a captain offers one, the other captain answers, staff decide. The rules are <see cref="Trade"/>'s;
/// this loads what they need and runs a season's changes one at a time (the season's lock, which the draft's take too), so
/// each reads the rosters and the trade as the one before it left them.
/// </summary>
public class TradeService
{
    public const string NotYourTeam = "Only a team's captain can offer its players.";
    public const string NotYourAnswer = "Only the other team's captain can answer this trade.";
    public const string NotYourOffer = "Only the captain of the team that offered this trade can withdraw it.";
    public const string NoSuchTrade = "There is no such trade.";
    public const string AlreadyOffered = "Those two players are already in an open trade with each other.";
    public const string NotAccepted = "The other captain hasn't accepted this trade yet.";

    public const string OwnTrade = "You are part of this trade: another commissioner or sysadmin has to decide it.";

    private const string UnknownName = "Unknown Spartan";

    private readonly IApplicationDbContext _context;
    private readonly IDatabaseLocks _locks;
    private readonly TimeProvider _time;

    public TradeService(IApplicationDbContext context, IDatabaseLocks locks, TimeProvider? time = null)
    {
        _context = context;
        _locks = locks;
        _time = time ?? TimeProvider.System;
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    /// <summary>
    /// The captain <paramref name="byUserID"/> offers a player of the team they captain in the season for another team's. Returns
    /// the trade's ID; refused (<see cref="TradeRefusedException"/>) when they captain none, or the trade can't be.
    /// </summary>
    public async Task<int> OfferAsync(int seasonID, OfferTradeDto dto, int byUserID, CancellationToken ct = default)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(ct);
        await _locks.LockSeasonRowAsync(seasonID, ct);
        var season = await _context.Seasons.FirstOrDefaultAsync(s => s.SeasonID == seasonID, ct)
            ?? throw new TradeRefusedException("There is no such season.", StatusCodes.Status404NotFound);
        var teams = _context.Teams.WithRoster().Where(t => t.SeasonID == seasonID);
        var team = await teams.Where(Team.CaptainedBy(byUserID)).FirstOrDefaultAsync(ct)
            ?? throw new TradeRefusedException(NotYourTeam, StatusCodes.Status403Forbidden);
        var otherTeam = await teams.FirstOrDefaultAsync(t => t.TeamPlayers.Any(p => p.UserID == dto.OtherPlayerUserID), ct)
            ?? throw new TradeRefusedException("The player you want is on no team of this season.");
        var offered = Trade.Offer(await AsOfNow(season, ct), team, dto.PlayerUserID, otherTeam, dto.OtherPlayerUserID, byUserID);
        if (offered.Trade is not { } trade)
            throw Refusal(offered.Result, offered.Why, NotYourTeam);
        // The same trade, either way round, still open between the same two teams: one of a team a player has left can't happen
        // any more, and stops nobody
        if (await _context.Trades.Where(Trade.Open).AnyAsync(t =>
            (t.TeamID == team.TeamID && t.OtherTeamID == otherTeam.TeamID && t.PlayerUserID == dto.PlayerUserID && t.OtherPlayerUserID == dto.OtherPlayerUserID)
                || (t.TeamID == otherTeam.TeamID && t.OtherTeamID == team.TeamID && t.PlayerUserID == dto.OtherPlayerUserID && t.OtherPlayerUserID == dto.PlayerUserID), ct))
            throw new TradeRefusedException(AlreadyOffered, StatusCodes.Status409Conflict);
        _context.Trades.Add(trade);
        await _context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return trade.TradeID;
    }

    /// <summary>The other team's captain accepts it, for staff to decide next, or declines it.</summary>
    public Task AnswerAsync(int tradeID, bool accept, int byUserID, CancellationToken ct = default)
        => ChangeAsync(tradeID, (trade, season) => trade.Answer(accept, byUserID, season), NotYourAnswer, ct);

    /// <summary>The offering team's captain takes it back, until it is decided.</summary>
    public Task WithdrawAsync(int tradeID, int byUserID, CancellationToken ct = default)
        => ChangeAsync(tradeID, (trade, season) => trade.Withdraw(byUserID, season.Now), NotYourOffer, ct);

    /// <summary>A commissioner or sysadmin approves it, and both players change teams, or rejects it.</summary>
    public Task DecideAsync(int tradeID, DecideTradeDto dto, int staffUserID, CancellationToken ct = default)
        => ChangeAsync(tradeID, (trade, season) => trade.Decide(dto.Approve, staffUserID, dto.Notes, season), NotYourTeam, ct);

    /// <summary>One step of a trade, everything it asks read again under the season's lock.</summary>
    private async Task ChangeAsync(int tradeID, Func<Trade, TradeSeason, TradeResult> step, string notTheCaptain, CancellationToken ct)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(ct);
        var seasonID = await _context.Trades.Where(t => t.TradeID == tradeID).Select(t => (int?)t.SeasonID).FirstOrDefaultAsync(ct)
            ?? throw new TradeRefusedException(NoSuchTrade, StatusCodes.Status404NotFound);
        await _locks.LockSeasonRowAsync(seasonID, ct);
        var trade = await WithTeams(_context.Trades).FirstOrDefaultAsync(t => t.TradeID == tradeID, ct)
            ?? throw new TradeRefusedException(NoSuchTrade, StatusCodes.Status404NotFound);
        var season = await AsOfNow(trade.Season, ct);
        var result = step(trade, season);
        if (result is not TradeResult.Done)
            throw Refusal(result, result is TradeResult.NotPossible ? trade.WhyNotPossible(season) : null, notTheCaptain);
        await _context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private static TradeRefusedException Refusal(TradeResult result, string? why, string notTheCaptain) => result switch
    {
        TradeResult.NotTheCaptain => new(notTheCaptain, StatusCodes.Status403Forbidden),
        TradeResult.OwnTrade => new(OwnTrade, StatusCodes.Status403Forbidden),
        TradeResult.NotesTooLong => new($"Notes are at most {Trade.NotesMaxLength} characters."),
        TradeResult.NotAccepted => new(NotAccepted, StatusCodes.Status409Conflict),
        TradeResult.TooLate => new("This trade was already answered, withdrawn or decided.", StatusCodes.Status409Conflict),
        _ => new(why ?? "This trade can't happen."),
    };

    /// <summary>A trade with all its rules read: its season, and both teams with their rosters.</summary>
    private static IQueryable<Trade> WithTeams(IQueryable<Trade> trades) => trades
        .Include(t => t.Season)
        .Include(t => t.Team.TeamPlayers)
        .Include(t => t.OtherTeam.TeamPlayers)
        .AsSplitQuery();

    private async Task<TradeSeason> AsOfNow(Season season, CancellationToken ct) => (await AsOfNow([season], ct))[season.SeasonID];

    /// <summary>Each of <paramref name="seasons"/> as its trades need it, by its ID.</summary>
    private async Task<Dictionary<int, TradeSeason>> AsOfNow(IEnumerable<Season> seasons, CancellationToken ct)
    {
        var now = Now;
        var byID = seasons.DistinctBy(s => s.SeasonID).ToDictionary(s => s.SeasonID);
        var ids = byID.Keys.ToList();
        var open = await RosterRules.OpenToStaffAsync(_context, ids, now, ct);
        var theirs = _context.Seasons.Where(s => ids.Contains(s.SeasonID));
        var inPlayoffs = await theirs.Where(Season.ReachedPlayoffs).Select(s => s.SeasonID).ToListAsync(ct);
        var played = await theirs.Where(Season.PlayoffsPlayed).Select(s => s.SeasonID).ToListAsync(ct);
        return byID.Values.ToDictionary(s => s.SeasonID, s => new TradeSeason(s, open.Contains(s.SeasonID), inPlayoffs.Contains(s.SeasonID), now, played.Contains(s.SeasonID)));
    }

    /// <summary>The season's trades <paramref name="viewer"/> may see, newest first (<see cref="Shown"/>).</summary>
    public Task<List<TradeDto>> ListAsync(int seasonID, TradeViewer viewer, CancellationToken ct = default)
        => Shown(_context.Trades.Where(t => t.SeasonID == seasonID), viewer, ct);

    /// <summary>The trades both captains agreed to, in every season, for the staff member <paramref name="staffUserID"/> to decide (but their own): the one waiting longest first.</summary>
    public async Task<List<TradeDto>> ListWaitingAsync(int staffUserID, CancellationToken ct = default)
        => [.. (await Shown(_context.Trades.Where(Trade.AwaitsDecision), new TradeViewer(staffUserID, true), ct)).OrderBy(t => t.AnsweredAt)];

    /// <summary>How many trades wait for staff.</summary>
    public Task<int> CountWaitingAsync(CancellationToken ct = default) => _context.Trades.Where(Trade.AwaitsDecision).CountAsync(ct);

    /// <summary>
    /// A team's trades as its page shows them, with the players its captain can offer and ask for when <paramref name="viewer"/>
    /// is them. Null when there is no such team.
    /// </summary>
    public async Task<TeamTradesDto?> TeamAsync(int teamID, TradeViewer viewer, CancellationToken ct = default)
    {
        var team = await _context.Teams.AsNoTracking().Include(t => t.Season).Include(t => t.Captain).FirstOrDefaultAsync(t => t.TeamID == teamID, ct);
        if (team is null)
            return null;
        var isCaptain = viewer.UserID is int userID && team.IsCaptainedBy(userID);
        var closed = (await AsOfNow(team.Season, ct)).WhyClosed;
        return new TeamTradesDto
        {
            IsCaptain = isCaptain,
            WhyClosed = closed,
            Trades = await Shown(_context.Trades.Where(t => t.TeamID == teamID || t.OtherTeamID == teamID), viewer, ct),
            Teams = isCaptain && closed is null ? await Tradable(team.SeasonID, teamID, ct) : [],
        };
    }

    /// <summary>
    /// The seasons <paramref name="captainUserID"/> captains a team in that take trades, latest first, each with who can be traded,
    /// their own team first.
    /// </summary>
    public async Task<List<SeasonTradablesDto>> TradableForAsync(int captainUserID, CancellationToken ct = default)
    {
        var teams = await _context.Teams.AsNoTracking().Include(t => t.Season).Where(Team.CaptainedBy(captainUserID))
            .Where(t => t.Season.HistoricalSourceID == null).OrderByDescending(t => t.SeasonID).ToListAsync(ct);
        var open = new List<SeasonTradablesDto>();
        foreach (var team in teams.Where(t => !t.Season.HasEndedAt(Now)))
        {
            if ((await AsOfNow(team.Season, ct)).WhyClosed is null)
                open.Add(new SeasonTradablesDto { SeasonID = team.SeasonID, Teams = await Tradable(team.SeasonID, team.TeamID, ct) });
        }
        return open;
    }

    /// <summary>The open trades of the teams <paramref name="captainUserID"/> captains, newest first.</summary>
    public Task<List<TradeDto>> ListOpenOfAsync(int captainUserID, CancellationToken ct = default)
        => Shown(_context.Trades.Where(Trade.Open).Where(t => t.Team.Captain.UserID == captainUserID || t.OtherTeam.Captain.UserID == captainUserID),
            new TradeViewer(captainUserID, false), ct);

    /// <summary>Whether the trade waits for staff.</summary>
    public Task<bool> AwaitsDecisionAsync(int tradeID, CancellationToken ct = default)
        => _context.Trades.Where(Trade.AwaitsDecision).AnyAsync(t => t.TradeID == tradeID, ct);

    /// <summary>The season's teams with their players but the captains, <paramref name="firstTeamID"/> first, then by name.</summary>
    private async Task<List<TradeTeamDto>> Tradable(int seasonID, int firstTeamID, CancellationToken ct)
    {
        var teams = await _context.Teams.WithRoster().AsNoTracking().Where(t => t.SeasonID == seasonID).ToListAsync(ct);
        var names = await Names(teams.SelectMany(t => t.TeamPlayers).Select(p => p.UserID), ct);
        return [.. teams
            .Select(t => new TradeTeamDto
            {
                TeamID = t.TeamID,
                TeamName = t.TeamName,
                Players = [.. t.TeamPlayers.Where(p => !t.IsCaptainedBy(p.UserID))
                    .Select(p => new TradePlayerDto { UserID = p.UserID, Name = names.GetValueOrDefault(p.UserID, UnknownName) })
                    .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)],
            })
            .OrderBy(t => t.TeamID == firstTeamID ? 0 : 1)
            .ThenBy(t => t.TeamName, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// Trades as <paramref name="viewer"/> may see them, newest first: an approved one is anyone's; the rest (offers, and those that
    /// came to nothing) are staff's and the two teams' captains'.
    /// </summary>
    private async Task<List<TradeDto>> Shown(IQueryable<Trade> trades, TradeViewer viewer, CancellationToken ct)
    {
        if (!viewer.IsStaff)
        {
            trades = viewer.UserID is int userID
                ? trades.Where(t => t.Status == TradeStatus.Approved || t.Team.Captain.UserID == userID || t.OtherTeam.Captain.UserID == userID)
                : trades.Where(t => t.Status == TradeStatus.Approved);
        }
        var shown = await WithTeams(trades).AsNoTrackingWithIdentityResolution()
            .OrderByDescending(t => t.OfferedAt).ThenByDescending(t => t.TradeID)
            .ToListAsync(ct);
        var seasons = await AsOfNow(shown.Select(t => t.Season), ct);
        var names = await Names(shown.SelectMany(t => new[] { t.PlayerUserID, t.OtherPlayerUserID }), ct);
        return [.. shown.Select(t => AsDto(t, seasons[t.SeasonID], viewer, names))];
    }

    private static TradeDto AsDto(Trade trade, TradeSeason season, TradeViewer viewer, Dictionary<int, string> names)
    {
        var captainsTeam = viewer.UserID is int me && trade.Team.IsCaptainedBy(me);
        var captainsOther = viewer.UserID is int them && trade.OtherTeam.IsCaptainedBy(them);
        TradeSideDto Side(Team team, int playerUserID) => new()
        {
            TeamID = team.TeamID,
            TeamName = team.TeamName,
            PlayerUserID = playerUserID,
            Player = names.GetValueOrDefault(playerUserID, UnknownName),
        };
        return new TradeDto
        {
            TradeID = trade.TradeID,
            SeasonID = trade.SeasonID,
            SeasonName = trade.Season.SeasonName,
            Team = Side(trade.Team, trade.PlayerUserID),
            OtherTeam = Side(trade.OtherTeam, trade.OtherPlayerUserID),
            Status = trade.Status,
            OfferedAt = trade.OfferedAt,
            AnsweredAt = trade.AnsweredAt,
            DecidedAt = trade.DecidedAt,
            StaffNotes = viewer.IsStaff || captainsTeam || captainsOther ? trade.StaffNotes : null,
            WhyNotPossible = trade.IsOpen ? trade.WhyNotPossible(season) : null,
            CanAnswer = captainsOther && trade.Status is TradeStatus.Offered,
            CanDecide = viewer.IsStaff && trade.Status is TradeStatus.Accepted && !(viewer.UserID is int staff && trade.Involves(staff)),
            CanWithdraw = captainsTeam && trade.IsOpen,
        };
    }

    private async Task<Dictionary<int, string>> Names(IEnumerable<int> userIDs, CancellationToken ct)
    {
        var ids = userIDs.Distinct().ToList();
        return await _context.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).Select(User.Named).ToDictionaryAsync(n => n.UserID, n => n.Name ?? UnknownName, ct);
    }
}
