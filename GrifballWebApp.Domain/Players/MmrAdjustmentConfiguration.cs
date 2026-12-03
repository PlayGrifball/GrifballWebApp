using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GrifballWebApp.Domain.Players;

public class MmrAdjustmentConfiguration : IEntityTypeConfiguration<MmrAdjustment>
{
    /// <summary>An adjustment moves the MMR (not by 0), by at most <see cref="User.MaxMmrAdjustment"/>, and never to below 0.</summary>
    public static readonly string Moves = $"MmrBefore >= 0 AND MmrAfter >= 0 AND Change <> 0 AND Change >= -{User.MaxMmrAdjustment} AND Change <= {User.MaxMmrAdjustment}";

    public void Configure(EntityTypeBuilder<MmrAdjustment> builder)
    {
        builder.ToTable("MmrAdjustments", "Auth", tb =>
        {
            tb.IsTemporal(true);
            tb.HasCheckConstraint("CK_Auth_MmrAdjustments_Moves", Moves);
        });

        builder.HasKey(x => x.MmrAdjustmentID);
        builder.Property(x => x.Reason).HasMaxLength(MmrAdjustment.ReasonMaxLength).IsRequired();
        builder.HasIndex(x => x.UserID);

        // Restrict: an adjustment is history, never taken with its user; a merge moves it first
        builder.HasOne(x => x.User)
            .WithMany()
            .HasForeignKey(x => x.UserID)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
