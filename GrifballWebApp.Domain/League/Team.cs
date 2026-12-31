using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
#nullable disable
using System.Linq.Expressions;

namespace GrifballWebApp.Domain.League;

/// <summary>
/// A season's team: the root of its roster (<see cref="TeamPlayers"/>, with its captain among them) and its timeslots
/// (<see cref="TeamAvailability"/>), and of who was on it before (<see cref="FormerPlayers"/>). It begins one of two ways: the draft's (<see cref="Drafted"/>), a captain's team the
/// draft fills (<see cref="Draft(int, DateTime?)"/>, <see cref="MovePick"/>, <see cref="TradePick"/>), or the historical archive's
/// (<see cref="Imported"/>), whose roster and record the import keeps as the archive gives them (<see cref="AddPlayer"/>,
/// <see cref="RecordArchive"/>). Once the draft is over players come and go through <see cref="Join"/> and <see cref="Leave"/>,
/// which keep when and why. Nothing outside it sets its fields: only its own methods, and EF (which uses the private setters).
/// </summary>
[AggregateRoot]
public class Team : AuditableEntity
{
    /// <summary>The longest a team name can be (its column's length).</summary>
    public const int TeamNameMaxLength = 30;
    /// <summary>The team name column's length: longer than the app lets a name be (<see cref="TeamNameMaxLength"/>), for
    /// the names of teams imported from the historical archive, which are kept as the sheets wrote them.</summary>
    public const int TeamNameColumnLength = 50;

    /// <summary>For EF. A team begins through <see cref="Drafted"/> or <see cref="Imported"/>.</summary>
    private Team() { }

    /// <summary>
    /// A captain's team of the draft: its roster is the captain alone, placed <paramref name="captainOrder"/> among the
    /// season's captains. A captain can't be set until the team and its roster are saved (each points at the other): save
    /// it, then <see cref="SetCaptain"/>. <paramref name="at"/> is when (UTC); null: not known.
    /// </summary>
    public static Team Drafted(int seasonID, string teamName, int captainUserID, int captainOrder, DateTime? at = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(teamName);
        var team = new Team { SeasonID = seasonID, TeamName = teamName };
        team._teamPlayers.Add(TeamPlayer.On(team, captainUserID, draftCaptainOrder: captainOrder).Joined(RosterJoin.Drafted, at));
        team.Raise(new TeamFormed(team));
        return team;
    }

    /// <summary>
    /// A team of a season imported from the historical archive, named as its sheets name it: the import fills its roster
    /// (<see cref="AddPlayer"/>), names its captain (<see cref="SetCaptain"/>) and records its record (<see cref="RecordArchive"/>).
    /// </summary>
    public static Team Imported(int seasonID, string teamName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(teamName);
        var team = new Team { SeasonID = seasonID, TeamName = teamName };
        team.Raise(new TeamFormed(team));
        return team;
    }

    /// <summary>
    /// A team of any kind, for tests and the seeder, which seed teams of their own (with a key, a season not saved yet, or
    /// an archive's record) and then change them through its methods.
    /// </summary>
    internal static Team Seed(string teamName = null, int seasonID = 0, int teamID = 0, Season season = null, int? recordedWins = null, int? recordedLosses = null) => new()
    {
        TeamID = teamID,
        TeamName = teamName,
        SeasonID = season is { SeasonID: not 0 } ? season.SeasonID : seasonID,
        Season = season,
        RecordedWins = recordedWins,
        RecordedLosses = recordedLosses,
    };

    // The key is internal: the database makes it, and tests may give one
    public int TeamID { get; internal set; }
    public int SeasonID { get; private set; }
    public Season Season { get; private set; }
    public string TeamName { get; private set; }
    /// <summary>The roster row of the team's captain, one of its players (<see cref="SetCaptain"/>); null: no captain.</summary>
    public int? CaptainID { get; private set; }
    public TeamPlayer Captain { get; private set; }
    /// <summary>The team's regular-season record as its source spreadsheet gives it, for a season whose matches are not in
    /// the app (imported from the historical archive, <see cref="RecordArchive"/>). Null for a team whose record comes from
    /// its matches. Both halves or neither (CK_Event_Teams_RecordBothOrNeither).</summary>
    public int? RecordedWins { get; private set; }
    /// <inheritdoc cref="RecordedWins"/>
    public int? RecordedLosses { get; private set; }
    /// <summary>The team's rank in the regular season's standings (its seed) as its source spreadsheet gives it
    /// (<see cref="RecordArchivedPlacing"/>); null when it gives none, or the season's standings are the app's.</summary>
    public int? ArchivedRank { get; private set; }
    /// <summary>The team's final place (1 for the champion, the round it went out in for the others) as its source
    /// spreadsheet gives it (<see cref="RecordArchivedPlacing"/>); null when it gives none.</summary>
    public int? ArchivedFinish { get; private set; }

