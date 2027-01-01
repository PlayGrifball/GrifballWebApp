using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GrifballWebApp.Domain.League;

public class BidDraftConfiguration : IEntityTypeConfiguration<BidDraft>
{
    public void Configure(EntityTypeBuilder<BidDraft> entity)
    {
        // One a season, made when staff first choose a bid draft or set its rules
        entity.ToTable("BidDrafts", "Event", tb => tb.IsTemporal());

        entity.HasKey(e => e.SeasonID);
        entity.Property(e => e.SeasonID).ValueGeneratedNever();
        // Its columns together, not stored again
        entity.Ignore(e => e.Rules);

        // Gone with its season
        entity.HasOne<Season>()
            .WithOne()
            .HasForeignKey<BidDraft>(e => e.SeasonID)
            .OnDelete(DeleteBehavior.Cascade);

        entity.HasMany(e => e.Players)
            .WithOne()
            .HasForeignKey(e => e.SeasonID)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class BidDraftPlayerConfiguration : IEntityTypeConfiguration<BidDraftPlayer>
{
    public void Configure(EntityTypeBuilder<BidDraftPlayer> entity)
    {
        entity.ToTable("BidDraftPlayers", "Event", tb =>
        {
            tb.IsTemporal();
            // A bid is a team's (BidDraft.Bid)
            tb.HasCheckConstraint("CK_Event_BidDraftPlayers_BidHasTeam",
                "(HighestBid IS NULL AND TeamID IS NULL AND EndsAt IS NULL) OR (HighestBid IS NOT NULL AND TeamID IS NOT NULL)");
        });

        entity.HasKey(e => new { e.SeasonID, e.UserID });

        entity.HasOne<User>()
            .WithMany()
            .HasForeignKey(e => e.UserID)
            .OnDelete(DeleteBehavior.Restrict);

        // The team's bids go before the team does (BidDraft.RemoveBidsOf): a second cascade path from the season isn't allowed
        entity.HasOne<Team>()
            .WithMany()
            .HasForeignKey(e => e.TeamID)
            .OnDelete(DeleteBehavior.Restrict);

        // The bids whose time is up (BidDraftService.SellDueAsync), asked for every few seconds
        entity.HasIndex(e => e.EndsAt);
    }
}
