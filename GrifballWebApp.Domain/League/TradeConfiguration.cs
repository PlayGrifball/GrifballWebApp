using GrifballWebApp.Domain.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GrifballWebApp.Domain.League;

public class TradeConfiguration : IEntityTypeConfiguration<Trade>
{
    public void Configure(EntityTypeBuilder<Trade> entity)
    {
        entity.ToTable("Trades", "Event", tb =>
        {
            tb.IsTemporal();
            // When it ended, and who ended it: a captain or staff, but nobody a trade closed as a captain changed
            tb.HasCheckConstraint("CK_Event_Trades_EndedHasDecider",
                "(Status IN (0, 1, 2) AND DecidedByUserID IS NULL AND DecidedAt IS NULL) OR (Status IN (3, 4, 5) AND DecidedByUserID IS NOT NULL AND DecidedAt IS NOT NULL) OR (Status = 6 AND DecidedByUserID IS NULL AND DecidedAt IS NOT NULL)");
            // Accepted, declined, and what staff decided were answered; an offer wasn't yet (one withdrawn, or closed as a captain changed, may have been)
            tb.HasCheckConstraint("CK_Event_Trades_AnsweredHasAnswerer",
                "(Status IN (0, 3, 6) AND AnsweredByUserID IS NULL AND AnsweredAt IS NULL) OR (Status <> 0 AND AnsweredByUserID IS NOT NULL AND AnsweredAt IS NOT NULL)");
            tb.HasCheckConstraint("CK_Event_Trades_TwoTeams", "TeamID <> OtherTeamID");
        });

        entity.HasKey(t => t.TradeID);
        // Computed from Status
        entity.Ignore(t => t.IsOpen);
        entity.Property(t => t.StaffNotes).HasMaxLength(Trade.NotesMaxLength);
        entity.Property(t => t.Status).HasConversion<int>();

        entity.HasOne(t => t.Season).WithMany().HasForeignKey(t => t.SeasonID).OnDelete(DeleteBehavior.Cascade);
        // Not cascades: SQL Server allows one path from the season. A team that goes takes its trades with it (TradeEnds)
        entity.HasOne(t => t.Team).WithMany().HasForeignKey(t => t.TeamID).OnDelete(DeleteBehavior.NoAction);
        entity.HasOne(t => t.OtherTeam).WithMany().HasForeignKey(t => t.OtherTeamID).OnDelete(DeleteBehavior.NoAction);

        entity.HasOne(t => t.Player).WithMany().HasForeignKey(t => t.PlayerUserID).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne(t => t.OtherPlayer).WithMany().HasForeignKey(t => t.OtherPlayerUserID).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne(t => t.OfferedByUser).WithMany().HasForeignKey(t => t.OfferedByUserID).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne(t => t.AnsweredByUser).WithMany().HasForeignKey(t => t.AnsweredByUserID).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne(t => t.DecidedByUser).WithMany().HasForeignKey(t => t.DecidedByUserID).OnDelete(DeleteBehavior.Restrict);

        entity.HasIndex(t => t.Status);
    }
}