    /// <summary>What staff typed as the team's money in a bid draft (<see cref="BidDraft.SetMoney"/>); null: the season's amount.</summary>
    public int? DraftMoney { get; private set; }
    /// <summary>Another player captains the team since its money was set: staff are asked to check it (<see cref="BidDraft.SetMoney"/>).</summary>
    public bool DraftMoneyToCheck { get; private set; }

    /// <summary>The team's money in a bid draft is <paramref name="money"/> now (null: the season's amount), and checked.</summary>
    internal void GiveDraftMoney(int? money) => (DraftMoney, DraftMoneyToCheck) = (money, false);

    // Read-only collections: the roster and timeslots change through the team's methods alone; a match takes its teams
    // through its own methods; stat rows and titles are their own code's and the season's (EF uses the fields)
    public IReadOnlyCollection<TeamPlayer> TeamPlayers => _teamPlayers;
    private readonly HashSet<TeamPlayer> _teamPlayers = [];
    /// <summary>The times players were on the team that are over (<see cref="Leave"/>): not its roster, but whose games for it
    /// still count for it.</summary>
    public IReadOnlyCollection<FormerTeamPlayer> FormerPlayers => _formerPlayers;
    private readonly HashSet<FormerTeamPlayer> _formerPlayers = [];
    public IReadOnlyCollection<SeasonMatch> HomeMatches => _homeMatches;
    private readonly HashSet<SeasonMatch> _homeMatches = [];
    public IReadOnlyCollection<SeasonMatch> AwayMatches => _awayMatches;
    private readonly HashSet<SeasonMatch> _awayMatches = [];
    /// <summary>
    /// The timeslots its captain set as the team's (<see cref="SetAvailability"/>); none: the team's are worked out from its
    /// roster's signup timeslots.
    /// </summary>
    public IReadOnlyCollection<TeamAvailability> TeamAvailability => _teamAvailability;
    private readonly HashSet<TeamAvailability> _teamAvailability = [];

    /// <summary>Whether its captain set its timeslots (<see cref="SetAvailability"/>), in place of its roster's.</summary>
    public bool HasOwnAvailability => _teamAvailability.Count > 0;

    /// <summary>
    /// Its captain set its timeslots: these (each once), of its season's (<paramref name="seasonSlots"/>), in place of any before
    /// and of its roster's. Refuses none (<see cref="ClearAvailability"/> goes back to the roster's), or one not the season's.
    /// </summary>
    public void SetAvailability(IEnumerable<int> availabilityOptionIDs, IReadOnlyCollection<int> seasonSlots)
    {
        var chosen = availabilityOptionIDs.Distinct().ToList();
        if (chosen.Count == 0)
            throw new ArgumentException("A team's own timeslots are at least one: clear them to go back to its roster's", nameof(availabilityOptionIDs));
        if (chosen.Exists(o => !seasonSlots.Contains(o)))
            throw new ArgumentException("A team's own timeslots are its season's", nameof(availabilityOptionIDs));
        // The ones kept stay as they are (their rows), the rest go, the new ones come
        _teamAvailability.RemoveWhere(a => !chosen.Contains(a.AvailabilityOptionID));
        foreach (var option in chosen.Where(o => _teamAvailability.All(a => a.AvailabilityOptionID != o)))
            _teamAvailability.Add(global::GrifballWebApp.Domain.League.TeamAvailability.Of(this, option));
        Raise(new TeamTimeslotsChanged(this));
    }

