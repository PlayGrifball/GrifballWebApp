using GrifballWebApp.Domain.League;

namespace GrifballWebApp.Application.Draft;

/// <summary>How a season is drafted, and a bid draft's rules: what the season editor shows and saves.</summary>
public sealed class DraftSettingsDto
{
    public required DraftType DraftType { get; init; }
    /// <summary>Every captain's money, before their own value comes out of it.</summary>
    public int Budget { get; init; } = BidDraft.DefaultRules.Budget;
    /// <summary>How many players a team buys up to, its captain counted.</summary>
    public int TeamSize { get; init; } = BidDraft.DefaultRules.TeamSize;
    public int MinimumBid { get; init; } = BidDraft.DefaultRules.MinimumBid;
    public int MinimumRaise { get; init; } = BidDraft.DefaultRules.MinimumRaise;
    /// <summary>How long the highest bid must stand to win.</summary>
    public int BidSeconds { get; init; } = BidDraft.DefaultRules.BidSeconds;
    /// <summary>How many of the players nobody bought each team may pick once the bidding is over.</summary>
    public int ExtraPicks { get; init; } = BidDraft.DefaultRules.ExtraPicks;

    /// <summary>The bid draft's rules among them.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public BidDraftRules Rules => new(Budget, TeamSize, MinimumBid, MinimumRaise, BidSeconds, ExtraPicks);
}

/// <summary>A season's bid draft as its board shows it.</summary>
public sealed class BidDraftDto
{
    public required int SeasonID { get; init; }
    public required DraftSettingsDto Settings { get; init; }
    public required BidDraftStage Stage { get; init; }
    /// <summary>Staff ended the bidding: they may open it again.</summary>
    public required bool BiddingEnded { get; init; }
    /// <summary>The captain whose pick it is of the players left over; null: no one's.</summary>
    public required int? OnDeckCaptainID { get; init; }
    /// <summary>The server's time as this was read, which the bids' ends are counted down from.</summary>
    public required DateTime Now { get; init; }
    public required List<BidTeamDto> Teams { get; init; }
    /// <summary>The players on no team, then the captains (for their values).</summary>
    public required List<BidPlayerDto> Players { get; init; }
}

/// <summary>A captain's money.</summary>
public sealed class BidTeamDto
{
    public required int TeamID { get; init; }
    public required int CaptainID { get; init; }
    public required string TeamName { get; init; }
    /// <summary>What they began with, their own value taken off.</summary>
    public required int Budget { get; init; }
    public required int Spent { get; init; }
    /// <summary>What their open bids hold.</summary>
    public required int BidsOut { get; init; }
    public required int Left { get; init; }
    public required int PlacesLeft { get; init; }
    /// <summary>The most their next bid may be: what is left, less the lowest bid for each other place.</summary>
    public required int HighestNextBid { get; init; }
}

/// <summary>A player of a bid draft: still up, or a captain.</summary>
public sealed class BidPlayerDto
{
    public required int PersonID { get; init; }
    public required string Name { get; init; }
    public required bool IsCaptain { get; init; }
    /// <summary>What staff say they are worth; null: nothing set.</summary>
    public required int? Value { get; init; }
    /// <summary>The lowest bid they take now.</summary>
    public required int LowestBid { get; init; }
    public required int? HighestBid { get; init; }
    /// <summary>The team whose bid it is.</summary>
    public required int? TeamID { get; init; }
    /// <summary>When the bid wins them; null: no bid, or the draft is paused.</summary>
    public required DateTime? EndsAt { get; init; }
}

/// <summary>What staff say a player is worth; a null value takes it away.</summary>
public sealed class PlayerValueDto
{
    public required int PersonID { get; init; }
    public int? Value { get; init; }
}

/// <summary>The player whose highest bid is taken away.</summary>
public sealed class RemoveBidDto
{
    public required int PersonID { get; init; }
}

/// <summary>A bid, by the captain asking, or by staff for <see cref="CaptainID"/>.</summary>
public sealed class PlaceBidDto
{
    public required int PersonID { get; init; }
    public required int Amount { get; init; }
    /// <summary>Whose bid it is; null: the captain's who asks.</summary>
    public int? CaptainID { get; init; }
}
