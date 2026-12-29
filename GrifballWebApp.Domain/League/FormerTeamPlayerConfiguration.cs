using GrifballWebApp.Domain.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GrifballWebApp.Domain.League;

public class FormerTeamPlayerConfiguration : IEntityTypeConfiguration<FormerTeamPlayer>
{
    public void Configure(EntityTypeBuilder<FormerTeamPlayer> entity)
    {
        entity.ToTable("FormerTeamPlayers", "Event", tb => tb.IsTemporal());

        entity.HasKey(e => e.FormerTeamPlayerID);

        // Not unique: a player may leave a team, come back and leave again
        entity.HasIndex(e => new { e.UserID, e.TeamID });

        entity.HasOne(d => d.Team)
            .WithMany(p => p.FormerPlayers)
            .HasForeignKey(d => d.TeamID);

        entity.HasOne(d => d.User)
            .WithMany()
            .HasForeignKey(d => d.UserID);
    }
}