    /// <summary>Its own timeslots gone: the team's are its roster's again.</summary>
    public void ClearAvailability()
    {
        _teamAvailability.Clear();
        Raise(new TeamTimeslotsChanged(this));
    }
    public IReadOnlyCollection<PlayerSeasonStat> PlayerSeasonStats => _playerSeasonStats;
    private readonly HashSet<PlayerSeasonStat> _playerSeasonStats = [];
    public IReadOnlyCollection<PlayerChampionship> PlayerChampionships => _playerChampionships;
    private readonly HashSet<PlayerChampionship> _playerChampionships = [];

    /// <summary>A match on its home or away side, fixed up as EF does when both are loaded (SeasonMatch.Seed, for tests).</summary>
    internal void Plays(SeasonMatch match, bool home) => (home ? _homeMatches : _awayMatches).Add(match);

    // The rules that read a team's state: an expression for queries, and the same for a loaded team

    /// <summary>The teams whose record is their source spreadsheet's (<see cref="RecordArchive"/>), not their matches'
    /// (<see cref="IsRecordArchived"/> for a loaded team). Both halves or neither (CK_Event_Teams_RecordBothOrNeither), so
    /// either half set is the sheet's record.</summary>
    public static readonly Expression<Func<Team, bool>> HasArchivedRecord = t => t.RecordedWins != null || t.RecordedLosses != null;

    /// <summary>The team's record is its source spreadsheet's, not its matches' (<see cref="HasArchivedRecord"/> for queries).</summary>
    public bool IsRecordArchived => ModelRules.Evaluate(this, HasArchivedRecord);

    /// <summary>The teams <paramref name="userID"/> captains (<see cref="IsCaptainedBy"/> for a loaded team).</summary>
    public static Expression<Func<Team, bool>> CaptainedBy(int userID) => t => t.Captain.UserID == userID;

    /// <summary><paramref name="userID"/> captains the team: its captain's row must be loaded (with the roster, or <see cref="Captain"/>).</summary>
    public bool IsCaptainedBy(int userID) => CaptainPlayer?.UserID == userID;

    /// <summary>The captain's roster row: the loaded <see cref="Captain"/>, else the roster's row <see cref="CaptainID"/> names.</summary>
    private TeamPlayer CaptainPlayer => Captain ?? (CaptainID is int id ? _teamPlayers.FirstOrDefault(p => p.TeamPlayerID == id) : null);

    private bool IsCaptainRow(TeamPlayer player) => ReferenceEquals(player, Captain) || (CaptainID is int id && player.TeamPlayerID == id);

    /// <summary>The roster row of <paramref name="userID"/>; null when not on the team (the roster must be loaded).</summary>
    public TeamPlayer PlayerOf(int userID) => _teamPlayers.FirstOrDefault(p => p.UserID == userID);

    /// <summary>The draft's picks, for queries: the players but the captain (<see cref="Picks"/> for a loaded team, which
    /// also orders them by round).</summary>
    public static readonly Expression<Func<Team, IEnumerable<TeamPlayer>>> PicksOf = t => t.TeamPlayers.Where(p => p.TeamPlayerID != t.CaptainID);

    /// <summary>The draft's picks: the players but the captain, in their draft rounds' order (<see cref="PicksOf"/> for queries).</summary>
    public IEnumerable<TeamPlayer> Picks => _teamPlayers.Where(p => !IsCaptainRow(p)).OrderBy(p => p.DraftRound);

    /// <summary>The picks the draft board moves and numbers: not a player traded to the team or added by staff, nor the captain before a change of captain, who have no round.</summary>
    private IEnumerable<TeamPlayer> BoardPicks => Picks.Where(p => p.DraftRound is not null);

    /// <summary>Why <paramref name="userID"/> isn't one of the board's picks.</summary>
    private TeamRosterResult NotAPick(int userID) => PlayerOf(userID) switch
    {
        null => TeamRosterResult.NotOnTeam,
        var player when IsCaptainRow(player) => TeamRosterResult.Captain,
        var player when player.JoinedBy is RosterJoin.Traded or RosterJoin.AddedByStaff => TeamRosterResult.JoinedAfterTheDraft,
        _ => TeamRosterResult.FormerCaptain,
    };

