using GrifballWebApp.Application.Blog;
using GrifballWebApp.Application.Identity;
using System.Security.Claims;
using GrifballWebApp.Domain.Blog;
using GrifballWebApp.Server.Mcp;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GrifballWebApp.Server.Blog;

/// <summary>The blog (#48). Everyone reads the published posts and their comments; its writers (the Writer role, commissioners and
/// sysadmins) write posts; signed-in readers comment.</summary>
[ApiController]
public class BlogController : ControllerBase
{
    private const string Writers = SiteRoles.BlogWriters;
    private const string Commenters = SiteRoles.Player + "," + SiteRoles.BlogWriters;

    private readonly BlogService _blog;

    public BlogController(BlogService blog)
    {
        _blog = blog;
    }

    private bool IsWriter => Writers.Split(',').Any(User.IsInRole);

    private BlogViewer Viewer => new(int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null, IsWriter);

    /// <summary>The published posts, newest first; the blog's writers get the drafts too, ahead of them.</summary>
    [AllowAnonymous]
    [HttpGet("blog/posts", Name = "GetBlogPosts")]
    [ProducesResponseType<List<BlogPostSummaryDto>>(StatusCodes.Status200OK)]
    public Task<List<BlogPostSummaryDto>> List(CancellationToken ct) => _blog.ListAsync(IsWriter, ct);

    /// <summary>A post. 404 when it doesn't exist, or is a draft and the caller doesn't write the blog.</summary>
    [AllowAnonymous]
    [HttpGet("blog/posts/{blogPostID:int}", Name = "GetBlogPost")]
    [ProducesResponseType<BlogPostDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public Task<BlogPostDto> Get([FromRoute] int blogPostID, CancellationToken ct) => _blog.GetAsync(blogPostID, IsWriter, ct);

    /// <summary>Saves a new post as a draft. The blog's writers only.</summary>
    [Authorize(Roles = Writers)]
    [AllowAccessToken]
    [HttpPost("blog/posts", Name = "CreateBlogPost")]
    [ProducesResponseType<BlogPostDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> Create([FromBody] SaveBlogPostRequest request, CancellationToken ct)
    {
        var post = await _blog.CreateAsync(request, ct);
        return CreatedAtRoute("GetBlogPost", new { blogPostID = post.BlogPostID }, post);
    }

    /// <summary>Changes a post's title and content. The blog's writers only.</summary>
    [Authorize(Roles = Writers)]
    [AllowAccessToken]
    [HttpPost("blog/posts/{blogPostID:int}", Name = "EditBlogPost")]
    [ProducesResponseType<BlogPostDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public Task<BlogPostDto> Edit([FromRoute] int blogPostID, [FromBody] SaveBlogPostRequest request, CancellationToken ct)
        => _blog.EditAsync(blogPostID, request, ct);

    /// <summary>Shows a draft to everyone. The blog's writers only.</summary>
    [Authorize(Roles = Writers)]
    [AllowAccessToken]
    [HttpPost("blog/posts/{blogPostID:int}/publish", Name = "PublishBlogPost")]
    [ProducesResponseType<BlogPostDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public Task<BlogPostDto> Publish([FromRoute] int blogPostID, CancellationToken ct) => _blog.PublishAsync(blogPostID, true, ct);

    /// <summary>Takes a post back to a draft. The blog's writers only.</summary>
    [Authorize(Roles = Writers)]
    [AllowAccessToken]
    [HttpPost("blog/posts/{blogPostID:int}/unpublish", Name = "UnpublishBlogPost")]
    [ProducesResponseType<BlogPostDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public Task<BlogPostDto> Unpublish([FromRoute] int blogPostID, CancellationToken ct) => _blog.PublishAsync(blogPostID, false, ct);

    /// <summary>Deletes a post. The blog's writers only.</summary>
    [Authorize(Roles = Writers)]
    [AllowAccessToken]
    [HttpPost("blog/posts/{blogPostID:int}/delete", Name = "DeleteBlogPost")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> Delete([FromRoute] int blogPostID, CancellationToken ct)
    {
        await _blog.DeleteAsync(blogPostID, ct);
        return NoContent();
    }

    /// <summary>Uploads an image for a post (PNG, JPEG, GIF or WebP, 5 MB at most). The blog's writers only.</summary>
    [Authorize(Roles = Writers)]
    [AllowAccessToken]
    [HttpPost("blog/images", Name = "UploadBlogImage")]
    // Room for the multipart form around the image; BlogImage refuses the image itself past its own limit
    [RequestSizeLimit(BlogImage.MaxBytes + 64 * 1024)]
    [ProducesResponseType<BlogImageDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> UploadImage(IFormFile image, CancellationToken ct)
    {
        using var content = new MemoryStream();
        await image.CopyToAsync(content, ct);
        var uploaded = await _blog.UploadImageAsync(content.ToArray(), ct);
        return CreatedAtRoute("GetBlogImage", new { blogImageID = uploaded.BlogImageID }, uploaded);
    }

    /// <summary>The blog's latest published posts as an Atom feed, for readers that follow it.</summary>
    [AllowAnonymous]
    [HttpGet("blog/feed.xml", Name = "GetBlogFeed")]
    [ProducesResponseType<string>(StatusCodes.Status200OK, "application/atom+xml")]
    public async Task<IActionResult> Feed(CancellationToken ct) => Content(await _blog.FeedAsync(ct), "application/atom+xml; charset=utf-8");

    /// <summary>A post's comments, oldest first. 404 for a post that doesn't exist or is a draft the caller can't read.</summary>
    [AllowAnonymous]
    [HttpGet("blog/posts/{blogPostID:int}/comments", Name = "GetBlogComments")]
    [ProducesResponseType<List<BlogCommentDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public Task<List<BlogCommentDto>> Comments([FromRoute] int blogPostID, CancellationToken ct) => _blog.CommentsAsync(blogPostID, Viewer, ct);

    /// <summary>Comments on a post, as the signed-in caller (ten in ten minutes at most).</summary>
    [Authorize(Roles = Commenters)]
    [HttpPost("blog/posts/{blogPostID:int}/comments", Name = "WriteBlogComment")]
    [ProducesResponseType<BlogCommentDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public Task<BlogCommentDto> Comment([FromRoute] int blogPostID, [FromBody] WriteBlogCommentRequest request, CancellationToken ct)
        => _blog.CommentAsync(blogPostID, request.Body, Viewer, ct);

    /// <summary>Deletes a comment: the caller's own, or any if they write the blog.</summary>
    [Authorize(Roles = Commenters)]
    [HttpPost("blog/comments/{blogCommentID:int}/delete", Name = "DeleteBlogComment")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> DeleteComment([FromRoute] int blogCommentID, CancellationToken ct)
    {
        await _blog.DeleteCommentAsync(blogCommentID, Viewer, ct);
        return NoContent();
    }

    /// <summary>An uploaded image. 404 when there is none.</summary>
    [AllowAnonymous]
    [HttpGet("blog/images/{blogImageID:guid}", Name = "GetBlogImage")]
    [ProducesResponseType<FileContentResult>(StatusCodes.Status200OK, "image/png", "image/jpeg", "image/gif", "image/webp")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> GetImage([FromRoute] Guid blogImageID, CancellationToken ct)
    {
        var image = await _blog.GetImageAsync(blogImageID, ct);
        if (image is null)
            return this.NotFoundProblem($"Blog image {blogImageID} does not exist");
        // An image never changes
        Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(image.Content, image.ContentType);
    }
}
