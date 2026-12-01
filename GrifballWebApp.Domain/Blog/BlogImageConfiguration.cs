using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GrifballWebApp.Domain.Blog;

public class BlogImageConfiguration : IEntityTypeConfiguration<BlogImage>
{
    public void Configure(EntityTypeBuilder<BlogImage> entity)
    {
        // Not temporal: an image never changes
        entity.ToTable("BlogImages", "Blog");

        entity.HasKey(e => e.BlogImageID);
        entity.Property(e => e.BlogImageID).ValueGeneratedNever();

        entity.Property(e => e.ContentType).HasMaxLength(100).IsRequired();
        entity.Property(e => e.Content).IsRequired();
    }
}