    /// <summary>Renames the team; refused, nothing changed, for a blank name or one longer than its column.</summary>
    public TeamRenameResult Rename(string teamName)
    {
        if (string.IsNullOrWhiteSpace(teamName))
            return TeamRenameResult.Blank;
        if (teamName.Length > TeamNameColumnLength)
            return TeamRenameResult.TooLong;
        TeamName = teamName;
        Raise(new TeamRenamed(this));
        return TeamRenameResult.Renamed;
    }

    /// <summary>
    /// Makes <paramref name="userID"/> the team's captain; refused, nothing changed, when not on its roster (the roster
    /// must be loaded). The roster row must be saved first (see <see cref="Drafted"/>).
    /// </summary>
    public TeamCaptainResult SetCaptain(int userID)
    {
        var player = PlayerOf(userID);
        if (player is null)
            return TeamCaptainResult.NotOnRoster;
        Captain = player;
        CaptainID = player.TeamPlayerID is 0 ? null : player.TeamPlayerID;
        Raise(new TeamCaptainChanged(this));
        return TeamCaptainResult.Appointed;
    }

    /// <summary>The team has no captain now (its players stay).</summary>
    public void ClearCaptain()
    {
        Captain = null;
        CaptainID = null;
        Raise(new TeamCaptainChanged(this));
    }

    /// <summary>Places the team's captain <paramref name="order"/> among the season's captains; refused without a captain.</summary>
    public TeamCaptainResult OrderCaptain(int order)
    {
        if (CaptainPlayer is not { } captain)
            return TeamCaptainResult.NoCaptain;
        captain.OrderedAsCaptain(order);
        Raise(new TeamCaptainChanged(this));
        return TeamCaptainResult.Appointed;
    }

    /// <summary>
    /// Puts <paramref name="userID"/> on the roster (the import's roster, a merge); refused, nothing changed, when already on it.
    /// </summary>
    public TeamRosterResult AddPlayer(int userID)
    {
        if (PlayerOf(userID) is not null)
            return TeamRosterResult.AlreadyOnTeam;
        _teamPlayers.Add(TeamPlayer.On(this, userID));
        Raise(new TeamRosterChanged(this, [userID]));
        return TeamRosterResult.Done;
    }

    /// <summary>
    /// The draft's pick of <paramref name="userID"/>: on the roster in the round after its last pick (the first, for the
    /// first pick). Refused, nothing changed, when already on it. <paramref name="at"/> is when (UTC); null: not known.
    /// </summary>
    public TeamRosterResult Draft(int userID, DateTime? at = null) => Draft(userID, null, at);

    /// <summary>The pick of a bid draft: the same, bought for <paramref name="winningBid"/>.</summary>
    public TeamRosterResult Draft(int userID, int winningBid, DateTime? at = null) => Draft(userID, (int?)winningBid, at);

    private TeamRosterResult Draft(int userID, int? winningBid, DateTime? at)
    {
        if (PlayerOf(userID) is not null)
            return TeamRosterResult.AlreadyOnTeam;
        var round = Picks.Select(p => p.DraftRound).Max() + 1 ?? 1;
        _teamPlayers.Add(TeamPlayer.On(this, userID, draftRound: round, winningBid: winningBid).Joined(RosterJoin.Drafted, at));
        Raise(new PlayerDrafted(this, userID, round, CaptainPlayer?.UserID, winningBid));
        return TeamRosterResult.Done;
    }

    /// <summary>
    /// <paramref name="userID"/> joins the team after the draft, at <paramref name="at"/> (UTC): on the roster with no draft
    /// round. A player who was on it before may come back. Refused, nothing changed, when already on it (the roster must be loaded).
    /// </summary>
    public TeamRosterResult Join(int userID, RosterJoin how, DateTime at)
    {
        RequireUtc(at);
        if (PlayerOf(userID) is not null)
            return TeamRosterResult.AlreadyOnTeam;
        _teamPlayers.Add(TeamPlayer.On(this, userID).Joined(how, at));
        Raise(new PlayerJoinedTeam(this, userID, how));
        return TeamRosterResult.Done;
    }

