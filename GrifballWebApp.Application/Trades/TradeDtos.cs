using System.ComponentModel.DataAnnotations;
using GrifballWebApp.Domain.League;

namespace GrifballWebApp.Application.Trades;

/// <summary>An offer: a player of the captain's team for one of another team of the season.</summary>
public class OfferTradeDto
{
    /// <summary>The captain's own player.</summary>
    public required int PlayerUserID { get; set; }
    /// <summary>The player they want for them, of another team.</summary>
    public required int OtherPlayerUserID { get; set; }
}

public class AnswerTradeDto
{
    /// <summary>Accept it (false declines it).</summary>
    public required bool Accept { get; set; }
}

public class DecideTradeDto
{
    /// <summary>Approve it (false rejects it).</summary>
    public required bool Approve { get; set; }
    /// <summary>Notes for the two captains.</summary>
    [MaxLength(Trade.NotesMaxLength)]
    public string? Notes { get; set; }
}

/// <summary>A trade made: its ID.</summary>
public record TradeOfferedDto(int TradeID);

/// <summary>A team's side of a trade: the player it gives.</summary>
public class TradeSideDto
{
    public required int TeamID { get; init; }
    public required string TeamName { get; init; }
    public required int PlayerUserID { get; init; }
    public required string Player { get; init; }
}

public class TradeDto
{
    public required int TradeID { get; init; }
    public required int SeasonID { get; init; }
    public required string SeasonName { get; init; }
    /// <summary>The team whose captain offers.</summary>
    public required TradeSideDto Team { get; init; }
    /// <summary>The team the offer is made to.</summary>
    public required TradeSideDto OtherTeam { get; init; }
    public required TradeStatus Status { get; init; }
    public required DateTime OfferedAt { get; init; }
    /// <summary>When the other captain accepted or declined it; null until then.</summary>
    public DateTime? AnsweredAt { get; init; }
    /// <summary>When it was approved, rejected or withdrawn, or closed as a captain changed; null until then.</summary>
    public DateTime? DecidedAt { get; init; }
    /// <summary>The staff member's notes, for the two captains and staff.</summary>
    public string? StaffNotes { get; init; }
    /// <summary>Why an open trade can't happen now; null when it can, or when it is no longer open.</summary>
    public string? WhyNotPossible { get; init; }
    /// <summary>The viewer is the captain it waits for: they may accept it (when still possible) or decline it.</summary>
    public required bool CanAnswer { get; init; }
    /// <summary>The viewer is staff and may decide it: both captains agree, and they are no part of it themselves.</summary>
    public required bool CanDecide { get; init; }
    /// <summary>The viewer captains the offering team and it is still open.</summary>
    public required bool CanWithdraw { get; init; }
}

public class TradePlayerDto
{
    public required int UserID { get; init; }
    public required string Name { get; init; }
}

/// <summary>A team and its players who can be traded: all but its captain.</summary>
public class TradeTeamDto
{
    public required int TeamID { get; init; }
    public required string TeamName { get; init; }
    public required List<TradePlayerDto> Players { get; init; }
}

/// <summary>A season that takes trades, and who of each team can be traded, the captain's own team first.</summary>
public class SeasonTradablesDto
{
    public required int SeasonID { get; init; }
    public required List<TradeTeamDto> Teams { get; init; }
}

/// <summary>A team's trades as its page shows them, and what its captain can offer.</summary>
public class TeamTradesDto
{
    /// <summary>The viewer captains the team.</summary>
    public required bool IsCaptain { get; init; }
    /// <summary>Why the season takes no trades (its playoffs have started, say); null when it does.</summary>
    public string? WhyClosed { get; init; }
    /// <summary>The team's trades the viewer may see, newest first.</summary>
    public required List<TradeDto> Trades { get; init; }
    /// <summary>The season's teams and who of each can be traded, this team first; for its captain while trades are open, else empty.</summary>
    public required List<TradeTeamDto> Teams { get; init; }
}
