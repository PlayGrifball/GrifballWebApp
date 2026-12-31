using GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Domain.League;

/// <summary>How a season's players are drafted (<see cref="Season.ChooseDraftType"/>).</summary>
public enum DraftType
{
    /// <summary>The captains pick in turn (every season before bid drafts).</summary>
    Snake = 0,
    /// <summary>The captains bid on the players with the money each has (<see cref="BidDraft"/>).</summary>
    Bid = 1,
}

/// <summary>Where a season's bid draft is (<see cref="BidDraft.StageOf"/>).</summary>
public enum BidDraftStage
{
    /// <summary>The captains aren't locked: not started, or paused.</summary>
    Waiting = 0,
    /// <summary>Every player is up for bids at once.</summary>
    Bidding = 1,
    /// <summary>The bidding is over and players are left: the captains pick them in turn, for no money, until none are.</summary>
    PickingTheRest = 2,
    /// <summary>No player is left.</summary>
    Over = 3,
}

/// <summary>What staff set for a bid draft: each team's money unless they typed another for it (<see cref="BidDraft.SetMoney"/>), players a
/// team bids for (its captain counted), the lowest bid, the lowest raise, and how long the highest bid must stand.</summary>
public sealed record BidDraftRules(int Budget, int TeamSize, int MinimumBid, int MinimumRaise, int BidSeconds)
{
    /// <summary>How long a bid stands, in words: "5 minutes", "1 minute", "90 seconds".</summary>
    public string BidTime => (BidSeconds % 60, BidSeconds / 60) switch
    {
        (0, 1) => "1 minute",
        (0, var minutes) => $"{minutes} minutes",
        _ => $"{BidSeconds} seconds",
    };
}

/// <summary>
/// A team's money: what it began with, what its players cost, what its highest bids hold,
/// how many places it still has to buy, and the most the next bid may be (what is left, less the lowest bid for each other place).
/// </summary>
public sealed record BidMoney(int Budget, int Spent, int BidsOut, int PlacesLeft, int HighestNextBid)
{
    public int Left => Math.Max(0, Budget - Spent - BidsOut);
}

/// <summary>
/// A season's bid draft: its rules (<see cref="BidDraftRules"/>), each team's money (<see cref="SetMoney"/>), each player's value
/// (<see cref="SetValue"/>, the lowest bid on them) and the highest bid on each player still up (<see cref="Bid"/>). Every player is up at once; a bid that stands for <see cref="BidSeconds"/> wins (<see cref="Sell"/>),
/// and its price is kept on the pick (<see cref="TeamPlayer.WinningBid"/>). A captain can't spend the money they need for
/// their other places. Changed under the season's draft lock, its teams loaded with their rosters.
/// </summary>
// Gives the teams their money (Team.GiveDraftMoney), which only its rules may set
[AggregateRoot]
[AggregateAccess(typeof(Team))]
public class BidDraft : RaisesDomainEvents
{
    /// <summary>The rules until staff change them: the league's 2025 bid seasons', with five minutes a bid.</summary>
    public static readonly BidDraftRules DefaultRules = new(Budget: 600, TeamSize: 4, MinimumBid: 10, MinimumRaise: 10, BidSeconds: 300);

    public const int MaxMoney = 1_000_000, MaxTeamSize = 20, MinBidSeconds = 10, MaxBidSeconds = 7 * 24 * 60 * 60;

    /// <summary>For EF. A bid draft begins with the default rules (<see cref="Of"/>).</summary>
    private BidDraft() { }

    /// <summary><paramref name="seasonID"/>'s bid draft, with the default rules.</summary>
    public static BidDraft Of(int seasonID)
    {
        var draft = new BidDraft { SeasonID = seasonID };
        draft.Take(DefaultRules);
        return draft;
    }