    /// <summary>
    /// Staff add <paramref name="userID"/>, on the team since <paramref name="joinedAt"/> (UTC): now, or an earlier time, for a
    /// player who has played for it already (what they played since then counts for it). Refused, nothing changed, when on it
    /// already, for a time before the season's first games can be (<see cref="Season.EarliestGame"/> of <paramref name="season"/>, the
    /// team's) or after <paramref name="now"/>, and
    /// for one they were on a team of the season: this one (<see cref="FormerPlayers"/>, which must be loaded, as the roster) or
    /// another, which they last left at <paramref name="leftAnotherTeamAt"/> (null: they were on none).
    /// </summary>
    public TeamRosterResult JoinSince(int userID, DateTime joinedAt, Season season, DateTime? leftAnotherTeamAt, DateTime now)
    {
        RequireItsSeason(season);
        RequireUtc(joinedAt);
        if (PlayerOf(userID) is not null)
            return TeamRosterResult.AlreadyOnTeam;
        // Now is never too early: a game can be entered before any should be
        if (joinedAt < season.EarliestGame && joinedAt < now)
            return TeamRosterResult.BeforeSeason;
        if (joinedAt > now)
            return TeamRosterResult.InTheFuture;
        if (joinedAt < leftAnotherTeamAt || _formerPlayers.Any(p => p.UserID == userID && joinedAt < p.LeftAt))
            return TeamRosterResult.OnATeamThen;
        _teamPlayers.Add(TeamPlayer.On(this, userID).Joined(RosterJoin.AddedByStaff, joinedAt));
        Raise(new PlayerJoinedTeam(this, userID, RosterJoin.AddedByStaff, joinedAt < now ? joinedAt : null));
        return TeamRosterResult.Done;
    }

    /// <summary>
    /// <paramref name="userID"/> leaves the team at <paramref name="at"/> (UTC): off the roster, their time on it kept
    /// (<see cref="FormerPlayers"/>), and the other players' draft rounds as they were. Refused, nothing changed, for a player
    /// not on it (the roster must be loaded) or its captain (<see cref="TeamRosterResult.Captain"/>: make another player
    /// captain first). A pick the draft takes back is not a leaving: that is <see cref="Undraft"/>.
    /// </summary>
    public TeamRosterResult Leave(int userID, RosterLeave why, DateTime at)
    {
        RequireUtc(at);
        var player = PlayerOf(userID);
        if (player is null)
            return TeamRosterResult.NotOnTeam;
        if (IsCaptainRow(player))
            return TeamRosterResult.Captain;
        TakeOff(player, why, at, null);
        return TeamRosterResult.Done;
    }

    /// <summary>
    /// Staff take <paramref name="userID"/> off, who left at <paramref name="leftAt"/> (UTC): now, or an earlier time, for a player
    /// who has played for another team since. Refused, nothing changed, as <see cref="Leave"/> refuses, and for a time after
    /// <paramref name="now"/> or before they joined (when that isn't known, before the first games of <paramref name="season"/>, the team's).
    /// </summary>
    public TeamRosterResult LeaveOn(int userID, RosterLeave why, DateTime leftAt, Season season, DateTime now)
    {
        RequireItsSeason(season);
        RequireUtc(leftAt);
        var player = PlayerOf(userID);
        if (player is null)
            return TeamRosterResult.NotOnTeam;
        if (IsCaptainRow(player))
            return TeamRosterResult.Captain;
        if (leftAt > now)
            return TeamRosterResult.InTheFuture;
        if (leftAt < now && leftAt < (player.JoinedAt ?? season.EarliestGame))
            return TeamRosterResult.BeforeTheyJoined;
        TakeOff(player, why, leftAt, leftAt < now ? leftAt : null);
        return TeamRosterResult.Done;
    }

    private void TakeOff(TeamPlayer player, RosterLeave why, DateTime at, DateTime? on)
    {
        _teamPlayers.Remove(player);
        _formerPlayers.Add(FormerTeamPlayer.Of(this, player, why, at));
        Raise(new PlayerLeftTeam(this, player.UserID, why, on));
    }

    private void RequireItsSeason(Season season)
    {
        ArgumentNullException.ThrowIfNull(season);
        if (season.SeasonID != SeasonID)
            throw new ArgumentException("The season is the team's", nameof(season));
    }

