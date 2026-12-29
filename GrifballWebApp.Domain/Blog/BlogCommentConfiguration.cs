using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GrifballWebApp.Domain.Blog;

public class BlogCommentConfiguration : IEntityTypeConfiguration<BlogComment>
{
    public void Configure(EntityTypeBuilder<BlogComment> entity)
    {
        // Temporal: what a comment said, and who removed it
        entity.ToTable("BlogComments", "Blog", tb => tb.IsTemporal());

        entity.HasKey(e => e.BlogCommentID);

        entity.Property(e => e.Body).HasMaxLength(BlogComment.BodyMaxLength).IsRequired();

        // Deleted with its post
        entity.HasOne<BlogPost>()
            .WithMany()
            .HasForeignKey(e => e.BlogPostID)
            .OnDelete(DeleteBehavior.Cascade);

        // A post's comments, oldest first
        entity.HasIndex(e => new { e.BlogPostID, e.CreatedAt });
        entity.HasIndex(e => e.CreatedAt); // TEMPORARY dry run of add-migration.yml, removed before the PR is ready
    }
}
