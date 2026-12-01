using GrifballWebApp.Application.Blog;
using GrifballWebApp.Application.Test.TestDoubles;
using GrifballWebApp.Domain.Blog;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace GrifballWebApp.Application.Test;

[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public class BlogServiceTests
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly string[] PublishedTitles = ["Newer", "Older"];
    private static readonly string[] AllTitles = ["Draft", "Newer", "Older"];
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
    private FakeApplicationDbContext _db = null!;
    private BlogService _blog = null!;

    [SetUp]
    public void SetUp()
    {
        _db = new FakeApplicationDbContext();
        _blog = new BlogService(_db, _time);
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    private static SaveBlogPostRequest Request(string title, string text = "Hi") => new()
    {
        Title = title,
        Content = $$"""{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"{{text}}"}]}]}""",
    };

    [Test]
    public async Task List_HidesDraftsFromReaders_AndPutsThemFirstForWriters_ThenTheLastPublished()
    {
        var older = await _blog.CreateAsync(Request("Older"));
        await _blog.PublishAsync(older.BlogPostID, true);
        _time.Advance(TimeSpan.FromDays(1));
        var newer = await _blog.CreateAsync(Request("Newer", "The news"));
        await _blog.PublishAsync(newer.BlogPostID, true);
        await _blog.CreateAsync(Request("Draft"));

        var readers = await _blog.ListAsync(withDrafts: false);
        var writers = await _blog.ListAsync(withDrafts: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(readers.Select(p => p.Title), Is.EqualTo(PublishedTitles));
            Assert.That(writers.Select(p => p.Title), Is.EqualTo(AllTitles));
            Assert.That((readers[0].Excerpt, readers[0].AuthorName), Is.EqualTo(("The news", (string?)null)));
        }
    }

    [Test]
    public async Task Get_RefusesADraftToReaders_AndNamesTheAuthor()
    {
        var author = Domain.Players.User.Register("login-name", displayName: "Spence");
        _db.Users.Add(author);
        await _db.SaveChangesAsync();
        var created = await _blog.CreateAsync(Request("News"));
        await _db.BlogPosts.ExecuteUpdateAsync(s => s.SetProperty(p => p.CreatedByID, author.Id));

        var seen = await _blog.GetAsync(created.BlogPostID, withDrafts: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => _blog.GetAsync(created.BlogPostID, withDrafts: false), Throws.TypeOf<BlogPostNotFoundException>());
            Assert.That(seen.AuthorName, Is.EqualTo("Spence"), "never the login name");
            Assert.That(seen.Content, Is.EqualTo(Request("News").Content));
        }
    }

    [Test]
    public async Task Edit_Unpublish_AndDelete_ChangeThePost()
    {
        var created = await _blog.CreateAsync(Request("News"));
        await _blog.PublishAsync(created.BlogPostID, true);

        var edited = await _blog.EditAsync(created.BlogPostID, Request("Changed"));
        var unpublished = await _blog.PublishAsync(created.BlogPostID, false);
        await _blog.DeleteAsync(created.BlogPostID);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(edited.Title, Is.EqualTo("Changed"));
            Assert.That(edited.PublishedAt, Is.EqualTo(_time.GetUtcNow().UtcDateTime));
            Assert.That(unpublished.PublishedAt, Is.Null);
            Assert.That(await _db.BlogPosts.CountAsync(), Is.Zero);
        }
    }

    [Test]
    public void AChange_ToAPostThatIsNotThere_Throws()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => _blog.EditAsync(9, Request("x")), Throws.TypeOf<BlogPostNotFoundException>());
            Assert.That(() => _blog.PublishAsync(9, true), Throws.TypeOf<BlogPostNotFoundException>());
            Assert.That(() => _blog.DeleteAsync(9), Throws.TypeOf<BlogPostNotFoundException>());
        }
    }

    [Test]
    public async Task UploadImage_KeepsIt_AndSaysWhereItIsRead()
    {
        var uploaded = await _blog.UploadImageAsync(Png);

        var read = await _blog.GetImageAsync(uploaded.BlogImageID);
        var second = await _blog.UploadImageAsync(Png);
        // A draft's images are read by anyone who has their address, so it can't be guessed from another's
        var address = uploaded.Url[BlogContent.ImagePath.Length..];

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Guid.TryParseExact(address, "D", out _), Is.True, address);
            Assert.That(second.Url, Is.Not.EqualTo(uploaded.Url));
            Assert.That(uploaded.Url, Is.EqualTo(BlogContent.ImagePath + uploaded.BlogImageID));
            Assert.That(read!.ContentType, Is.EqualTo("image/png"));
            Assert.That(read.Content, Is.EqualTo(Png));
        }
    }

    [Test]
    public async Task TheClockDefaultsToTheSystems()
    {
        var created = await new BlogService(_db).CreateAsync(Request("News"));

        Assert.That(created.PublishedAt, Is.Null);
    }
}