    private static void RequireUtc(DateTime at)
    {
        if (at.Kind is not DateTimeKind.Utc)
            throw new ArgumentException("A roster change's time is UTC", nameof(at));
    }

    /// <summary>
    /// Another of the team's players becomes its captain after the draft, taking the captain's place among the season's captains
    /// (its draft order); the captain before stays on the roster. Refused, nothing changed, for a player not on it (the
    /// roster must be loaded).
    /// </summary>
    public TeamCaptainResult ChangeCaptain(int userID)
    {
        var before = CaptainPlayer;
        var player = PlayerOf(userID);
        if (player is null)
            return TeamCaptainResult.NotOnRoster;
        if (before is not null && !ReferenceEquals(before, player))
        {
            player.OrderedAsCaptain(before.DraftCaptainOrder);
            before.OrderedAsCaptain(null);
            // The team keeps its money, which was given for the captain before
            DraftMoneyToCheck = true;
        }
        return SetCaptain(userID);
    }

    /// <summary>
    /// Takes <paramref name="userID"/> off the roster, the captain too (who then is no captain). The other players' draft
    /// rounds stay as they are, and nothing keeps that they were on it (the import, a team the draft takes apart): the
    /// draft's removal is <see cref="Undraft"/>, and a player leaving after it <see cref="Leave"/>.
    /// </summary>
    public TeamRosterResult RemovePlayer(int userID)
    {
        var player = PlayerOf(userID);
        if (player is null)
            return TeamRosterResult.NotOnTeam;
        if (IsCaptainRow(player))
            ClearCaptain();
        _teamPlayers.Remove(player);
        Raise(new TeamRosterChanged(this, [userID]));
        return TeamRosterResult.Done;
    }

    /// <summary>
    /// The draft takes a pick off the roster: the picks after it move up a round. Refused, nothing changed, for a player
    /// not on the team or its captain (<see cref="TeamRosterResult.Captain"/>: the captain goes with the team).
    /// </summary>
    public TeamRosterResult Undraft(int userID)
    {
        var player = PlayerOf(userID);
        if (player is null)
            return TeamRosterResult.NotOnTeam;
        var picks = BoardPicks.ToList();
        if (!picks.Remove(player))
            return NotAPick(userID);
        _teamPlayers.Remove(player);
        Renumber(picks);
        Raise(new PlayerUndrafted(this, userID, CaptainPlayer?.UserID));
        return TeamRosterResult.Done;
    }

    /// <summary>
    /// The draft moves a pick to <paramref name="round"/> (1 is the first) of the team's picks, the others shifting round
    /// it. Refused, nothing changed, for a player not among the picks, or a round past the picks.
    /// </summary>
    public TeamRosterResult MovePick(int userID, int round)
    {
        var picks = BoardPicks.ToList();
        var player = picks.FirstOrDefault(p => p.UserID == userID);
        if (player is null)
            return NotAPick(userID);
        if (round < 1 || round > picks.Count)
            return TeamRosterResult.RoundOutOfRange;
        picks.Remove(player);
        picks.Insert(round - 1, player);
        Renumber(picks);
        Raise(new PickMoved(this, this, userID, round, CaptainPlayer?.UserID, CaptainPlayer?.UserID));
        return TeamRosterResult.Done;
    }

    /// <summary>
    /// A trade in the draft: the pick <paramref name="userID"/> moves to <paramref name="to"/> (another team of the season,
    /// saved), at <paramref name="round"/> of its picks; the picks after it here move up a round. Refused, nothing changed,
    /// for a player not among this team's picks, one <paramref name="to"/> has already, or a round past its picks and the new one.
    /// </summary>
    public TeamRosterResult TradePick(int userID, Team to, int round)
    {
        ArgumentNullException.ThrowIfNull(to);
        if (ReferenceEquals(to, this))
            return MovePick(userID, round);
        var picks = BoardPicks.ToList();
        var player = picks.FirstOrDefault(p => p.UserID == userID);
        if (player is null)
            return NotAPick(userID);
        if (to.PlayerOf(userID) is not null)
            return TeamRosterResult.AlreadyOnTeam;
        var theirs = to.BoardPicks.ToList();
        if (round < 1 || round > theirs.Count + 1)
            return TeamRosterResult.RoundOutOfRange;

        picks.Remove(player);
        _teamPlayers.Remove(player);
        Renumber(picks);
        player.MoveTo(to);
        to._teamPlayers.Add(player);
        theirs.Insert(round - 1, player);
        Renumber(theirs);
        Raise(new PickMoved(this, to, userID, round, CaptainPlayer?.UserID, to.CaptainPlayer?.UserID));
        return TeamRosterResult.Done;
    }

