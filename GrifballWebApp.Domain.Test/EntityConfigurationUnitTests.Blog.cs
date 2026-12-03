using GrifballWebApp.Domain.Blog;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Domain.Test;

public partial class EntityConfigurationUnitTests
{
    [Test]
    public void BlogPostConfiguration_ItsOwnSchema_WithHistory()
    {
        var entity = Configured(new BlogPostConfiguration());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(TableOf(entity), Is.EqualTo(("Blog", "BlogPosts")));
            Assert.That(entity.IsTemporal(), Is.True, "What a post said before each edit");
            Assert.That(KeyOf(entity), Is.EqualTo(new List<string> { nameof(BlogPost.BlogPostID) }));
            Assert.That(MaxLengthOf(entity, nameof(BlogPost.Title)), Is.EqualTo(BlogPost.TitleMaxLength));
            Assert.That((NullableOf(entity, nameof(BlogPost.Title)), NullableOf(entity, nameof(BlogPost.Content))), Is.EqualTo(((bool?)false, (bool?)false)));
            Assert.That(IndexIsUnique(entity, nameof(BlogPost.PublishedAt)), Is.False);
        }
    }

    [Test]
    public void BlogImageConfiguration_WithoutHistory()
    {
        var entity = Configured(new BlogImageConfiguration());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(TableOf(entity), Is.EqualTo(("Blog", "BlogImages")));
            Assert.That(entity.IsTemporal(), Is.False, "An image never changes");
            Assert.That(KeyOf(entity), Is.EqualTo(new List<string> { nameof(BlogImage.BlogImageID) }));
            Assert.That(ValueGeneratedOf(entity, nameof(BlogImage.BlogImageID)), Is.EqualTo(Microsoft.EntityFrameworkCore.Metadata.ValueGenerated.Never), "random, made with the image");
            Assert.That(MaxLengthOf(entity, nameof(BlogImage.ContentType)), Is.EqualTo(100));
            Assert.That((NullableOf(entity, nameof(BlogImage.ContentType)), NullableOf(entity, nameof(BlogImage.Content))), Is.EqualTo(((bool?)false, (bool?)false)));
        }
    }

    [Test]
    public void BlogCommentConfiguration_DeletedWithItsPost_InOrder()
    {
        var entity = Configured(new BlogCommentConfiguration());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(TableOf(entity), Is.EqualTo(("Blog", "BlogComments")));
            Assert.That(entity.IsTemporal(), Is.True, "What a comment said, and who removed it");
            Assert.That(KeyOf(entity), Is.EqualTo(new List<string> { nameof(BlogComment.BlogCommentID) }));
            Assert.That((MaxLengthOf(entity, nameof(BlogComment.Body)), NullableOf(entity, nameof(BlogComment.Body))), Is.EqualTo(((int?)BlogComment.BodyMaxLength, (bool?)false)));
            var post = entity.GetForeignKeys().Single();
            Assert.That(post.DeleteBehavior, Is.EqualTo(DeleteBehavior.Cascade));
            Assert.That(post.Properties.Select(p => p.Name), Is.EqualTo(new[] { nameof(BlogComment.BlogPostID) }));
            Assert.That(entity.GetIndexes().Any(i => i.Properties.Select(p => p.Name).SequenceEqual(new[] { nameof(BlogComment.BlogPostID), nameof(BlogComment.CreatedAt) })), Is.True);
        }
    }
}
