using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GrifballWebApp.Domain.Players;

public class SpartanPictureConfiguration : IEntityTypeConfiguration<SpartanPicture>
{
    public void Configure(EntityTypeBuilder<SpartanPicture> entity)
    {
        // Whole files that never change, let go of when no render shows them: no history kept
        entity.ToTable("SpartanPictures", "Xbox");

        entity.HasKey(e => e.Id);
        entity.Property(e => e.Id).HasMaxLength(SpartanPicture.IdLength).ValueGeneratedNever();
        entity.Property(e => e.ContentType).HasMaxLength(SpartanPicture.MaxContentTypeLength);

        // What the render job looks for: those no file has named for long
        entity.HasIndex(e => e.NamedAt);
    }
}

public class UserSpartanFilePictureConfiguration : IEntityTypeConfiguration<UserSpartanFilePicture>
{
    public void Configure(EntityTypeBuilder<UserSpartanFilePicture> entity)
    {
        // Part of the file, which each render replaces whole: no history kept
        entity.ToTable("UserSpartanFilePictures", "Xbox");

        entity.HasKey(e => new { e.UserId, e.Name, e.PictureId });
        entity.Property(e => e.Name).HasMaxLength(UserSpartanFile.MaxNameLength);
        entity.Property(e => e.PictureId).HasMaxLength(SpartanPicture.IdLength);

        entity.HasOne<UserSpartanFile>()
            .WithMany(f => f.Pictures)
            .HasForeignKey(e => new { e.UserId, e.Name })
            .OnDelete(DeleteBehavior.Cascade);
        // The database refuses to let go of a picture a file still shows
        entity.HasOne<SpartanPicture>()
            .WithMany()
            .HasForeignKey(e => e.PictureId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
