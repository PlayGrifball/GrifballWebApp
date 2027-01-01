using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using System.Linq.Expressions;

namespace GrifballWebApp.Domain.League;

/// <summary>
/// One player of a team for one player of another team of the season. A captain offers it (<see cref="Offer"/>), the other
/// team's captain accepts or declines it (<see cref="Answer"/>), then a commissioner or sysadmin approves or rejects it
/// (<see cref="Decide"/>); until then the offering team's captain can take it back (<see cref="Withdraw"/>). On approval both
/// players change teams at once. Whether it can still happen (<see cref="WhyNotPossible"/>) is asked again at every step that
/// needs it to, as the rosters and the season move on meanwhile.
/// </summary>
[AggregateRoot]
public class Trade : AuditableEntity
{
    public const int NotesMaxLength = 1000;

    public const string PlayoffsStarted = "The playoffs have started: no more trades this season.";
    public const string DraftNotOver = "The draft isn't over yet: trades open once it is, or once the season starts.";
    public const string SeasonEnded = "The season is over.";
    public const string SeasonImported = "The season was imported from the historical archive.";

    /// <summary>For EF. A trade is made by <see cref="Offer"/>.</summary>
    private Trade() { }

    /// <summary>
    /// <paramref name="byUserID"/>, the captain of <paramref name="team"/>, offers <paramref name="playerUserID"/> of it for
    /// <paramref name="otherPlayerUserID"/> of <paramref name="otherTeam"/>. Refused unless they captain the team and the trade is
    /// possible. Both rosters must be loaded.
    /// </summary>
    public static TradeOfferResult Offer(TradeSeason season, Team team, int playerUserID, Team otherTeam, int otherPlayerUserID, int byUserID)
    {
        ArgumentNullException.ThrowIfNull(season);
        ArgumentNullException.ThrowIfNull(team);
        ArgumentNullException.ThrowIfNull(otherTeam);
        if (!team.IsCaptainedBy(byUserID))
            return new(null, TradeResult.NotTheCaptain, null);
        if (Refusal(season, team, playerUserID, otherTeam, otherPlayerUserID) is { } why)
            return new(null, TradeResult.NotPossible, why);

        var trade = new Trade
        {
            SeasonID = season.Season.SeasonID,
            Season = season.Season,
            TeamID = team.TeamID,
            Team = team,
            PlayerUserID = playerUserID,
            OtherTeamID = otherTeam.TeamID,
            OtherTeam = otherTeam,
            OtherPlayerUserID = otherPlayerUserID,
            OfferedByUserID = byUserID,
            OfferedAt = season.Now,
        };
        trade.Raise(new TradeOffered(trade));
        return new(trade, TradeResult.Done, null);
    }

    // The key is internal: the database makes it, and tests may give one
    public int TradeID { get; internal set; }
    public int SeasonID { get; private set; }
    public Season Season { get; private set; } = null!;

    /// <summary>The team whose captain offers.</summary>
    public int TeamID { get; private set; }
    public Team Team { get; private set; } = null!;
    /// <summary>The offering team's player, who goes to the other team.</summary>
    public int PlayerUserID { get; private set; }
    public User Player { get; private set; } = null!;

    /// <summary>The team the offer is made to.</summary>
    public int OtherTeamID { get; private set; }
    public Team OtherTeam { get; private set; } = null!;
    /// <summary>The other team's player, who goes to the offering team.</summary>
    public int OtherPlayerUserID { get; private set; }
    public User OtherPlayer { get; private set; } = null!;

    public int OfferedByUserID { get; private set; }
    public User OfferedByUser { get; private set; } = null!;
    public DateTime OfferedAt { get; private set; }

    public TradeStatus Status { get; private set; } = TradeStatus.Offered;

    /// <summary>The other team's captain who accepted or declined it; null until then.</summary>
    public int? AnsweredByUserID { get; private set; }
    public User? AnsweredByUser { get; private set; }
    public DateTime? AnsweredAt { get; private set; }

    /// <summary>Who ended it after that: the staff member who approved or rejected it, or the captain who withdrew it; null when
    /// nobody did (<see cref="TradeStatus.CaptainChanged"/>).</summary>
    public int? DecidedByUserID { get; private set; }
    public User? DecidedByUser { get; private set; }
    public DateTime? DecidedAt { get; private set; }

    /// <summary>The staff member's notes on their decision.</summary>
    public string? StaffNotes { get; private set; }

    /// <summary>The channel of its latest post on Discord that has buttons (<see cref="PostedAs"/>), and the message; null for none.</summary>
    public ulong? DiscordChannelID { get; private set; }
    /// <inheritdoc cref="DiscordChannelID"/>
    public ulong? DiscordMessageID { get; private set; }

    /// <summary>Its post on Discord, in place of the one before it: kept, to end it however long after.</summary>
    public void PostedAs(ulong channelID, ulong messageID) => (DiscordChannelID, DiscordMessageID) = (channelID, messageID);

