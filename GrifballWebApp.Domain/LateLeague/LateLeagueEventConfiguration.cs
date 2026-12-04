using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GrifballWebApp.Domain.LateLeague;

public class LateLeagueEventConfiguration : IEntityTypeConfiguration<LateLeagueEvent>
{
    public void Configure(EntityTypeBuilder<LateLeagueEvent> entity)
    {
        entity.ToTable("LateLeagueEvents", "Matchmaking", tb =>
        {
            tb.IsTemporal();
            // It ends after it starts (LateLeagueEvent.Edit)
            tb.HasCheckConstraint("CK_Matchmaking_LateLeagueEvents_EndsAfterStart", "StartsAt < EndsAt");
            // A metric is one of LateLeagueEventMetric (1 Wins to 8 Medal)
            tb.HasCheckConstraint("CK_Matchmaking_LateLeagueEvents_MetricKnown", "Metric BETWEEN 1 AND 8");
            tb.HasCheckConstraint("CK_Matchmaking_LateLeagueEvents_MinGamesInRange", "MinGames BETWEEN 0 AND 100");
            // A win percent (2) needs a minimum of one game
            tb.HasCheckConstraint("CK_Matchmaking_LateLeagueEvents_WinPercentNeedsMinGames", "Metric <> 2 OR MinGames >= 1");
            // Only a medal event (8) has a medal, and it has one
            tb.HasCheckConstraint("CK_Matchmaking_LateLeagueEvents_MedalOnlyForMedalMetric",
                "(Metric = 8 AND MedalID IS NOT NULL) OR (Metric <> 8 AND MedalID IS NULL)");
        });

        entity.HasKey(e => e.LateLeagueEventID);

        entity.Property(e => e.Name).HasMaxLength(LateLeagueEvent.NameMaxLength).IsRequired();
        entity.Property(e => e.Description).HasMaxLength(LateLeagueEvent.DescriptionMaxLength);

        // The list and the announcement job read by when an event opens
        entity.HasIndex(e => e.StartsAt);
    }
}