    public int SeasonID { get; private set; }
    /// <summary>Each team's money, unless staff typed another for it (<see cref="Team.DraftMoney"/>).</summary>
    public int Budget { get; private set; }
    /// <summary>How many players a team has once it has bought its players, its captain counted.</summary>
    public int TeamSize { get; private set; }
    /// <summary>The lowest bid on a player whose value isn't higher.</summary>
    public int MinimumBid { get; private set; }
    /// <summary>The least a bid must add to the one before it.</summary>
    public int MinimumRaise { get; private set; }
    /// <summary>How long the highest bid on a player must stand to win them.</summary>
    public int BidSeconds { get; private set; }
    /// <summary>The bidding is over before every team was full: staff ended it (<see cref="EndBidding"/>), or no one could bid any more
    /// (<see cref="EndIfNoOneCanBid"/>).</summary>
    public bool BiddingEnded { get; private set; }
    /// <summary>It was staff who ended it: it stays so until they open it again (<see cref="ReopenIfSomeoneCanBid"/>).</summary>
    public bool EndedByStaff { get; private set; }

    /// <summary>The players with a value or a bid on them. Read-only: only its methods change them (EF uses the field).</summary>
    public IReadOnlyCollection<BidDraftPlayer> Players => _players;
    private readonly HashSet<BidDraftPlayer> _players = [];

    private BidDraftPlayer? Player(int userID) => _players.FirstOrDefault(p => p.UserID == userID);

    private BidDraftPlayer PlayerOrNew(int userID)
    {
        if (Player(userID) is { } known)
            return known;
        var player = new BidDraftPlayer(SeasonID, userID);
        _players.Add(player);
        return player;
    }

    /// <summary>
    /// Staff set the rules; refused (unchanged) for one out of its range, a team that couldn't buy its places at the lowest bid, or
    /// money and team size that what <paramref name="teams"/> have bought and bid no longer fit.
    /// </summary>
    public BidDraftResult Change(BidDraftRules rules, IReadOnlyCollection<Team> teams)
    {
        ArgumentNullException.ThrowIfNull(rules);
        if (rules.Budget is < 0 or > MaxMoney || rules.MinimumBid is < 1 or > MaxMoney || rules.MinimumRaise is < 1 or > MaxMoney
            || rules.TeamSize is < 2 or > MaxTeamSize || rules.BidSeconds is < MinBidSeconds or > MaxBidSeconds
            || (long)rules.MinimumBid * (rules.TeamSize - 1) > rules.Budget)
            return BidDraftResult.InvalidRules;
        var before = Rules;
        Take(rules);
        if (teams.Any(t => !Fits(t)))
        {
            Take(before);
            return BidDraftResult.DoesNotFit;
        }
        Raise(new BidDraftRulesChanged(this));
        return BidDraftResult.Done;
    }

    /// <summary>The rules as they are now.</summary>
    public BidDraftRules Rules => new(Budget, TeamSize, MinimumBid, MinimumRaise, BidSeconds);

    private void Take(BidDraftRules rules)
        => (Budget, TeamSize, MinimumBid, MinimumRaise, BidSeconds)
            = (rules.Budget, rules.TeamSize, rules.MinimumBid, rules.MinimumRaise, rules.BidSeconds);

    /// <summary>What the team bought and its open bids are within its money and its places.</summary>
    private bool Fits(Team team)
    {
        var money = MoneyOf(team);
        var bought = team.TeamPlayers.Count(p => p.WinningBid is not null);
        var bids = BidsOf(team).Count;
        return money.Spent + money.BidsOut <= money.Budget
            && (bought == 0 || 1 + bought <= TeamSize)
            && (bids == 0 || team.TeamPlayers.Count + bids <= TeamSize);
    }

    /// <summary>
    /// Staff type <paramref name="team"/>'s money: that number from then on, the season's amount too; null: the season's (<see cref="Budget"/>),
    /// whatever it becomes. It is the team's, whoever captains it. Refused, nothing changed, for no amount of money, and for less than the team has spent and bid.
    /// </summary>
    public BidDraftResult SetMoney(Team team, int? amount)
    {
        ArgumentNullException.ThrowIfNull(team);
        if (amount is < 0 or > MaxMoney)
            return BidDraftResult.InvalidMoney;
        if (team.DraftMoney == amount && !team.DraftMoneyToCheck)
            return BidDraftResult.Done;
        var money = MoneyOf(team);
        if (money.Spent + money.BidsOut > (amount ?? Budget))
            return BidDraftResult.DoesNotFit;
        team.GiveDraftMoney(amount);
        Raise(new TeamMoneyChanged(this, team, amount));
        return BidDraftResult.Done;
    }