    /// <summary>Still to be answered or decided (for queries; <see cref="IsOpen"/> for a loaded trade).</summary>
    public static readonly Expression<Func<Trade, bool>> Open = t => t.Status == TradeStatus.Offered || t.Status == TradeStatus.Accepted;

    /// <summary>Both captains agree: a commissioner or sysadmin is to decide it.</summary>
    public static readonly Expression<Func<Trade, bool>> AwaitsDecision = t => t.Status == TradeStatus.Accepted;

    /// <summary><see cref="Open"/> on a loaded trade. Computed, not stored.</summary>
    public bool IsOpen => ModelRules.Evaluate(this, Open);

    /// <summary>
    /// Why this trade can't happen now, or null when it can: the season takes no more trades, or a player has left their team
    /// or captains it. Both teams' rosters must be loaded.
    /// </summary>
    public string? WhyNotPossible(TradeSeason season) => Refusal(season, Team, PlayerUserID, OtherTeam, OtherPlayerUserID);

    private static string? Refusal(TradeSeason season, Team team, int playerUserID, Team otherTeam, int otherPlayerUserID)
    {
        if (season.WhyClosed is { } closed)
            return closed;
        if (team.SeasonID != season.Season.SeasonID || otherTeam.SeasonID != season.Season.SeasonID)
            return "Both teams must be of the same season.";
        if (team.TeamID == otherTeam.TeamID)
            return "Both players are on the same team.";
        return WhyNotTradable(team, playerUserID) ?? WhyNotTradable(otherTeam, otherPlayerUserID);
    }

    private static string? WhyNotTradable(Team team, int userID)
    {
        if (team.PlayerOf(userID) is null)
            return $"The player offered from {team.TeamName} is no longer on that team.";
        return team.IsCaptainedBy(userID) ? $"A captain can't be traded: the player offered from {team.TeamName} is its captain." : null;
    }

    /// <summary>
    /// The other team's captain accepts it (a commissioner or sysadmin decides it next) or declines it. An offer that can no
    /// longer happen can only be declined.
    /// </summary>
    public TradeResult Answer(bool accept, int byUserID, TradeSeason season)
    {
        if (!OtherTeam.IsCaptainedBy(byUserID))
            return TradeResult.NotTheCaptain;
        if (Status is not TradeStatus.Offered)
            return TradeResult.TooLate;
        if (accept && WhyNotPossible(season) is not null)
            return TradeResult.NotPossible;
        Status = accept ? TradeStatus.Accepted : TradeStatus.Declined;
        AnsweredByUserID = byUserID;
        AnsweredAt = season.Now;
        Raise(new TradeChanged(this));
        return TradeResult.Done;
    }

    /// <summary>The offering team's captain takes it back, accepted already or not, until it is decided.</summary>
    public TradeResult Withdraw(int byUserID, DateTime at)
    {
        if (!Team.IsCaptainedBy(byUserID))
            return TradeResult.NotTheCaptain;
        if (!IsOpen)
            return TradeResult.TooLate;
        End(TradeStatus.Withdrawn, byUserID, at);
        return TradeResult.Done;
    }

    /// <summary>
    /// Whether <paramref name="userID"/> is part of the trade: traded in it, a captain of either team, or the one who offered or
    /// answered it as their captain then. Both teams' captains must be loaded (with their rosters).
    /// </summary>
    public bool Involves(int userID) => PlayerUserID == userID || OtherPlayerUserID == userID || OfferedByUserID == userID || AnsweredByUserID == userID
        || Team.IsCaptainedBy(userID) || OtherTeam.IsCaptainedBy(userID);

    /// <summary>
    /// A commissioner or sysadmin approves an accepted trade, and both players change teams, or rejects it: never one who is
    /// part of it (<see cref="Involves"/>). One that can no longer happen can only be rejected. Both teams' rosters must be loaded.
    /// </summary>
    public TradeResult Decide(bool approve, int staffUserID, string? notes, TradeSeason season)
    {
        if (Status is TradeStatus.Offered)
            return TradeResult.NotAccepted;
        if (Status is not TradeStatus.Accepted)
            return TradeResult.TooLate;
        if (Involves(staffUserID))
            return TradeResult.OwnTrade;
        notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        if (notes?.Length > NotesMaxLength)
            return TradeResult.NotesTooLong;
        if (approve && WhyNotPossible(season) is not null)
            return TradeResult.NotPossible;
        if (approve)
            SwapPlayers(season.Now);
        StaffNotes = notes;
        End(approve ? TradeStatus.Approved : TradeStatus.Rejected, staffUserID, season.Now);
        return TradeResult.Done;
    }

    /// <summary>
    /// One of its teams has another captain now, who never agreed to it: an open trade is closed, for the captains there are to
    /// offer again. One no longer open stays as it ended.
    /// </summary>
    public void CaptainReplaced(DateTime at)
    {
        if (IsOpen)
            End(TradeStatus.CaptainChanged, null, at);
    }

