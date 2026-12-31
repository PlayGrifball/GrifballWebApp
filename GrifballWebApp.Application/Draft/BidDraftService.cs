using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Queries;
using GrifballWebApp.Application.Teams;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.Draft;

/// <summary>
/// A season's bid draft (<see cref="BidDraft"/>) as the site, Discord and the agents' tools run it: its settings, the teams' money, the
/// players' values, the bids, and the sale of a player whose highest bid has stood its time. Each change holds the season's draft lock, so
/// two bids on a player are weighed one after the other. A refusal is a <see cref="TeamServiceException"/>, worded for who asked.
/// </summary>
public class BidDraftService(IApplicationDbContext context, IDatabaseLocks locks, TimeProvider? time = null)
{
    public const string NotABidDraft = "This season isn't drafted by bids";
    public const string NoLastBidDraft = "The league has no earlier bid draft with players bought in it";
    public const string CaptainsAreLocked = "Unlock the captains first: that pauses the draft";
    public const string SignedUpLate = "This player signed up after the draft finished, so they aren't up for bids: a commissioner adds them to a team with Change roster";

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    /// <summary>How the season is drafted, with the rules a bid draft of it has (the defaults until set); null: no such season.</summary>
    public virtual async Task<DraftSettingsDto?> SettingsAsync(int seasonID, CancellationToken ct = default)
    {
        var type = await context.Seasons.AsNoTracking().Where(s => s.SeasonID == seasonID).Select(s => (DraftType?)s.DraftType).FirstOrDefaultAsync(ct);
        if (type is null)
            return null;
        return Settings(type.Value, await context.BidDrafts.AsNoTracking().FirstOrDefaultAsync(d => d.SeasonID == seasonID, ct) ?? BidDraft.Of(seasonID));
    }

    private static DraftSettingsDto Settings(DraftType type, BidDraft draft) => new()
    {
        DraftType = type,
        Budget = draft.Budget,
        TeamSize = draft.TeamSize,
        MinimumBid = draft.MinimumBid,
        MinimumRaise = draft.MinimumRaise,
        BidSeconds = draft.BidSeconds,
    };