    /// <summary>
    /// Staff set what <paramref name="userID"/> is worth, the lowest bid on them; null: no value. Refused for a captain of
    /// <paramref name="teams"/>, below 0 or above the highest first bid a team can make, and above the highest bid on the player.
    /// </summary>
    public BidDraftResult SetValue(int userID, int? value, IReadOnlyCollection<Team> teams)
    {
        if (teams.Any(t => t.IsCaptainedBy(userID)))
            return BidDraftResult.IsCaptain;
        if (value < 0 || value > HighestFirstBid(teams))
            return BidDraftResult.InvalidValue;
        if (Player(userID)?.Value == value)
            return BidDraftResult.Done;
        if (value > OpenBidOn(userID)?.HighestBid)
            return BidDraftResult.DoesNotFit;
        PlayerOrNew(userID).Worth(value);
        DropIfEmpty(userID);
        Raise(new PlayerValueChanged(this, userID, value));
        return BidDraftResult.Done;
    }

    /// <summary>
    /// The most any team can bid first: its money, less the lowest bid for each other place it has to buy (the season's amount while there are
    /// no teams). No player is worth more, or no one could ever bid on them.
    /// </summary>
    public int HighestFirstBid(IReadOnlyCollection<Team> teams)
        => Math.Max(0, teams.Select(t => MoneyOf(t).Budget).DefaultIfEmpty(Budget).Max() - (TeamSize - 2) * MinimumBid);

    /// <summary>
    /// The value a player bought for <paramref name="paid"/> in an earlier draft starts at here (the owner's decision): half of it, down to a
    /// whole step of the lowest raise, never under the lowest bid, and never over the highest first bid a team of <paramref name="teams"/> can make.
    /// </summary>
    public int ValueAfter(int paid, IReadOnlyCollection<Team> teams)
        => Math.Min(Math.Max(paid / 2 / MinimumRaise * MinimumRaise, MinimumBid), HighestFirstBid(teams));

    /// <summary>The most any team with a place to buy can bid next; 0: no team can bid.</summary>
    public int HighestBidPossible(IReadOnlyCollection<Team> teams)
        => teams.Select(MoneyOf).Where(m => m.PlacesLeft > 0).Select(m => m.HighestNextBid).DefaultIfEmpty(0).Max();

    /// <summary>
    /// The players of <paramref name="pool"/> (on no team) whose value is more than any team can bid now: they would go for no money. None
    /// while no team can bid at all.
    /// </summary>
    public IReadOnlyList<int> PlayersNoTeamCanPayFor(IReadOnlyCollection<Team> teams, IReadOnlyCollection<int> pool)
    {
        var most = HighestBidPossible(teams);
        return most == 0 ? [] : [.. pool.Where(u => OpenBidOn(u) is null && ValueOf(u) > most)];
    }

    /// <summary><paramref name="userID"/> captains a team now: no value, and no bid on them.</summary>
    public void MakeCaptain(int userID) => TakeOut(userID);

    /// <summary>Staff withdrew <paramref name="userID"/>'s signup: no value, and no bid on them, whose money and place are the team's again.</summary>
    public void Withdraw(int userID) => TakeOut(userID);

    private void TakeOut(int userID)
    {
        RemoveBid(userID);
        if (Player(userID) is { } player)
            _players.Remove(player);
    }

    /// <summary>The season is drafted another way now: no values, no bids, no team with money of its own, the rules kept.</summary>
    public void Clear(IReadOnlyCollection<Team> teams)
    {
        foreach (var team in teams)
            team.GiveDraftMoney(null);
        if (_players.Count == 0 && !BiddingEnded)
            return;
        foreach (var player in _players.Where(p => p.HighestBid is not null))
            Raise(new BidRemoved(this, player.UserID));
        _players.Clear();
        (BiddingEnded, EndedByStaff) = (false, false);
        Raise(new BidDraftRulesChanged(this));
    }

