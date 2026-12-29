using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GrifballWebApp.Domain.League;

public class SeasonRulesConfiguration : IEntityTypeConfiguration<SeasonRules>
{
    public void Configure(EntityTypeBuilder<SeasonRules> entity)
    {
        // Its own table, one row a season, with what it said before each edit (as every table keeps): a season without a row has no rules
        entity.ToTable("SeasonRules", "Event", tb => tb.IsTemporal());

        entity.HasKey(e => e.SeasonID);
        entity.Property(e => e.SeasonID).ValueGeneratedNever();
        entity.Property(e => e.Content).IsRequired();

        // Gone with its season
        entity.HasOne<Season>()
            .WithOne()
            .HasForeignKey<SeasonRules>(e => e.SeasonID)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