    private static void Renumber(List<TeamPlayer> picks)
    {
        foreach (var (pick, index) in picks.Select((p, i) => (p, i)))
            pick.InRound(index + 1);
    }

    /// <summary>
    /// A user merge: <paramref name="fromUserID"/>'s place on the roster becomes <paramref name="toUserID"/>'s. Where both
    /// are on it the target keeps its own row, which becomes the captain's if the source's was (with its captain order when
    /// it has none), on the team since the earlier of the two joined, and the source's goes. The source's past times on the
    /// team (<see cref="FormerPlayers"/>, which must be loaded) become the target's. False: the source isn't on it, nor was.
    /// </summary>
    public bool MergePlayer(int fromUserID, int toUserID)
    {
        var past = _formerPlayers.Where(p => p.UserID == fromUserID).ToList();
        past.ForEach(p => p.ReassignUser(toUserID));
        var from = PlayerOf(fromUserID);
        if (from is null)
        {
            if (past.Count > 0)
                Raise(new TeamRosterChanged(this, [fromUserID, toUserID]));
            return past.Count > 0;
        }
        var to = PlayerOf(toUserID);
        if (to is null)
        {
            from.ReassignUser(toUserID);
            Raise(new TeamRosterChanged(this, [fromUserID, toUserID]));
            return true;
        }
        if (IsCaptainRow(from))
        {
            Captain = to;
            CaptainID = to.TeamPlayerID is 0 ? null : to.TeamPlayerID;
            if (to.DraftCaptainOrder is null)
                to.OrderedAsCaptain(from.DraftCaptainOrder);
        }
        // The games of both accounts are the target's now
        if (from.JoinedBefore(to))
            to.Joined(from.JoinedBy, from.JoinedAt);
        _teamPlayers.Remove(from);
        Raise(new TeamRosterChanged(this, [fromUserID, toUserID]));
        return true;
    }

    /// <summary>
    /// The team is about to be removed, its roster with it (the draft took its captain off, the import no longer has it): the
    /// event that says so, with who was on it. The caller removes it.
    /// </summary>
    public void Disband() => Raise(new TeamDisbanded(this, _teamPlayers.Select(p => p.UserID).ToList()));

    /// <summary>The team's record as its source spreadsheet gives it (a season whose matches are not in the app).</summary>
    public void RecordArchive(int wins, int losses)
    {
        RecordedWins = wins;
        RecordedLosses = losses;
        Raise(new TeamArchiveRecorded(this));
    }

    /// <summary>The team has no record of the spreadsheet's: its record is its matches'.</summary>
    public void ClearArchivedRecord()
    {
        RecordedWins = null;
        RecordedLosses = null;
        Raise(new TeamArchiveRecorded(this));
    }

