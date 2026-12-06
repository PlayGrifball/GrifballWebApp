using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GrifballWebApp.Domain.Players;

public class XboxUserGamertagCheckConfiguration : IEntityTypeConfiguration<XboxUserGamertagCheck>
{
    public void Configure(EntityTypeBuilder<XboxUserGamertagCheck> entity)
    {
        // Bookkeeping of the gamertag refresh (like XboxUserArmor): rewritten on every check, no history kept
        entity.ToTable("XboxUserGamertagChecks", "Xbox");

        entity.HasKey(e => e.XboxUserID);
        entity.Property(e => e.XboxUserID).ValueGeneratedNever();

        entity.HasOne(e => e.XboxUser)
            .WithMany()
            .HasForeignKey(e => e.XboxUserID)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