    /// <summary>What staff set <paramref name="userID"/>'s value to; null: nothing.</summary>
    public int? ValueOf(int userID) => Player(userID)?.Value;

    /// <summary>The highest bid on <paramref name="userID"/>, still open; null: none.</summary>
    public BidDraftPlayer? OpenBidOn(int userID) => Player(userID) is { HighestBid: not null } player ? player : null;

    /// <summary>The lowest bid <paramref name="userID"/> takes now: a raise on the highest, or their first.</summary>
    public int LowestBidOn(int userID)
        => OpenBidOn(userID)?.HighestBid + MinimumRaise ?? Math.Max(MinimumBid, ValueOf(userID) ?? 0);

    private static TeamPlayer? CaptainOf(Team team) => team.TeamPlayers.FirstOrDefault(p => team.IsCaptainedBy(p.UserID));

    private List<BidDraftPlayer> BidsOf(Team team) => [.. _players.Where(p => p.HighestBid is not null && p.TeamID == team.TeamID)];

    /// <summary><paramref name="team"/>'s money (its roster loaded).</summary>
    public BidMoney MoneyOf(Team team)
    {
        ArgumentNullException.ThrowIfNull(team);
        var budget = team.DraftMoney ?? Budget;
        var spent = team.TeamPlayers.Sum(p => p.WinningBid ?? 0);
        var bids = BidsOf(team);
        var bidsOut = bids.Sum(p => p.HighestBid!.Value);
        var places = Math.Max(0, TeamSize - team.TeamPlayers.Count - bids.Count);
        // Each other place still costs the lowest bid at least
        var highest = places == 0 ? 0 : Math.Max(0, budget - spent - bidsOut - (places - 1) * MinimumBid);
        return new BidMoney(budget, spent, bidsOut, places, highest);
    }

    /// <summary>
    /// <paramref name="team"/>'s captain (or staff for them) bids <paramref name="amount"/> on <paramref name="userID"/> at
    /// <paramref name="now"/>: the highest bid now, and its time starts over. The caller has seen that the player is signed up
    /// and on no team. Refused, nothing changed, with why.
    /// </summary>
    public BidDraftResult Bid(Team team, IReadOnlyCollection<Team> teams, int userID, int amount, DateTime now, int? byUserID = null)
    {
        ArgumentNullException.ThrowIfNull(team);
        if (!IsBidding(teams))
            return BidDraftResult.BiddingIsOver;
        var open = OpenBidOn(userID);
        // The team that led, before this bid replaces it
        var previousTeamID = open?.TeamID;
        if (open?.EndsAt <= now)
            return BidDraftResult.PlayerSold;
        if (open?.TeamID == team.TeamID)
            return BidDraftResult.AlreadyHighest;
        if (amount < LowestBidOn(userID))
            return BidDraftResult.BidTooLow;
        var money = MoneyOf(team);
        if (money.PlacesLeft == 0)
            return BidDraftResult.TeamFull;
        if (amount > money.HighestNextBid)
            return BidDraftResult.NotEnoughMoney;
        PlayerOrNew(userID).BidOn(team.TeamID, amount, now.AddSeconds(BidSeconds));
        Raise(new BidPlaced(this, team, userID, amount, byUserID, previousTeamID));
        return BidDraftResult.Done;
    }

    /// <summary>Staff take the highest bid on <paramref name="userID"/> away: no bid on them now.</summary>
    public BidDraftResult RemoveBid(int userID)
    {
        if (OpenBidOn(userID) is not { } player)
            return BidDraftResult.NoBid;
        player.ClearBid();
        DropIfEmpty(userID);
        Raise(new BidRemoved(this, userID));
        return BidDraftResult.Done;
    }

    /// <summary>The players whose highest bid has stood its time at <paramref name="now"/>, the first to end first.</summary>
    public IReadOnlyList<int> WonAt(DateTime now)
        => [.. _players.Where(p => p.EndsAt <= now).OrderBy(p => p.EndsAt).ThenBy(p => p.UserID).Select(p => p.UserID)];

