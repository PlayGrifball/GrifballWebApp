using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GrifballWebApp.Domain.Players;

public class StaffActionConfiguration : IEntityTypeConfiguration<StaffAction>
{
    public void Configure(EntityTypeBuilder<StaffAction> entity)
    {
        entity.ToTable("StaffActions", "Auth", tb => tb.IsTemporal());

        entity.HasKey(e => e.StaffActionID);

        entity.Property(e => e.Action).HasMaxLength(StaffAction.ActionMaxLength).IsRequired();
        entity.Property(e => e.Summary).HasMaxLength(StaffAction.SummaryMaxLength).IsRequired();
        entity.Property(e => e.Link).HasMaxLength(StaffAction.LinkMaxLength);

        // Restrict: a staff member with entries is never deleted from under them; a merge moves their entries first
        entity.HasOne<User>()
            .WithMany()
            .HasForeignKey(e => e.ActorUserID)
            .OnDelete(DeleteBehavior.Restrict);

        // The log, newest first
        entity.HasIndex(e => e.OccurredAt);
        entity.HasIndex(e => e.ActorUserID);
    }
}
