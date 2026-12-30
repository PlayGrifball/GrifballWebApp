using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Domain.Blog;

namespace GrifballWebApp.Domain.Test;

/// <summary>A blog post's and image's rules.</summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
public class BlogAggregateTests
{
    private const string Content = """{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"Hi"}]}]}""";
    private static readonly DateTime At = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    [Test]
    public void Draft_TrimsTheTitle_AndIsNotPublished()
    {
        var post = BlogPost.Draft("  News  ", Content);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((post.Title, post.Content), Is.EqualTo(("News", Content)));
            Assert.That(post.PublishedAt, Is.Null);
        }
    }

    [Test]
    public void Publish_KeepsTheFirstDate_UntilUnpublished()
    {
        var post = BlogPost.Draft("News", Content);

        post.Publish(At);
        post.Publish(At.AddDays(1));
        var published = post.PublishedAt;
        post.Unpublish();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(published, Is.EqualTo(At));
            Assert.That(post.PublishedAt, Is.Null);
        }
    }

    [Test]
    public void Edit_RefusesABadTitleOrContent_AndChangesNothing()
    {
        var post = BlogPost.Draft("News", Content);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => post.Edit(" ", Content), Throws.TypeOf<BlogRuleException>());
            Assert.That(() => post.Edit(null, Content), Throws.TypeOf<BlogRuleException>());
            Assert.That(() => post.Edit(new string('a', BlogPost.TitleMaxLength + 1), Content), Throws.TypeOf<BlogRuleException>());
            Assert.That(() => post.Edit("Other", "nonsense"), Throws.TypeOf<BlogRuleException>());
            Assert.That(post.Title, Is.EqualTo("News"));
        }
    }

    [TestCase(null, "A post needs some text or an image.")]
    [TestCase("""{"type":"doc","content":[]}""", "A post needs some text or an image.")]
    [TestCase("nonsense", "The post's content couldn't be read.")]
    [TestCase("""{"type":"doc","content":[{"type":"image","attrs":{"src":"http://elsewhere/a.png"}}]}""", "An image has to be uploaded: one from another site can't be used.")]
    public void Edit_RefusesContentInTheBlogsOwnWords(string? content, string message)
        => Assert.That(() => BlogPost.Draft("News", content), Throws.TypeOf<BlogRuleException>().With.Message.EqualTo(message));

    [Test]
    public void Edit_RefusesAPostThatIsTooLong_InTheBlogsOwnWords()
    {
        var long_ = $$"""{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"{{new string('a', 200_001)}}"}]}]}""";

        Assert.That(() => BlogPost.Draft("News", long_), Throws.TypeOf<BlogRuleException>().With.Message.EqualTo("The post is too long."));
    }

    [TestCase(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, "image/png")]
    [TestCase(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }, "image/jpeg")]
    [TestCase(new byte[] { 0x47, 0x49, 0x46, 0x38, 0x39, 0x61 }, "image/gif")]
    [TestCase(new byte[] { 0x52, 0x49, 0x46, 0x46, 1, 2, 3, 4, 0x57, 0x45, 0x42, 0x50 }, "image/webp")]
    public void Upload_ReadsTheTypeFromTheBytes(byte[] content, string type)
    {
        var image = BlogImage.Upload(content, At);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((image.ContentType, image.UploadedAt), Is.EqualTo((type, At)));
            Assert.That(image.Content, Is.EqualTo(content));
        }
    }

    [Test]
    public void Upload_RefusesAnEmptyATooLargeAndAnotherKindOfFile()
    {
        var tooLarge = new byte[BlogImage.MaxBytes + 1];

        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => BlogImage.Upload([], At), Throws.TypeOf<BlogRuleException>().With.Message.Contains("empty"));
            Assert.That(() => BlogImage.Upload(tooLarge, At), Throws.TypeOf<BlogRuleException>().With.Message.Contains("5 MB"));
            Assert.That(() => BlogImage.Upload("<svg onload=alert(1)>"u8.ToArray(), At), Throws.TypeOf<BlogRuleException>().With.Message.Contains("PNG"));
        }
    }

    [Test]
    public void Upload_ReadsAnOlderGif_AndRefusesAnotherRiffFile()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(BlogImage.Upload([0x47, 0x49, 0x46, 0x38, 0x37, 0x61], At).ContentType, Is.EqualTo("image/gif"));
            Assert.That(() => BlogImage.Upload([0x52, 0x49, 0x46, 0x46, 1, 2, 3, 4, 0x57, 0x41, 0x56, 0x45], At), Throws.TypeOf<BlogRuleException>());
        }
    }

    [Test]
    public void Announce_IsOnce_AndNeverForADraft()
    {
        var post = BlogPost.Draft("News", Content);

        var draft = post.Announce(At);
        post.Publish(At);
        var first = post.Announce(At);
        post.Unpublish();
        post.Publish(At.AddDays(1));
        var again = post.Announce(At.AddDays(1));

        using (Assert.EnterMultipleScope())
        {
            Assert.That((draft, first, again), Is.EqualTo((false, true, false)));
            Assert.That(post.AnnouncedAt, Is.EqualTo(At));
        }
    }

    [TestCase("  Nice post  ", "Nice post")]
    [TestCase("line\nbreak", "line\nbreak")]
    public void ACommentIsTrimmed(string body, string kept)
        => Assert.That(BlogComment.Write(4, body).Body, Is.EqualTo(kept));

    [Test]
    public void ACommentRefusesNothingAndTooMuch()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => BlogComment.Write(4, null), Throws.TypeOf<BlogRuleException>().With.Message.Contains("empty"));
            Assert.That(() => BlogComment.Write(4, "   "), Throws.TypeOf<BlogRuleException>());
            Assert.That(() => BlogComment.Write(4, new string('a', BlogComment.BodyMaxLength + 1)), Throws.TypeOf<BlogRuleException>().With.Message.Contains("2000"));
            Assert.That(BlogComment.Write(4, new string('a', BlogComment.BodyMaxLength)).BlogPostID, Is.EqualTo(4));
        }
    }
}