    /// <summary>
    /// The highest bid on <paramref name="userID"/> has won at <paramref name="now"/>: they join its team, the price kept on the
    /// pick. False, nothing changed: no bid on them, it hasn't stood its time, they are on a team already, or its team has no
    /// place or not the money any more (staff changed it meanwhile).
    /// </summary>
    public bool Sell(int userID, IReadOnlyCollection<Team> teams, DateTime now)
    {
        if (OpenBidOn(userID) is not { } player || !(player.EndsAt <= now)
            || teams.FirstOrDefault(t => t.TeamID == player.TeamID) is not { } team || teams.Any(t => t.PlayerOf(userID) is not null))
            return false;
        var price = player.HighestBid!.Value;
        var money = MoneyOf(team);
        if (team.TeamPlayers.Count >= TeamSize || price > money.Budget - money.Spent)
            return false;
        player.ClearBid();
        DropIfEmpty(userID);
        return team.Draft(userID, price, now) is TeamRosterResult.Done;
    }

    /// <summary>The captains were unlocked: the open bids stand, their time stopped.</summary>
    public void Pause()
    {
        foreach (var player in _players.Where(p => p.HighestBid is not null))
            player.EndAt(null);
    }

    /// <summary>The captains were locked (again): the open bids' time starts over at <paramref name="now"/>.</summary>
    public void Resume(DateTime now)
    {
        foreach (var player in _players.Where(p => p.HighestBid is not null))
            player.EndAt(now.AddSeconds(BidSeconds));
    }

    /// <summary>Staff end the bidding with places still free: refused while a bid is open.</summary>
    public BidDraftResult EndBidding()
    {
        if (_players.Any(p => p.HighestBid is not null))
            return BidDraftResult.BidsOpen;
        EndedByStaff = true;
        return Ended(true);
    }

    /// <summary>Staff open the bidding again, however it ended.</summary>
    public BidDraftResult ReopenBidding()
    {
        EndedByStaff = false;
        return Ended(false);
    }

    /// <summary>
    /// The season's draft is over (<c>RosterRules.DraftIsOverAsync</c>: a game was reported, or a roster was changed by staff) while the
    /// bidding ran: every open bid is taken away and the bidding ends for good, as staff ending it (nothing opens it again). A draft
    /// that came to its own end (every team full, no one left) only has its bidding marked as ended, with nothing to tell. False,
    /// nothing changed: no bid is open and the bidding has ended.
    /// </summary>
    public bool CloseForDraftEnd(IReadOnlyCollection<Team> teams)
    {
        var open = _players.Where(p => p.HighestBid is not null).Select(p => p.UserID).ToList();
        if (open.Count == 0 && BiddingEnded)
            return false;
        if (open.Count == 0 && !IsBidding(teams))
        {
            BiddingEnded = true;
            return true;
        }
        foreach (var userID in open)
            RemoveBid(userID);
        (BiddingEnded, EndedByStaff) = (true, true);
        Raise(new DraftBidsClosed(this));
        return true;
    }

    /// <summary>
    /// What staff are told before they lock the captains, in numbers: no captains, fewer <paramref name="playersLeft"/> (signed up, on no
    /// team) than places the teams have to fill, a team that can't pay the lowest bid for each of its places, and one whose captain changed
    /// since its money was set. Nothing: all fits. Locking is allowed all the same.
    /// </summary>
    public IReadOnlyList<string> CheckBeforeLocking(IReadOnlyCollection<Team> teams, int playersLeft)
    {
        ArgumentNullException.ThrowIfNull(teams);
        List<string> lines = [];
        var places = teams.Sum(t => MoneyOf(t).PlacesLeft);
        // An open bid holds a place, and the player with it
        var players = playersLeft - _players.Count(p => p.HighestBid is not null);
        if (teams.Count == 0)
            lines.Add("There are no captains yet.");
        else if (players < places)
            lines.Add($"{players} {(players == 1 ? "player" : "players")} for {places} {(places == 1 ? "place" : "places")}.");
        foreach (var team in teams)
        {
            var money = MoneyOf(team);
            if (money.Left < (long)money.PlacesLeft * MinimumBid)
                lines.Add($"{team.TeamName} has {money.Left} for {money.PlacesLeft} {(money.PlacesLeft == 1 ? "place" : "places")}: less than the lowest bid for each.");
        }
        lines.AddRange(teams.Where(t => t.DraftMoneyToCheck).Select(t => $"{t.TeamName} has a new captain: check its money."));
        return lines;
    }

