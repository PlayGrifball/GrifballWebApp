using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GrifballWebApp.Domain.Players;

public class MmrChangeConfiguration : IEntityTypeConfiguration<MmrChange>
{
    /// <summary>A change moves the MMR, never to below 0, for a reason there is.</summary>
    public const string Moves = "MmrBefore >= 0 AND MmrAfter >= 0 AND MmrBefore <> MmrAfter AND Reason IN (1, 2)";

    public void Configure(EntityTypeBuilder<MmrChange> builder)
    {
        builder.ToTable("MmrChanges", "Auth", tb =>
        {
            tb.IsTemporal(true);
            tb.HasCheckConstraint("CK_Auth_MmrChanges_Moves", Moves);
        });

        builder.HasKey(x => x.MmrChangeID);
        builder.HasIndex(x => x.UserID);

        // Restrict: a change is history, never taken with its user; a merge moves it first
        builder.HasOne(x => x.User)
            .WithMany()
            .HasForeignKey(x => x.UserID)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
