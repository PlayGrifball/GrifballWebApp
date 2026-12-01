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
}