    private BidDraftResult Ended(bool ended)
    {
        if (BiddingEnded == ended)
            return BidDraftResult.Done;
        BiddingEnded = ended;
        Raise(new BiddingEndedChanged(this));
        return BidDraftResult.Done;
    }

    /// <summary>
    /// The bidding ends by itself once no bid is open and no team can make one: no one of <paramref name="pool"/> (the players on no
    /// team) is left, or none a team with a place could pay for. True: it ended now. When it was not on before the change
    /// (<paramref name="wasBidding"/>), a pick that went having freed a place, and goes on, the players are up again.
    /// </summary>
    public bool EndIfNoOneCanBid(IReadOnlyCollection<Team> teams, IReadOnlyCollection<int> pool, bool wasBidding = true)
    {
        if (!IsBidding(teams))
            return false;
        if (_players.All(p => p.HighestBid is null) && !AnyoneCanBid(teams, pool))
        {
            Ended(true);
            return true;
        }
        if (!wasBidding)
            Raise(new BiddingEndedChanged(this));
        return false;
    }

    /// <summary>
    /// A player who was bought is off their team: bidding that had ended by itself opens again when a team can pay for one of
    /// <paramref name="pool"/> (the players on no team). True: it is open again. Never for bidding that staff ended.
    /// </summary>
    public bool ReopenIfSomeoneCanBid(IReadOnlyCollection<Team> teams, IReadOnlyCollection<int> pool)
    {
        if (!BiddingEnded || EndedByStaff || !AnyoneCanBid(teams, pool))
            return false;
        Ended(false);
        return true;
    }

    /// <summary>The season's teams are replaced by others: no bids, and the bidding not ended. The rules and the values stay.</summary>
    public void StartOver()
    {
        foreach (var userID in _players.Where(p => p.HighestBid is not null).Select(p => p.UserID).ToList())
            RemoveBid(userID);
        ReopenBidding();
    }

    /// <summary>Whether a team with a place to buy can pay for one of <paramref name="pool"/>.</summary>
    public bool AnyoneCanBid(IReadOnlyCollection<Team> teams, IReadOnlyCollection<int> pool)
    {
        var most = HighestBidPossible(teams);
        return pool.Any(u => LowestBidOn(u) <= most);
    }

    /// <summary>Whether the players are still up for bids: staff haven't ended it, and a team has a place to buy.</summary>
    public bool IsBidding(IReadOnlyCollection<Team> teams)
        => !BiddingEnded && teams.Any(t => t.TeamPlayers.Count < TeamSize);

    /// <summary>Where the draft is, its captains locked or not; <paramref name="pool"/>: the players on no team.</summary>
    public BidDraftStage StageOf(IReadOnlyCollection<Team> teams, IReadOnlyCollection<int> pool, bool captainsLocked)
    {
        if (!captainsLocked)
            return BidDraftStage.Waiting;
        if (pool.Count > 0 && IsBidding(teams))
            return BidDraftStage.Bidding;
        return OnDeck(teams, pool) is null ? BidDraftStage.Over : BidDraftStage.PickingTheRest;
    }

    /// <summary>
    /// Whose pick it is of <paramref name="pool"/> (the players on no team) once the bidding is over: the team with the fewest players,
    /// then the one with the most money left, then the captains' order. Null: still bidding, or no one is left.
    /// </summary>
    public Team? OnDeck(IReadOnlyCollection<Team> teams, IReadOnlyCollection<int> pool)
    {
        if (pool.Count == 0 || IsBidding(teams))
            return null;
        return teams
            .Where(t => CaptainOf(t) is not null)
            .OrderBy(t => t.TeamPlayers.Count)
            .ThenByDescending(t => MoneyOf(t).Left)
            .ThenBy(t => CaptainOf(t)?.DraftCaptainOrder)
            .FirstOrDefault();
    }