    /// <summary>
    /// Where the team placed, as its source spreadsheet gives it (a season whose bracket is not in the app): its rank in
    /// the regular season's standings (its seed) and its final place (the playoffs' result). Either may be missing; each
    /// is 1st or lower; both null, the spreadsheet gives the team no placing.
    /// </summary>
    public void RecordArchivedPlacing(int? rank, int? finish)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(rank ?? 1, 1, nameof(rank));
        ArgumentOutOfRangeException.ThrowIfLessThan(finish ?? 1, 1, nameof(finish));
        ArchivedRank = rank;
        ArchivedFinish = finish;
        Raise(new TeamArchiveRecorded(this));
    }

    /// <summary>
    /// The team's draft as its source spreadsheet's board gives it (a season imported from the archive, its draft not run
    /// in the app): the captain's place among the season's captains, and the round (and the pick's number, when the board
    /// gives one) each player was picked in, by user. Every row of the roster is set: the captain's takes the order and no
    /// pick, the others their pick or none (a player the board doesn't list, a sub), so nothing of an earlier import stays.
    /// Refused, nothing changed, for an order, round or pick below 1.
    /// </summary>
    public void RecordArchivedDraft(int? captainOrder, IReadOnlyDictionary<int, ArchivedPick> picks)
    {
        ArgumentNullException.ThrowIfNull(picks);
        ArgumentOutOfRangeException.ThrowIfLessThan(captainOrder ?? 1, 1, nameof(captainOrder));
        foreach (var pick in picks.Values)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(pick.Round, 1, nameof(picks));
            ArgumentOutOfRangeException.ThrowIfLessThan(pick.Pick ?? 1, 1, nameof(picks));
        }
        foreach (var player in _teamPlayers)
        {
            var captain = IsCaptainRow(player);
            player.OrderedAsCaptain(captain ? captainOrder : null);
            var pick = captain ? null : picks.GetValueOrDefault(player.UserID);
            player.Picked(pick?.Round, pick?.Pick);
        }
        Raise(new TeamArchiveRecorded(this));
    }

    /// <summary>
    /// A roster row as the draft or the archive left it (its draft numbers given), for tests, which seed rosters; the user
    /// is <paramref name="user"/> when given (a user not saved yet).
    /// </summary>
    internal TeamPlayer SeedPlayer(int userID = 0, User user = null, int? draftCaptainOrder = null, int? draftRound = null, int? draftPick = null)
    {
        var player = TeamPlayer.Seed(TeamID, userID, this, user, draftCaptainOrder, draftRound, draftPick);
        _teamPlayers.Add(player);
        return player;
    }

    /// <summary>
    /// A copy of the team, its roster and its timeslots, for another season. A captain can't be set until the copy is
    /// saved: <paramref name="captainUserID"/> is the captain's user (null: none), for the caller to <see cref="SetCaptain"/> then.
    /// </summary>
    public Team Copy(out int? captainUserID)
    {
        captainUserID = CaptainPlayer?.UserID;
        var copy = new Team { TeamName = TeamName };
        foreach (var player in _teamPlayers)
            copy._teamPlayers.Add(player.Copy(copy));
        foreach (var availability in _teamAvailability)
            copy._teamAvailability.Add(availability.Copy(copy));
        copy.Raise(new TeamFormed(copy));
        return copy;
    }
}

/// <summary>A pick of an archived draft (<see cref="Team.RecordArchivedDraft"/>): its round, and its number in the whole
/// draft when the board gives one.</summary>
public sealed record ArchivedPick(int Round, int? Pick = null);

/// <summary>What <see cref="Team.Rename"/> did.</summary>
public enum TeamRenameResult
{
    Renamed,
    Blank,
    /// <summary>Longer than the name's column (<see cref="Team.TeamNameColumnLength"/>).</summary>
    TooLong,
}

/// <summary>What <see cref="Team.SetCaptain"/> or <see cref="Team.OrderCaptain"/> did.</summary>
public enum TeamCaptainResult
{
    Appointed,
    /// <summary>The player isn't on the team's roster: a captain is one of its players.</summary>
    NotOnRoster,
    /// <summary>The team has no captain to place.</summary>
    NoCaptain,
}

/// <summary>What a change of a team's roster did, or why it refused.</summary>
public enum TeamRosterResult
{
    Done,
    AlreadyOnTeam,
    NotOnTeam,
    /// <summary>The player is the team's captain, not one of its picks.</summary>
    Captain,
    /// <summary>The round is past the team's picks (or before the first).</summary>
    RoundOutOfRange,
    /// <summary>The time given is before the season's games can be.</summary>
    BeforeSeason,
    /// <summary>The time given hasn't come.</summary>
    InTheFuture,
    /// <summary>The time given is before the player joined the team.</summary>
    BeforeTheyJoined,
    /// <summary>The player was traded to the team or added by staff: not a pick the draft board moves or takes back.</summary>
    JoinedAfterTheDraft,
    /// <summary>The player has no draft round and joined with the draft (the team's captain before a change of captain): no pick either.</summary>
    FormerCaptain,
    /// <summary>The player was on a team of the season at the time given.</summary>
    OnATeamThen,
}
