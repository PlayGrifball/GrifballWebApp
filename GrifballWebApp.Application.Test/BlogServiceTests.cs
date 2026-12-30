using GrifballWebApp.Application.Blog;
using GrifballWebApp.Application.Test.TestDoubles;
using GrifballWebApp.Application.Outbox;
using GrifballWebApp.Domain.Blog;
using GrifballWebApp.Domain.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;

namespace GrifballWebApp.Application.Test;

[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public class BlogServiceTests
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly string[] FirstAndSecond = ["First", "Second"];
    private static readonly string[] NewerThenOlder = ["Newer", "Older"];
    private static readonly string[] PublishedTitles = ["Newer", "Older"];
    private static readonly string[] AllTitles = ["Draft", "Newer", "Older"];
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
    private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();
    private FakeApplicationDbContext _db = null!;
    private BlogService _blog = null!;

    [SetUp]
    public void SetUp()
    {
        _db = new FakeApplicationDbContext([new AuditInterceptor(_currentUser)]);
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
        var address = uploaded.Url[RichTextContent.ImagePath.Length..];

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Guid.TryParseExact(address, "D", out _), Is.True, address);
            Assert.That(second.Url, Is.Not.EqualTo(uploaded.Url));
            Assert.That(uploaded.Url, Is.EqualTo(RichTextContent.ImagePath + uploaded.BlogImageID));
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

    [Test]
    public async Task Publishing_AnnouncesThePostOnce_HoweverOftenItIsPublished()
    {
        var outbox = Substitute.For<IOutbox>();
        var blog = new BlogService(_db, _time, outbox);
        var created = await blog.CreateAsync(Request("News"));

        await blog.PublishAsync(created.BlogPostID, true);
        await blog.PublishAsync(created.BlogPostID, true);
        await blog.PublishAsync(created.BlogPostID, false);
        await blog.PublishAsync(created.BlogPostID, true);

        await outbox.Received(1).EnqueueAsync(BlogOutbox.Announce, Arg.Is<BlogAnnouncePayload>(p => p.BlogPostID == created.BlogPostID), Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Comments_CanBeWrittenOnPublishedPosts_AndOnDraftsByWritersAlone()
    {
        var created = await _blog.CreateAsync(Request("News"));
        var writer = new BlogViewer(1, true);
        var reader = new BlogViewer(2, false);

        _currentUser.GetCurrentUserId().Returns(1);
        var onDraft = await _blog.CommentAsync(created.BlogPostID, " First ", writer);
        await _blog.PublishAsync(created.BlogPostID, true);
        _currentUser.GetCurrentUserId().Returns(2);
        var second = await _blog.CommentAsync(created.BlogPostID, "Second", reader);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(onDraft.Body, Is.EqualTo("First"));
            Assert.That((await _blog.CommentsAsync(created.BlogPostID, reader)).Select(c => c.Body), Is.EqualTo(FirstAndSecond));
            Assert.That(second.CanDelete, Is.True);
            Assert.That(() => _blog.CommentAsync(created.BlogPostID, "x", BlogViewer.Anonymous), Throws.TypeOf<BlogRuleException>().With.Message.Contains("Sign in"));
        }

        await _blog.PublishAsync(created.BlogPostID, false);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => _blog.CommentsAsync(created.BlogPostID, reader), Throws.TypeOf<BlogPostNotFoundException>());
            Assert.That(() => _blog.CommentAsync(created.BlogPostID, "x", reader), Throws.TypeOf<BlogPostNotFoundException>());
            Assert.That(() => _blog.CommentsAsync(9, writer), Throws.TypeOf<BlogPostNotFoundException>());
        }
    }

    [Test]
    public async Task ACommentIsDeletedByItsWriterOrABlogWriter_NotByAnotherReader()
    {
        var created = await _blog.CreateAsync(Request("News"));
        await _blog.PublishAsync(created.BlogPostID, true);
        _currentUser.GetCurrentUserId().Returns(2);
        var mine = await _blog.CommentAsync(created.BlogPostID, "Mine", new BlogViewer(2, false));
        var comment = await _db.BlogComments.SingleAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => _blog.DeleteCommentAsync(mine.BlogCommentID, new BlogViewer(3, false)), Throws.TypeOf<BlogForbiddenException>());
            Assert.That(() => _blog.DeleteCommentAsync(mine.BlogCommentID, BlogViewer.Anonymous), Throws.TypeOf<BlogForbiddenException>());
            Assert.That(() => _blog.DeleteCommentAsync(99, new BlogViewer(2, false)), Throws.TypeOf<BlogCommentNotFoundException>());
        }

        await _blog.DeleteCommentAsync(comment.BlogCommentID, new BlogViewer(2, false));
        _currentUser.GetCurrentUserId().Returns(5);
        var another = await _blog.CommentAsync(created.BlogPostID, "Other", new BlogViewer(5, false));
        await _blog.DeleteCommentAsync(another.BlogCommentID, new BlogViewer(1, true));
        Assert.That(await _db.BlogComments.CountAsync(), Is.Zero);
    }

    [Test]
    public async Task ACommentIsLimited_ToTenInTenMinutes_PerUser()
    {
        var created = await _blog.CreateAsync(Request("News"));
        await _blog.PublishAsync(created.BlogPostID, true);
        var reader = new BlogViewer(2, false);
        _currentUser.GetCurrentUserId().Returns(2);
        // The comments are stamped with the system clock (the audit interceptor's), as the service reads it here
        var blog = new BlogService(_db, TimeProvider.System);
        for (var i = 0; i < BlogService.CommentsPerWindow; i++)
            await blog.CommentAsync(created.BlogPostID, $"c{i}", reader);

        Assert.That(() => blog.CommentAsync(created.BlogPostID, "one too many", reader), Throws.TypeOf<BlogRuleException>().With.Message.Contains("too fast"));

        await _db.BlogComments.ExecuteUpdateAsync(s => s.SetProperty(c => c.CreatedAt, DateTime.UtcNow - BlogService.CommentWindow - TimeSpan.FromMinutes(1)));
        Assert.That((await blog.CommentAsync(created.BlogPostID, "later", reader)).Body, Is.EqualTo("later"));
    }

    [Test]
    public async Task TheFeed_HoldsThePublishedPosts_NewestFirst_AsAbsoluteLinks()
    {
        var configuration = Substitute.For<IConfiguration>();
        configuration["BaseUrl"].Returns("https://grifball.example/");
        var blog = new BlogService(_db, _time, null, configuration);
        var older = await blog.CreateAsync(Request("Older", "Old text"));
        await blog.PublishAsync(older.BlogPostID, true);
        _time.Advance(TimeSpan.FromDays(1));
        var newer = await blog.CreateAsync(Request("Newer", "New text"));
        await blog.PublishAsync(newer.BlogPostID, true);
        await blog.CreateAsync(Request("Draft"));

        var feed = System.Xml.Linq.XDocument.Parse(await blog.FeedAsync());

        System.Xml.Linq.XNamespace atom = "http://www.w3.org/2005/Atom";
        var entries = feed.Root!.Elements(atom + "entry").ToList();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entries.Select(e => e.Element(atom + "title")!.Value), Is.EqualTo(NewerThenOlder));
            Assert.That(entries[0].Element(atom + "id")!.Value, Is.EqualTo($"https://grifball.example/blog/{newer.BlogPostID}"));
            Assert.That(entries[0].Element(atom + "summary")!.Value, Is.EqualTo("New text"));
            Assert.That(entries[0].Element(atom + "published")!.Value, Is.EqualTo("2026-12-02T12:00:00Z"));
            Assert.That(feed.Root.Element(atom + "link")!.Attribute("href")!.Value, Is.EqualTo("https://grifball.example/blog"));
        }
    }

    [Test]
    public async Task TheFeedOfNoPosts_IsEmpty()
    {
        var feed = System.Xml.Linq.XDocument.Parse(await _blog.FeedAsync());

        Assert.That(feed.Root!.Elements().Count(e => e.Name.LocalName == "entry"), Is.Zero);
    }

    [Test]
    public async Task APostsPreviewImage_IsItsFirstImage()
    {
        var uploaded = await _blog.UploadImageAsync(Png);
        var withImage = new SaveBlogPostRequest
        {
            Title = "With",
            Content = $$$"""{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"Hi"}]},{"type":"image","attrs":{"src":"{{{uploaded.Url}}}"}}]}""",
        };

        var created = await _blog.CreateAsync(withImage);
        var plain = await _blog.CreateAsync(Request("Plain"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(created.ImageUrl, Is.EqualTo(uploaded.Url));
            Assert.That(plain.ImageUrl, Is.Null);
        }
    }

    [Test]
    public async Task UnusedImages_AreRemovedAfterTheGrace_ButTheOnesAPostHoldsStay()
    {
        var held = await _blog.UploadImageAsync(Png);
        var orphan = await _blog.UploadImageAsync(Png);
        await _blog.CreateAsync(new SaveBlogPostRequest
        {
            Title = "Holds one",
            Content = $$$"""{"type":"doc","content":[{"type":"image","attrs":{"src":"{{{held.Url}}}"}}]}""",
        });

        var tooSoon = await _blog.RemoveUnusedImagesAsync(TimeSpan.FromDays(1));
        _time.Advance(TimeSpan.FromDays(2));
        var removed = await _blog.RemoveUnusedImagesAsync(TimeSpan.FromDays(1));
        var noneLeftToRemove = await _blog.RemoveUnusedImagesAsync(TimeSpan.FromDays(1));

        using (Assert.EnterMultipleScope())
        {
            Assert.That((tooSoon, removed, noneLeftToRemove), Is.EqualTo((0, 1, 0)));
            Assert.That(await _blog.GetImageAsync(held.BlogImageID), Is.Not.Null);
            Assert.That(await _blog.GetImageAsync(orphan.BlogImageID), Is.Null);
        }
    }

    [Test]
    public async Task UnusedImages_ASeasonsRulesHold_StayToo()
    {
        var season = Domain.League.Season.Seed(seasonName: "Test season");
        _db.Seasons.Add(season);
        await _db.SaveChangesAsync();
        var inRules = await _blog.UploadImageAsync(Png);
        var orphan = await _blog.UploadImageAsync(Png);
        _db.SeasonRules.Add(Domain.League.SeasonRules.Draft(season.SeasonID,
            $$$"""{"type":"doc","content":[{"type":"image","attrs":{"src":"{{{inRules.Url}}}"}}]}"""));
        await _db.SaveChangesAsync();
        _time.Advance(TimeSpan.FromDays(2));

        var removed = await _blog.RemoveUnusedImagesAsync(TimeSpan.FromDays(1));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(removed, Is.EqualTo(1));
            Assert.That(await _blog.GetImageAsync(inRules.BlogImageID), Is.Not.Null);
            Assert.That(await _blog.GetImageAsync(orphan.BlogImageID), Is.Null);
        }
    }

    [Test]
    public async Task AWriters_AndACommenters_NamesAreTheirPublicOnes_NeverTheLoginName()
    {
        var writer = Domain.Players.User.Register("login-writer", displayName: "Spence");
        var reader = Domain.Players.User.Register("login-reader", displayName: "Sarge");
        _db.Users.AddRange(writer, reader);
        await _db.SaveChangesAsync();
        _currentUser.GetCurrentUserId().Returns(writer.Id);
        var created = await _blog.CreateAsync(Request("News"));
        await _blog.PublishAsync(created.BlogPostID, true);
        _currentUser.GetCurrentUserId().Returns(reader.Id);
        await _blog.CommentAsync(created.BlogPostID, "Hello", new BlogViewer(reader.Id, false));

        var comments = await _blog.CommentsAsync(created.BlogPostID, BlogViewer.Anonymous);
        var feed = await _blog.FeedAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((comments[0].AuthorName, comments[0].AuthorUserID), Is.EqualTo(("Sarge", (int?)reader.Id)));
            Assert.That((await _blog.GetAsync(created.BlogPostID, false)).AuthorName, Is.EqualTo("Spence"));
            Assert.That(feed, Does.Contain("<name>Spence</name>").And.Not.Contain("login-writer"));
        }
    }
}
