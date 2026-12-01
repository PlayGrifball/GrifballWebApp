using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GrifballWebApp.Domain.Blog;

public class BlogPostConfiguration : IEntityTypeConfiguration<BlogPost>
{
    public void Configure(EntityTypeBuilder<BlogPost> entity)
    {
        // Temporal: what a post said before each edit
        entity.ToTable("BlogPosts", "Blog", tb => tb.IsTemporal());

        entity.HasKey(e => e.BlogPostID);

        entity.Property(e => e.Title).HasMaxLength(BlogPost.TitleMaxLength).IsRequired();
        entity.Property(e => e.Content).IsRequired();

        // The list: the published ones, newest first
        entity.HasIndex(e => e.PublishedAt);
    }
}