    /// <summary>
    /// Whether <paramref name="team"/> has a place for one more player, its open bids counted: up to the team size while the players
    /// are up for bids, and always once that is over.
    /// </summary>
    public bool HasPlace(Team team, IReadOnlyCollection<Team> teams)
        => !IsBidding(teams) || team.TeamPlayers.Count + BidsOf(team).Count < TeamSize;

    /// <summary>
    /// Whether <paramref name="team"/>'s money covers a pick bought for <paramref name="price"/> that staff move to it, and the places
    /// it still has to buy after it.
    /// </summary>
    public bool CanAfford(Team team, int price)
    {
        var money = MoneyOf(team);
        return price <= money.Left - Math.Max(0, money.PlacesLeft - 1) * MinimumBid;
    }

    /// <summary><paramref name="teamID"/> goes (its captain removed): its open bids too.</summary>
    public void RemoveBidsOf(int teamID)
    {
        foreach (var userID in _players.Where(p => p.TeamID == teamID).Select(p => p.UserID).ToList())
            RemoveBid(userID);
    }

    /// <summary>
    /// A user merge: the player's value and bid become the kept account's, unless it has its own. No one bids on a player who is on a
    /// team, and a captain has no value either: <paramref name="kept"/>, what the account kept is then. No team's money changes.
    /// </summary>
    public void MergePlayer(int fromUserID, int toUserID, MergedInto kept = MergedInto.APlayerUp)
    {
        if (Player(fromUserID) is { } from)
        {
            var to = PlayerOrNew(toUserID);
            to.Worth(to.Value ?? from.Value);
            if (to.HighestBid is null)
                to.TakeBidOf(from);
            _players.Remove(from);
            DropIfEmpty(toUserID);
        }
        else if (kept is MergedInto.APlayerUp || Player(toUserID) is null)
            return;
        if (kept is MergedInto.ACaptain)
            MakeCaptain(toUserID);
        else if (kept is MergedInto.ATeamsPlayer)
            RemoveBid(toUserID);
        Raise(new BidDraftRulesChanged(this));
    }

    /// <summary>
    /// An undone merge put bids back as they were, their time as it was then: each open bid of <paramref name="userIDs"/> starts its time
    /// over at <paramref name="now"/> (not while the captains are unlocked: <paramref name="captainsLocked"/> false).
    /// </summary>
    public void RestartBidsOf(IReadOnlyCollection<int> userIDs, bool captainsLocked, DateTime now)
    {
        foreach (var player in _players.Where(p => p.HighestBid is not null && userIDs.Contains(p.UserID)))
            player.EndAt(captainsLocked ? now.AddSeconds(BidSeconds) : null);
        Raise(new BidDraftRulesChanged(this));
    }

    private void DropIfEmpty(int userID)
    {
        if (Player(userID) is { Value: null, HighestBid: null } empty)
            _players.Remove(empty);
    }
}

/// <summary>What the account a user merge keeps is in the draft after it (<see cref="BidDraft.MergePlayer"/>).</summary>
public enum MergedInto
{
    APlayerUp,
    ATeamsPlayer,
    ACaptain,
}

/// <summary>What a change of a bid draft did, or why it refused.</summary>
public enum BidDraftResult
{
    Done,
    InvalidRules,
    InvalidValue,
    InvalidMoney,
    /// <summary>A captain has no value.</summary>
    IsCaptain,
    /// <summary>What teams have bought and bid already no longer fits it.</summary>
    DoesNotFit,
    /// <summary>Staff ended the bidding, or every team is full.</summary>
    BiddingIsOver,
    /// <summary>The bid on the player has stood its time: they are won.</summary>
    PlayerSold,
    /// <summary>The team has the highest bid on the player already.</summary>
    AlreadyHighest,
    BidTooLow,
    /// <summary>The team's players and open bids fill its places.</summary>
    TeamFull,
    /// <summary>More than the team has left once its other places are paid for.</summary>
    NotEnoughMoney,
    NoBid,
    /// <summary>The bidding can't end while a bid is open.</summary>
    BidsOpen,
}
