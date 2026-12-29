using GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Domain.League;

/// <summary>A player of a season's bid draft: what staff say they are worth, and the highest bid on them while they are up. Part of
/// its <see cref="BidDraft"/>, which makes and changes it.</summary>
[AggregatePart(typeof(BidDraft))]
public class BidDraftPlayer
{
    /// <summary>For EF.</summary>
    private BidDraftPlayer() { }

    internal BidDraftPlayer(int seasonID, int userID)
    {
        SeasonID = seasonID;
        UserID = userID;
    }

    public int SeasonID { get; private set; }
    public int UserID { get; private set; }
    /// <summary>A captain's comes out of their money; any other player's is the lowest bid on them. Null: none set.</summary>
    public int? Value { get; private set; }
    /// <summary>The highest bid, while the player is up; null: none.</summary>
    public int? HighestBid { get; private set; }
    /// <summary>The team whose bid it is.</summary>
    public int? TeamID { get; private set; }
    /// <summary>When the bid wins the player, unless one beats it; null: no bid, or the draft is paused.</summary>
    public DateTime? EndsAt { get; private set; }

    internal void Worth(int? value) => Value = value;

    internal void BidOn(int teamID, int amount, DateTime endsAt) => (TeamID, HighestBid, EndsAt) = (teamID, amount, endsAt);

    internal void TakeBidOf(BidDraftPlayer other) => (TeamID, HighestBid, EndsAt) = (other.TeamID, other.HighestBid, other.EndsAt);

    internal void ClearBid() => (TeamID, HighestBid, EndsAt) = (null, null, null);

    internal void EndAt(DateTime? endsAt) => EndsAt = endsAt;
}
