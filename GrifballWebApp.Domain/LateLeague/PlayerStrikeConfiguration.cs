using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GrifballWebApp.Domain.LateLeague;

public class PlayerStrikeConfiguration : IEntityTypeConfiguration<PlayerStrike>
{
    /// <summary>A ban for a time has its end and the others have none; a ban is of a known kind.</summary>
    public const string BanHasItsEnd = "(BanKind = 1 AND BanEndsAt IS NOT NULL) OR (BanKind IN (0, 2) AND BanEndsAt IS NULL)";

    /// <summary>A ban is lifted by someone, at a time, and only a ban is lifted.</summary>
    public const string LiftedByWhom = "(LiftedAt IS NULL AND LiftedByUserID IS NULL) OR (LiftedAt IS NOT NULL AND LiftedByUserID IS NOT NULL AND BanKind <> 0)";

    public void Configure(EntityTypeBuilder<PlayerStrike> builder)
    {
        builder.ToTable("PlayerStrikes", "Matchmaking", tb =>
        {
            tb.IsTemporal(true);
            tb.HasCheckConstraint("CK_Matchmaking_PlayerStrikes_BanHasItsEnd", BanHasItsEnd);
            tb.HasCheckConstraint("CK_Matchmaking_PlayerStrikes_LiftedByWhom", LiftedByWhom);
        });

        builder.HasKey(x => x.PlayerStrikeID);
        builder.Property(x => x.Reason).HasMaxLength(PlayerStrike.ReasonMaxLength).IsRequired();
        builder.HasIndex(x => x.UserID);

        // Restrict: a strike is history, never taken with its user; a merge moves it first
        builder.HasOne(x => x.User)
            .WithMany()
            .HasForeignKey(x => x.UserID)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