    /// <summary>One of its teams is about to go, and it with it: the event that says so. The caller removes it.</summary>
    public void Remove() => Raise(new TradeRemoved(this));

    /// <summary>Each player leaves their team for the other's: neither is on the roster they join, nor a captain (checked first).</summary>
    private void SwapPlayers(DateTime at)
    {
        Moved(Team.Leave(PlayerUserID, RosterLeave.Traded, at));
        Moved(OtherTeam.Leave(OtherPlayerUserID, RosterLeave.Traded, at));
        Moved(OtherTeam.Join(PlayerUserID, RosterJoin.Traded, at));
        Moved(Team.Join(OtherPlayerUserID, RosterJoin.Traded, at));

        static void Moved(TeamRosterResult result)
        {
            if (result is not TeamRosterResult.Done)
                throw new InvalidOperationException($"A traded player couldn't change teams: {result}");
        }
    }

    private void End(TradeStatus status, int? byUserID, DateTime at)
    {
        Status = status;
        DecidedByUserID = byUserID;
        DecidedAt = at;
        Raise(new TradeChanged(this));
    }

    /// <summary>A user merge: what was <paramref name="fromUserID"/>'s here, traded or done, is <paramref name="toUserID"/>'s.</summary>
    public void ReassignUser(int fromUserID, int toUserID)
    {
        if (PlayerUserID == fromUserID)
            (PlayerUserID, Player) = (toUserID, null!);
        if (OtherPlayerUserID == fromUserID)
            (OtherPlayerUserID, OtherPlayer) = (toUserID, null!);
        if (OfferedByUserID == fromUserID)
            (OfferedByUserID, OfferedByUser) = (toUserID, null!);
        if (AnsweredByUserID == fromUserID)
            (AnsweredByUserID, AnsweredByUser) = (toUserID, null);
        if (DecidedByUserID == fromUserID)
            (DecidedByUserID, DecidedByUser) = (toUserID, null);
    }
}

/// <summary>
/// A season at a time, as its trades need it: <paramref name="ReachedPlayoffs"/> is <see cref="Season.ReachedPlayoffs"/>,
/// <paramref name="PlayoffsPlayed"/> <see cref="Season.PlayoffsPlayed"/>, and <paramref name="RostersOpen"/> whether staff may change its rosters (<c>RosterRules</c>), which only queries answer without loading the whole season.
/// </summary>
public sealed record TradeSeason(Season Season, bool RostersOpen, bool ReachedPlayoffs, DateTime Now, bool PlayoffsPlayed = false)
{
    /// <summary>Why the season takes no trades, or null when it does: while its rosters are open to changes, until its playoffs start.</summary>
    public string? WhyClosed => Season switch
    {
        { IsImported: true } => Trade.SeasonImported,
        _ when Season.HasEndedAt(Now) => Trade.SeasonEnded,
        _ when !RostersOpen => Trade.DraftNotOver,
        // Played, whatever the start date says; with only its regular matches done, a season still to start isn't in its playoffs
        _ when PlayoffsPlayed || (ReachedPlayoffs && Season.IsRunningAt(Now)) => Trade.PlayoffsStarted,
        _ => null,
    };
}

/// <summary>What <see cref="Trade.Offer"/> made: the trade, or why none (<paramref name="Why"/> when it isn't possible).</summary>
public sealed record TradeOfferResult(Trade? Trade, TradeResult Result, string? Why);

/// <summary>What a step of a trade did, or why it was refused, nothing changed.</summary>
public enum TradeResult
{
    Done,
    /// <summary>Only the team's captain may (the offering team's to offer and withdraw, the other's to answer).</summary>
    NotTheCaptain,
    /// <summary>It can't happen (now): <see cref="Trade.WhyNotPossible"/> says why.</summary>
    NotPossible,
    /// <summary>The staff member is part of the trade (<see cref="Trade.Involves"/>): another decides it.</summary>
    OwnTrade,
    /// <summary>The notes are longer than <see cref="Trade.NotesMaxLength"/>.</summary>
    NotesTooLong,
    /// <summary>The other captain hasn't accepted it yet.</summary>
    NotAccepted,
    /// <summary>It was answered, withdrawn or decided already.</summary>
    TooLate,
}

public enum TradeStatus
{
    /// <summary>Waiting for the other team's captain.</summary>
    Offered = 0,
    /// <summary>Both captains agree: waiting for a commissioner or sysadmin.</summary>
    Accepted = 1,
    /// <summary>The other team's captain said no.</summary>
    Declined = 2,
    /// <summary>The offering team's captain took it back.</summary>
    Withdrawn = 3,
    /// <summary>The players have changed teams.</summary>
    Approved = 4,
    /// <summary>A commissioner or sysadmin said no.</summary>
    Rejected = 5,
    /// <summary>A team of it got another captain before it was decided, so both captains no longer agreed.</summary>
    CaptainChanged = 6,
}
