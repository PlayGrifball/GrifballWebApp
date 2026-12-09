using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GrifballWebApp.Domain.Players;
public class XboxUserConfiguration : IEntityTypeConfiguration<XboxUser>
{
    public void Configure(EntityTypeBuilder<XboxUser> entity)
    {
        entity.ToTable("XboxUsers", "Xbox", tb => tb.IsTemporal());

        entity.HasKey(e => e.XboxUserID);

        // Bounded: the season stats group by it, and SQL Server reserves memory by a column's type, not its values
        entity.Property(e => e.Gamertag).HasMaxLength(100);

        // Value always comes from 343
        entity.Property(e => e.XboxUserID).ValueGeneratedNever();
        // Worked out from its past gamertags, not stored
        entity.Ignore(e => e.LastRenamedAt);

        entity.HasOne(d => d.User)
            .WithOne(p => p.XboxUser)
            .HasForeignKey<User>(d => d.XboxUserID)
            .IsRequired(false);
    }
}