    /// <summary>The season's bid draft as its board shows it; null for a season drafted in turns.</summary>
    public virtual async Task<BidDraftDto?> BoardAsync(int seasonID, CancellationToken ct = default)
    {
        if (await context.ReadBidDraftBoardAsync(seasonID, ct) is not { } board)
            return null;
        var (draft, teams, pool) = (board.Draft, board.Teams, board.Pool());
        var captained = teams.Where(t => CaptainOf(t) is not null).ToList();
        var shown = pool.Concat(captained.Select(t => CaptainOf(t)!.Value)).ToList();
        var names = await context.NamesOfAsync(shown, ct);
        string Name(int userID) => names.GetValueOrDefault(userID) ?? "Unknown Spartan";
        var stage = board.Stage;
        // A game was reported or a roster changed with players left: no one picks them any more, nor sets anything
        if (stage is BidDraftStage.PickingTheRest or BidDraftStage.Waiting && await RosterRules.DraftIsOverAsync(context, seasonID, Now, ct))
            stage = BidDraftStage.Over;
        return new BidDraftDto
        {
            SeasonID = seasonID,
            Settings = Settings(DraftType.Bid, draft),
            Stage = stage,
            BiddingEnded = draft.BiddingEnded,
            OnDeckCaptainID = stage is BidDraftStage.PickingTheRest && board.OnDeck is { } onDeck ? CaptainOf(onDeck) : null,
            Now = Now,
            Teams = [.. captained.Select(t => Money(draft, t, Name(CaptainOf(t)!.Value)))],
            Players = [.. pool
                .Select(u => (UserID: u, Bid: draft.OpenBidOn(u)))
                .Select(p => new BidPlayerDto
                {
                    PersonID = p.UserID,
                    Name = Name(p.UserID),
                    Value = draft.ValueOf(p.UserID),
                    LowestBid = draft.LowestBidOn(p.UserID),
                    HighestBid = p.Bid?.HighestBid,
                    TeamID = p.Bid?.TeamID,
                    EndsAt = p.Bid?.EndsAt,
                })
                .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)],
            BeforeLocking = board.CaptainsLocked ? [] : board.CheckBeforeLocking(names),
        };
    }

    /// <summary>A player of the bid draft who is up: their name and the lowest bid they take; null for anyone else. Three small reads, as a form that must open at once needs.</summary>
    public virtual async Task<(string Name, int LowestBid)?> PlayerUpAsync(int seasonID, int personID, CancellationToken ct = default)
    {
        var name = await context.SeasonSignups.AsNoTracking().Where(SeasonSignup.Of(seasonID, personID))
            .Where(SeasonSignup.InTheDraft)
            .Where(s => s.Season.DraftType == DraftType.Bid && !context.Teams.Rosters().Any(p => p.Team.SeasonID == seasonID && p.UserID == personID))
            .Select(s => s.User).Select(User.Named).Select(n => n.Name ?? "Unknown Spartan").FirstOrDefaultAsync(ct);
        if (name is null)
            return null;
        var draft = await context.BidDrafts.AsNoTracking().Include(d => d.Players.Where(p => p.UserID == personID)).FirstOrDefaultAsync(d => d.SeasonID == seasonID, ct);
        return (name, (draft ?? BidDraft.Of(seasonID)).LowestBidOn(personID));
    }

    /// <summary>Whether the player signed up once the bid draft was over, so is never up in it (<see cref="SeasonSignup.InTheDraft"/>).</summary>
    public virtual async Task<bool> SignedUpLateAsync(int seasonID, int personID, CancellationToken ct = default)
        => await context.SeasonSignups.AnyAsync(SeasonSignup.Of(seasonID, personID), ct)
            && !await context.SeasonSignups.Where(SeasonSignup.Of(seasonID, personID)).AnyAsync(SeasonSignup.InTheDraft, ct);

    /// <summary>What is said of a player who isn't among the draft's signups.</summary>
    private async Task<string> WhyNotUp(int seasonID, int personID, CancellationToken ct)
        => await SignedUpLateAsync(seasonID, personID, ct) ? SignedUpLate : "This player has not signed up";

    private static BidTeamDto Money(BidDraft draft, Team team, string captainName)
    {
        var money = draft.MoneyOf(team);
        return new BidTeamDto
        {
            TeamID = team.TeamID,
            CaptainID = CaptainOf(team)!.Value,
            CaptainName = captainName,
            TeamName = team.TeamName,
            Budget = money.Budget,
            TypedMoney = team.DraftMoney,
            CheckMoney = team.DraftMoneyToCheck,
            Spent = money.Spent,
            BidsOut = money.BidsOut,
            Left = money.Left,
            PlacesLeft = money.PlacesLeft,
            HighestNextBid = money.HighestNextBid,
        };
    }

    private static int? CaptainOf(Team team) => team.TeamPlayers.FirstOrDefault(p => team.IsCaptainedBy(p.UserID))?.UserID;

    /// <summary>
    /// Staff choose how the season is drafted and set a bid draft's rules. The type is chosen until the draft starts; the rules
    /// change only while the captains are unlocked.
    /// </summary>
    public virtual async Task SetSettingsAsync(int seasonID, DraftSettingsDto settings, CancellationToken ct = default)
    {
        if (!Enum.IsDefined(settings.DraftType))
            throw new TeamServiceException("There is no such draft type");
        await using var transaction = await context.Database.BeginTransactionAsync(ct);
        await context.LockSeasonDraftAsync(locks, seasonID, ct);
        var season = await context.Seasons.FirstOrDefaultAsync(s => s.SeasonID == seasonID, ct) ?? throw new TeamServiceException("Season does not exist");
        var hasPicks = await context.Teams.Rosters().AnyAsync(p => p.Team.SeasonID == seasonID && p.DraftRound != null, ct);
        var before = season.DraftType;
        switch (season.ChooseDraftType(settings.DraftType, hasPicks))
        {
            case SeasonDraftTypeResult.DraftStarted:
                throw new TeamServiceException("The draft has started: its type can't change now");
            case SeasonDraftTypeResult.Imported:
                throw new TeamServiceException("That season was imported from the historical archive and can't be edited here");
        }
        var draft = await context.BidDrafts.Include(d => d.Players).FirstOrDefaultAsync(d => d.SeasonID == seasonID, ct);
        // Drafted another way now: nothing of the bids, the values or the teams' money stays
        if (before != settings.DraftType && draft is not null)
            draft.Clear(await context.Teams.Where(t => t.SeasonID == seasonID).ToListAsync(ct));
        if (settings.DraftType is DraftType.Bid)
        {
            if (draft is null)
                context.BidDrafts.Add(draft = BidDraft.Of(seasonID));
            if (settings.Rules != draft.Rules)
                await ChangeRules(draft, settings.Rules, season.CaptainsLocked, ct);
        }
        await context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task ChangeRules(BidDraft draft, BidDraftRules rules, bool captainsLocked, CancellationToken ct)
    {
        if (captainsLocked)
            throw new TeamServiceException(CaptainsAreLocked);
        var teams = await context.Teams.WithRoster().Where(t => t.SeasonID == draft.SeasonID).ToListAsync(ct);
        switch (draft.Change(rules, teams))
        {
            case BidDraftResult.DoesNotFit:
                throw new TeamServiceException("What the teams have bought and bid already doesn't fit those settings");
            case BidDraftResult.InvalidRules:
                throw new TeamServiceException("Those bid draft settings don't work: the money must cover the lowest bid for every place, "
                    + $"a team has 2 to {BidDraft.MaxTeamSize} players, and a bid stands {BidDraft.MinBidSeconds} seconds to a week");
        }
    }

    /// <summary>
    /// Staff type teams' money (null: the season's amount), all or none of them; only while the captains are unlocked, but for the amount a
    /// team has already, which says a new captain's money was checked.
    /// </summary>
    public virtual async Task SetMoneyAsync(int seasonID, IReadOnlyCollection<TeamMoneyDto> money, CancellationToken ct = default)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(ct);
        var board = await LockedBoard(seasonID, ct);
        foreach (var typed in money)
        {
            var team = board.Teams.FirstOrDefault(t => t.TeamID == typed.TeamID) ?? throw new TeamServiceException("Team not found");
            var before = board.Draft.MoneyOf(team);
            if (board.CaptainsLocked && typed.Money != team.DraftMoney)
                throw new TeamServiceException(CaptainsAreLocked);
            switch (board.Draft.SetMoney(team, typed.Money))
            {
                case BidDraftResult.InvalidMoney:
                    throw new TeamServiceException($"A team's money is 0 to {BidDraft.MaxMoney}");
                case BidDraftResult.DoesNotFit:
                    throw new TeamServiceException($"{team.TeamName} has spent and bid {before.Spent + before.BidsOut} already: its money can't be less");
            }
        }
        await context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>Staff set what players (signed up) are worth, all or none of them; only while the captains are unlocked.</summary>
    public virtual async Task SetValuesAsync(int seasonID, IReadOnlyCollection<PlayerValueDto> values, CancellationToken ct = default)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(ct);
        var board = await LockedBoard(seasonID, ct);
        if (board.CaptainsLocked)
            throw new TeamServiceException(CaptainsAreLocked);
        if (values.FirstOrDefault(v => !board.SignedUp.Contains(v.PersonID)) is { } other)
            throw new TeamServiceException(await WhyNotUp(seasonID, other.PersonID, ct));
        foreach (var value in values)
        {
            var set = board.Draft.SetValue(value.PersonID, value.Value, board.Teams);
            if (set is BidDraftResult.InvalidValue)
                throw new TeamServiceException($"A player's value is 0 to {board.Draft.HighestFirstBid(board.Teams)}");
            if (set is BidDraftResult.IsCaptain)
                throw new TeamServiceException("A captain has no value: set their team's money instead");
            if (set is BidDraftResult.DoesNotFit)
                throw new TeamServiceException("The highest bid on this player is lower than that value");
        }
        await context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>
    /// The last bid draft of the season's league before it (a season its teams bought players in), as it speaks of the players up now with no
    /// value, and of the captains; null: there was none.
    /// </summary>
    public virtual async Task<LastBidDraftDto?> LastBidDraftAsync(int seasonID, CancellationToken ct = default)
        => await LastBidDraftAsync(await context.ReadBidDraftBoardAsync(seasonID, ct) ?? throw new TeamServiceException(NotABidDraft), ct);

    private async Task<LastBidDraftDto?> LastBidDraftAsync(BidDraftBoard board, CancellationToken ct)
    {
        var last = await context.Seasons.AsNoTracking()
            .Where(s => s.SeasonID != board.Draft.SeasonID && s.DraftType == DraftType.Bid)
            .Where(s => context.Seasons.Any(now => now.SeasonID == board.Draft.SeasonID && now.LeagueID == s.LeagueID && s.DraftStart <= now.DraftStart))
            .Where(s => s.Teams.Any(t => t.TeamPlayers.Any(p => p.WinningBid != null) || t.FormerPlayers.Any(p => p.WinningBid != null)))
            .OrderByDescending(s => s.DraftStart).ThenByDescending(s => s.SeasonID)
            .Select(s => new { s.SeasonID, s.SeasonName }).FirstOrDefaultAsync(ct);
        if (last is null)
            return null;

        // A player who has left the team they were bought for since has the price in its history
        var teams = context.Teams.AsNoTracking().Where(t => t.SeasonID == last.SeasonID);
        var paid = await teams.SelectMany(t => t.TeamPlayers).Where(p => p.WinningBid != null).Select(p => new { p.UserID, Price = p.WinningBid!.Value })
            .Concat(teams.SelectMany(t => t.FormerPlayers).Where(p => p.WinningBid != null).Select(p => new { p.UserID, Price = p.WinningBid!.Value }))
            .ToListAsync(ct);
        // Not a player with a bid on them already (the draft is paused): it may be lower
        var empty = board.Pool().Where(u => board.Draft.ValueOf(u) is null && board.Draft.OpenBidOn(u) is null).ToHashSet();
        var prices = paid.Where(p => empty.Contains(p.UserID)).GroupBy(p => p.UserID).ToDictionary(g => g.Key, g => g.Max(p => p.Price));
        var captains = board.Teams.Select(CaptainOf).OfType<int>().ToHashSet();
        var seasonsMoney = await context.BidDrafts.Where(d => d.SeasonID == last.SeasonID).Select(d => (int?)d.Budget).FirstOrDefaultAsync(ct) ?? BidDraft.DefaultRules.Budget;
        var money = (await teams.Where(t => t.CaptainID != null).Select(t => new { t.Captain.UserID, t.DraftMoney }).ToListAsync(ct))
            .Where(t => captains.Contains(t.UserID)).ToDictionary(t => t.UserID, t => t.DraftMoney ?? seasonsMoney);

        var users = prices.Keys.Concat(money.Keys).ToList();
        var names = await context.Users.AsNoTracking().Where(u => users.Contains(u.Id)).Select(User.Named).ToDictionaryAsync(n => n.UserID, n => n.Name ?? "Unknown Spartan", ct);
        return new LastBidDraftDto
        {
            SeasonID = last.SeasonID,
            SeasonName = last.SeasonName,
            Prices = [.. prices.Select(p => new LastPriceDto { PersonID = p.Key, Name = names[p.Key], Price = p.Value, Value = board.Draft.ValueAfter(p.Value, board.Teams) }).OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)],
            Money = [.. money.Select(m => new LastMoneyDto { CaptainID = m.Key, Name = names[m.Key], Money = m.Value }).OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase)],
        };
    }

    /// <summary>
    /// Staff give the players up with no value half of what was paid for them in the league's last bid draft (<see cref="BidDraft.ValueAfter"/>,
    /// <see cref="LastBidDraftAsync(int, CancellationToken)"/>), never over a value that is set; only while the captains are unlocked. Answers what was filled in; null: there was no such draft.
    /// </summary>
    public virtual async Task<LastBidDraftDto?> FillValuesAsync(int seasonID, CancellationToken ct = default)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(ct);
        var board = await LockedBoard(seasonID, ct);
        if (board.CaptainsLocked)
            throw new TeamServiceException(CaptainsAreLocked);
        var last = await LastBidDraftAsync(board, ct);
        foreach (var price in last?.Prices ?? [])
            board.Draft.SetValue(price.PersonID, price.Value, board.Teams);
        await context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return last;
    }

    /// <summary>
    /// <paramref name="requestorID"/> bids on a player: for their own team, or, staff, for <see cref="PlaceBidDto.CaptainID"/>'s.
    /// Answers what the bid says to whoever made it.
    /// </summary>
    public virtual async Task<string> BidAsync(int seasonID, PlaceBidDto bid, int requestorID, CancellationToken ct = default)
    {
        await SellDueAsync(seasonID, ct);
        await using var transaction = await context.Database.BeginTransactionAsync(ct);
        var board = await LockedBoard(seasonID, ct);
        var captainID = bid.CaptainID ?? requestorID;
        if (captainID != requestorID && !await context.IsStaffAsync(requestorID, ct))
            throw new TeamServiceException("You cannot bid on behalf of another captain unless you are a commissioner or sysadmin");
        var team = board.TeamOf(captainID)
            ?? throw new TeamServiceException(captainID == requestorID ? "You are not a captain of this season" : "Team not found");
        if (!board.CaptainsLocked)
            throw new TeamServiceException("The draft has not started: the captains are not locked yet");
        if (board.Teams.Any(t => t.PlayerOf(bid.PersonID) is not null))
            throw new TeamServiceException("This player is already on a team");
        if (!board.SignedUp.Contains(bid.PersonID))
            throw new TeamServiceException(await WhyNotUp(seasonID, bid.PersonID, ct));

        var lowest = board.Draft.LowestBidOn(bid.PersonID);
        var money = board.Draft.MoneyOf(team);
        var refusal = board.Draft.Bid(team, board.Teams, bid.PersonID, bid.Amount, Now, requestorID) switch
        {
            BidDraftResult.Done => null,
            BidDraftResult.PlayerSold => "The bidding on this player is over",
            BidDraftResult.AlreadyHighest => $"{team.TeamName} already has the highest bid on this player",
            BidDraftResult.BidTooLow => $"The lowest bid on this player is {lowest} now",
            BidDraftResult.TeamFull => $"{team.TeamName} has no place left: its players and open bids fill them all",
            BidDraftResult.NotEnoughMoney => $"{team.TeamName} can bid {money.HighestNextBid} at most: it needs {board.Draft.MinimumBid} for each other place it has left",
            _ => "The bidding is over",
        };
        if (refusal is not null)
            throw new TeamServiceException(refusal);
        // The draft channel hears of it in the same transaction (DraftDiscordPosts, before it commits)
        await context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return $"{team.TeamName} has the highest bid now: {bid.Amount}";
    }

    /// <summary>Staff take the highest bid on a player away.</summary>
    public virtual async Task RemoveBidAsync(int seasonID, int personID, CancellationToken ct = default)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(ct);
        var board = await LockedBoard(seasonID, ct);
        if (board.Draft.RemoveBid(personID) is BidDraftResult.NoBid)
            throw new TeamServiceException("There is no open bid on this player");
        board.EndIfNoOneCanBid();
        await context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>Staff end the bidding (the captains pick the players left in turn), or open it again.</summary>
    public virtual async Task EndBiddingAsync(int seasonID, bool ended, CancellationToken ct = default)
    {
        await SellDueAsync(seasonID, ct);
        await using var transaction = await context.Database.BeginTransactionAsync(ct);
        var board = await LockedBoard(seasonID, ct);
        if (!ended && await RosterRules.DraftEndAsync(context, seasonID, Now, ct) is var ending and not DraftEnd.Running)
            throw new TeamServiceException(TeamService.Over(ending));
        if (!ended && !board.Draft.AnyoneCanBid(board.Teams, board.Pool()))
            throw new TeamServiceException("No team can bid on a player that is left: it has no place, or not the money");
        if ((ended ? board.Draft.EndBidding() : board.Draft.ReopenBidding()) is BidDraftResult.BidsOpen)
            throw new TeamServiceException("There are open bids: wait until their time is up, or take them away");
        await context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>
    /// Sells every player whose highest bid has stood its time, in every season. Run every few seconds by a job; returns how many were
    /// sold. A season that fails doesn't keep the others from theirs: what failed is thrown once they are done.
    /// </summary>
    public virtual async Task<int> SellDueAsync(CancellationToken ct = default)
    {
        var now = Now;
        var failures = await CloseFinishedDraftsAsync(ct);
        var due = await context.BidDrafts.AsNoTracking().Where(d => d.Players.Any(p => p.EndsAt <= now)).Select(d => d.SeasonID).ToListAsync(ct);
        var sold = 0;
        foreach (var seasonID in due)
        {
            try
            {
                sold += await SellAll(seasonID, ct);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                failures.Add(new InvalidOperationException($"Season {seasonID}'s bid draft couldn't sell its players", e));
            }
        }
        return failures.Count == 0 ? sold : throw new AggregateException(failures);
    }

    /// <summary>
    /// Ends the bidding of every bid draft whose season's draft is over (<see cref="CloseIfDraftOverAsync"/>); the seasons that failed, as
    /// exceptions, for the caller to throw once it is done with the rest.
    /// </summary>
    private async Task<List<Exception>> CloseFinishedDraftsAsync(CancellationToken ct)
    {
        List<Exception> failures = [];
        // One query, every few seconds, whatever the number of seasons
        var unfinished = context.BidDrafts
            .Where(d => !d.BiddingEnded || d.Players.Any(p => p.HighestBid != null))
            .Where(d => context.Seasons.Any(s => s.SeasonID == d.SeasonID && s.DraftType == DraftType.Bid))
            .Select(d => d.SeasonID);
        foreach (var seasonID in await RosterRules.OfThoseOverAsync(context, unfinished, Now, ct))
        {
            try
            {
                await CloseIfDraftOverAsync(seasonID, ct);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                failures.Add(new InvalidOperationException($"Season {seasonID}'s bid draft couldn't be closed", e));
            }
        }
        return failures;
    }

    /// <summary>
    /// The draft is over (a game was reported, or staff changed a roster: <see cref="RosterRules.DraftIsOverAsync"/>): the bidding ends for
    /// good and the open bids are taken away (<see cref="BidDraft.CloseForDraftEnd"/>), and the draft channel and the captains told of
    /// those bids hear of it. False: nothing to close.
    /// </summary>
    private async Task<bool> CloseIfDraftOverAsync(int seasonID, CancellationToken ct)
    {
        // One query, as every bid asks it
        var season = context.Seasons.Where(s => s.SeasonID == seasonID).Select(s => s.SeasonID);
        if ((await RosterRules.OfThoseOverAsync(context, season, Now, ct)).Count == 0)
            return false;
        await using var transaction = await context.Database.BeginTransactionAsync(ct);
        await context.LockSeasonDraftAsync(locks, seasonID, ct);
        if (await context.BidDraftBoardAsync(seasonID, ct) is not { } board || !board.Draft.CloseForDraftEnd(board.Teams))
            return false;
        await context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return true;
    }

    /// <summary>
    /// Sells the season's players whose highest bid has stood its time, before anything else is done to its draft (a bid, a pause, the
    /// bidding's end): a sale never waits on the job.
    /// </summary>
    public virtual async Task<int> SellDueAsync(int seasonID, CancellationToken ct = default)
    {
        await CloseIfDraftOverAsync(seasonID, ct);
        var now = Now;
        return await context.BidDrafts.AnyAsync(d => d.SeasonID == seasonID && d.Players.Any(p => p.EndsAt <= now), ct) ? await SellAll(seasonID, ct) : 0;
    }

    /// <summary>Each sale in a transaction of its own, so each is told of by itself.</summary>
    private async Task<int> SellAll(int seasonID, CancellationToken ct)
    {
        var sold = 0;
        while (await SellNext(seasonID, ct) is bool done)
            sold += done ? 1 : 0;
        return sold;
    }

    /// <summary>Sells the season's next player due: null when there is none, false when the sale couldn't be (their bid goes).</summary>
    private async Task<bool?> SellNext(int seasonID, CancellationToken ct)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(ct);
        // Read again under the lock: a bid may have come in, or another worker sold them
        await context.LockSeasonDraftAsync(locks, seasonID, ct);
        if (await context.BidDraftBoardAsync(seasonID, ct) is not { CaptainsLocked: true } board
            || board.Draft.WonAt(Now) is not [var userID, ..])
            return null;
        // No one who isn't signed up is sold, however their bid came to stay
        var sold = board.SignedUp.Contains(userID) && board.Draft.Sell(userID, board.Teams, Now);
        if (!sold)
            board.Draft.RemoveBid(userID);
        board.EndIfNoOneCanBid();
        await context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return sold;
    }

    private async Task<BidDraftBoard> LockedBoard(int seasonID, CancellationToken ct)
    {
        await context.LockSeasonDraftAsync(locks, seasonID, ct);
        return await context.BidDraftBoardAsync(seasonID, ct) ?? throw new TeamServiceException(NotABidDraft);
    }
}
