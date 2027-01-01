using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GrifballWebApp.Domain.League;

public partial class SignupWithdrawalConfiguration : IEntityTypeConfiguration<SignupWithdrawal>
{
    public void Configure(EntityTypeBuilder<SignupWithdrawal> entity)
    {
        entity.ToTable("SignupWithdrawals", "Event", tb => tb.IsTemporal());

        entity.HasKey(e => e.SignupWithdrawalID);

        entity.Property(e => e.Reason).HasMaxLength(SignupWithdrawal.MaxReasonLength);

        entity.HasIndex(e => new { e.UserID, e.SeasonID }).IsUnique();

        entity.HasOne(d => d.Season)
            .WithMany()
            .HasForeignKey(d => d.SeasonID);

        entity.HasOne(d => d.User)
            .WithMany()
            .HasForeignKey(d => d.UserID);

        OnConfigurePartial(entity);
    }

    partial void OnConfigurePartial(EntityTypeBuilder<SignupWithdrawal> entity);
}
