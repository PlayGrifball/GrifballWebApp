using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GrifballWebApp.Domain.Players;

public class HaloItemConfiguration : IEntityTypeConfiguration<HaloItem>
{
    public void Configure(EntityTypeBuilder<HaloItem> entity)
    {
        // Bookkeeping of the item job (like XboxUserImages): Halo's data with whole pictures, no history kept
        entity.ToTable("HaloItems", "Xbox");

        entity.HasKey(e => e.Id);
        entity.Property(e => e.Path).HasMaxLength(HaloItem.MaxPathLength);
        entity.Property(e => e.Type).HasMaxLength(HaloItem.MaxTypeLength);
        entity.Property(e => e.Name).HasMaxLength(HaloItem.MaxNameLength);
        entity.Property(e => e.ImageContentType).HasMaxLength(HaloItem.MaxContentTypeLength);

        entity.HasIndex(e => e.Path).IsUnique();
        entity.HasIndex(e => new { e.CheckedAt, e.Failed });
    }
}
