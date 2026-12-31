using GrifballWebApp.Domain.League;

namespace GrifballWebApp.Application.Draft;

/// <summary>How a season is drafted, and a bid draft's rules: what the season editor shows and saves.</summary>
public sealed class DraftSettingsDto
{
    public required DraftType DraftType { get; init; }
    /// <summary>Each team's money, unless staff typed another for it on the draft board.</summary>
    public int Budget { get; init; } = BidDraft.DefaultRules.Budget;
    /// <summary>How many players a team buys up to, its captain counted.</summary>
    public int TeamSize { get; init; } = BidDraft.DefaultRules.TeamSize;
    public int MinimumBid { get; init; } = BidDraft.DefaultRules.MinimumBid;
    public int MinimumRaise { get; init; } = BidDraft.DefaultRules.MinimumRaise;
    /// <summary>How long the highest bid must stand to win.</summary>
    public int BidSeconds { get; init; } = BidDraft.DefaultRules.BidSeconds;

    /// <summary>The bid draft's rules among them.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public BidDraftRules Rules => new(Budget, TeamSize, MinimumBid, MinimumRaise, BidSeconds);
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
    /// <summary>The players on no team.</summary>
    public required List<BidPlayerDto> Players { get; init; }
    /// <summary>What staff are told before they lock the captains, in numbers (<see cref="BidDraft.CheckBeforeLocking"/>); none once they are locked.</summary>
    public required IReadOnlyList<string> BeforeLocking { get; init; }
}

/// <summary>A team's money.</summary>
public sealed class BidTeamDto
{
    public required int TeamID { get; init; }
    public required int CaptainID { get; init; }
    public required string CaptainName { get; init; }
    public required string TeamName { get; init; }
    /// <summary>What the team began with.</summary>
    public required int Budget { get; init; }
    /// <summary>What staff typed as the team's money; null: it has the season's amount.</summary>
    public required int? TypedMoney { get; init; }
    /// <summary>The team has a new captain since its money was set: staff are asked to check it.</summary>
    public required bool CheckMoney { get; init; }
    public required int Spent { get; init; }
    /// <summary>What its open bids hold.</summary>
    public required int BidsOut { get; init; }
    public required int Left { get; init; }
    public required int PlacesLeft { get; init; }
    /// <summary>The most its next bid may be: what is left, less the lowest bid for each other place.</summary>
    public required int HighestNextBid { get; init; }
}

/// <summary>A player of a bid draft, on no team yet.</summary>
public sealed class BidPlayerDto
{
    public required int PersonID { get; init; }
    public required string Name { get; init; }
    /// <summary>What staff say they are worth, the lowest bid on them; null: nothing set.</summary>
    public required int? Value { get; init; }
    /// <summary>The lowest bid they take now.</summary>
    public required int LowestBid { get; init; }
    public required int? HighestBid { get; init; }
    /// <summary>The team whose bid it is.</summary>
    public required int? TeamID { get; init; }
    /// <summary>When the bid wins them; null: no bid, or the draft is paused.</summary>
    public required DateTime? EndsAt { get; init; }
}

/// <summary>A team's money as staff typed it; null: the season's amount.</summary>
public sealed class TeamMoneyDto
{
    public required int TeamID { get; init; }
    public int? Money { get; init; }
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

/// <summary>What the last bid draft of a season's league says of this one's players and captains, for staff to set their values and money by.</summary>
public sealed class LastBidDraftDto
{
    public required int SeasonID { get; init; }
    public required string SeasonName { get; init; }
    /// <summary>What was paid then for each player up now who has no value yet, and the value that makes, by name.</summary>
    public required List<LastPriceDto> Prices { get; init; }
    /// <summary>What each captain of now had to spend then, if they captained a team: only a hint.</summary>
    public required List<LastMoneyDto> Money { get; init; }
}

/// <summary>What a team paid for a player in the last bid draft.</summary>
public sealed class LastPriceDto
{
    public required int PersonID { get; init; }
    public required string Name { get; init; }
    public required int Price { get; init; }
    /// <summary>The value filling in gives the player: half of the price, within the season's rules.</summary>
    public required int Value { get; init; }
}

/// <summary>What a captain's team had to spend in the last bid draft.</summary>
public sealed class LastMoneyDto
{
    public required int CaptainID { get; init; }
    public required string Name { get; init; }
    public required int Money { get; init; }
}
