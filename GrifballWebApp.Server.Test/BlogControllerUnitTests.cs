using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Application.Blog;
using GrifballWebApp.Domain.Blog;
using GrifballWebApp.Server.Blog;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Server.Test;

/// <summary>Who reads drafts, who writes, and what the blog's actions answer.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class BlogControllerUnitTests : SqliteGrifballContextFixture
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private BlogController Controller(params string[] roles) => new BlogController(new BlogService(Db)).WithUser("1", roles: roles);

    private static SaveBlogPostRequest Request(string title) => new()
    {
        Title = title,
        Content = """{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"Hi"}]}]}""",
    };

    [TestCase(nameof(BlogController.Create))]
    [TestCase(nameof(BlogController.Edit))]
    [TestCase(nameof(BlogController.Publish))]
    [TestCase(nameof(BlogController.Unpublish))]
    [TestCase(nameof(BlogController.Delete))]
    [TestCase(nameof(BlogController.UploadImage))]
    public void Writing_IsForCommissionersAndSysadmins(string action)
        => Assert.That(ControllerTestHelpers.ActionAuthorize(typeof(BlogController), action)?.Roles, Is.EqualTo("Writer,Commissioner,Sysadmin"));

    [TestCase(nameof(BlogController.List))]
    [TestCase(nameof(BlogController.Get))]
    [TestCase(nameof(BlogController.GetImage))]
    public void Reading_IsForEveryone(string action)
        => Assert.That(ControllerTestHelpers.ActionAllowsAnonymous(typeof(BlogController), action), Is.True);

    [TestCase("Commissioner", 1)]
    [TestCase("Sysadmin", 1)]
    [TestCase("Writer", 1)]
    [TestCase("Player", 0)]
    public async Task List_GivesDraftsToWritersAlone(string role, int drafts)
    {
        await Controller("Commissioner").Create(Request("Draft"), CancellationToken.None);

        var posts = await Controller(role).List(CancellationToken.None);

        Assert.That(posts, Has.Count.EqualTo(drafts));
    }

    [Test]
    public async Task APost_IsCreated_Edited_Published_Unpublished_AndDeleted()
    {
        var controller = Controller("Commissioner");

        var created = (CreatedAtRouteResult)await controller.Create(Request("News"), CancellationToken.None);
        var id = ((BlogPostDto)created.Value!).BlogPostID;
        await controller.Edit(id, Request("Changed"), CancellationToken.None);
        var published = await controller.Publish(id, CancellationToken.None);
        var read = await Controller().Get(id, CancellationToken.None);
        var unpublished = await controller.Unpublish(id, CancellationToken.None);
        var deleted = await controller.Delete(id, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(created.RouteName, Is.EqualTo("GetBlogPost"));
            Assert.That(published.PublishedAt, Is.Not.Null);
            Assert.That(read.Title, Is.EqualTo("Changed"));
            Assert.That(unpublished.PublishedAt, Is.Null);
            Assert.That(ControllerTestHelpers.StatusOf(deleted), Is.EqualTo(StatusCodes.Status204NoContent));
        }
    }

    [Test]
    public async Task AnImage_IsUploaded_AndAnsweredToBeKeptForGood()
    {
        var controller = Controller("Sysadmin");
        using var stream = new MemoryStream(Png);

        var created = (CreatedAtRouteResult)await controller.UploadImage(new FormFile(stream, 0, Png.Length, "image", "a.png"), CancellationToken.None);
        var id = ((BlogImageDto)created.Value!).BlogImageID;
        Assert.That(id, Is.Not.EqualTo(Guid.Empty));
        var image = (FileContentResult)await controller.GetImage(id, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(image.ContentType, Is.EqualTo("image/png"));
            Assert.That(image.FileContents, Is.EqualTo(Png));
            Assert.That(controller.Response.Headers.CacheControl.ToString(), Does.Contain("immutable"));
            Assert.That(controller.Response.Headers.XContentTypeOptions.ToString(), Is.EqualTo("nosniff"));
        }
    }

    [Test]
    public async Task GetImage_RepliesNotFound_ForNone()
    {
        var result = await Controller().GetImage(Guid.Empty, CancellationToken.None);

        result.AssertProblem(StatusCodes.Status404NotFound, $"Blog image {Guid.Empty} does not exist");
    }

    [Test]
    public void TheRefusals_AreProblemsForTheCaller()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(GlobalExceptionHandler.Expected(new BlogRuleException("A post needs a title."))?.Status, Is.EqualTo(StatusCodes.Status400BadRequest));
            Assert.That(GlobalExceptionHandler.Expected(new RichTextRuleException("A document needs some text or an image."))?.Status, Is.EqualTo(StatusCodes.Status400BadRequest));
            Assert.That(GlobalExceptionHandler.Expected(new BlogPostNotFoundException(3))?.Status, Is.EqualTo(StatusCodes.Status404NotFound));
        }
    }

    [Test]
    public async Task Comments_AreWrittenListedAndDeleted_ByTheirWriterOrABlogWriter()
    {
        var staff = Controller("Commissioner");
        var created = (CreatedAtRouteResult)await staff.Create(Request("News"), CancellationToken.None);
        var id = ((BlogPostDto)created.Value!).BlogPostID;
        await staff.Publish(id, CancellationToken.None);
        var reader = new BlogController(new BlogService(Db)).WithUser("2", roles: "Player");

        var comment = await reader.Comment(id, new WriteBlogCommentRequest { Body = "Nice" }, CancellationToken.None);
        // The audit interceptor, which this test's database has none of, stamps who wrote it
        await Db.BlogComments.ExecuteUpdateAsync(s => s.SetProperty(c => c.CreatedByID, 2));
        var seenByReader = await reader.Comments(id, CancellationToken.None);
        var seenByAnonymous = await new BlogController(new BlogService(Db)).WithAnonymousUser().Comments(id, CancellationToken.None);
        var bystander = new BlogController(new BlogService(Db)).WithUser("3", roles: "Player");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(seenByReader.Single().CanDelete, Is.True, "their own");
            Assert.That(seenByAnonymous.Single().CanDelete, Is.False);
            Assert.That(async () => await bystander.DeleteComment(comment.BlogCommentID, CancellationToken.None), Throws.TypeOf<BlogForbiddenException>());
        }

        var removed = await staff.DeleteComment(comment.BlogCommentID, CancellationToken.None);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(ControllerTestHelpers.StatusOf(removed), Is.EqualTo(StatusCodes.Status204NoContent));
            Assert.That(await staff.Comments(id, CancellationToken.None), Is.Empty);
        }
    }

    [Test]
    public void Comments_AreForSignedInReaders_AndTheRefusalsAreProblems()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(ControllerTestHelpers.ActionAuthorize(typeof(BlogController), nameof(BlogController.Comment))?.Roles, Is.EqualTo("Player,Writer,Commissioner,Sysadmin"));
            Assert.That(ControllerTestHelpers.ActionAuthorize(typeof(BlogController), nameof(BlogController.DeleteComment))?.Roles, Is.EqualTo("Player,Writer,Commissioner,Sysadmin"));
            Assert.That(ControllerTestHelpers.ActionAllowsAnonymous(typeof(BlogController), nameof(BlogController.Comments)), Is.True);
            Assert.That(GlobalExceptionHandler.Expected(new BlogCommentNotFoundException(3))?.Status, Is.EqualTo(StatusCodes.Status404NotFound));
            Assert.That(GlobalExceptionHandler.Expected(new BlogForbiddenException())?.Status, Is.EqualTo(StatusCodes.Status403Forbidden));
        }
    }

    [Test]
    public async Task TheFeed_IsAtom_ForEveryone()
    {
        var staff = Controller("Commissioner");
        var created = (CreatedAtRouteResult)await staff.Create(Request("News & views"), CancellationToken.None);
        await staff.Publish(((BlogPostDto)created.Value!).BlogPostID, CancellationToken.None);

        var feed = (ContentResult)await new BlogController(new BlogService(Db)).WithAnonymousUser().Feed(CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ControllerTestHelpers.ActionAllowsAnonymous(typeof(BlogController), nameof(BlogController.Feed)), Is.True);
            Assert.That(feed.ContentType, Does.StartWith("application/atom+xml"));
            Assert.That(feed.Content, Does.Contain("<title>News &amp; views</title>"));
        }
    }
}
