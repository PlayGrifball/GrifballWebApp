namespace GrifballWebApp.Application.Blog;

/// <summary>A post in the blog's list.</summary>
public class BlogPostSummaryDto
{
    public int BlogPostID { get; set; }
    public string Title { get; set; } = null!;
    /// <summary>The start of its text.</summary>
    public string Excerpt { get; set; } = null!;
    /// <summary>The address of its first image, which a link to the post shows as its preview; null when it has none.</summary>
    public string? ImageUrl { get; set; }
    /// <summary>Who wrote it, when they still have an account.</summary>
    public string? AuthorName { get; set; }
    /// <summary>Null for a draft, which only the blog's writers get.</summary>
    public DateTime? PublishedAt { get; set; }
}

/// <summary>A post with its content.</summary>
public class BlogPostDto : BlogPostSummaryDto
{
    /// <summary>The rich text, a JSON document: paragraphs, headings, lists, images, videos and cards of the site's pages, the text
    /// marked bold, italic, a link, a size or a font.</summary>
    public string Content { get; set; } = null!;
}

/// <summary>What a writer saves of a post.</summary>
public class SaveBlogPostRequest
{
    public string? Title { get; set; }
    /// <summary>The rich text, a JSON document as <see cref="BlogPostDto.Content"/>.</summary>
    public string? Content { get; set; }
}

/// <summary>An uploaded image.</summary>
public class BlogImageDto
{
    public Guid BlogImageID { get; set; }
    /// <summary>Where it is read from: what an image in a post's content points at.</summary>
    public string Url { get; set; } = null!;
}

/// <summary>An image's bytes, to answer a request with.</summary>
public record BlogImageContent(byte[] Content, string ContentType);

/// <summary>A comment on a post.</summary>
public class BlogCommentDto
{
    public int BlogCommentID { get; set; }
    public string Body { get; set; } = null!;
    /// <summary>The commenter's public name; null once they have no account.</summary>
    public string? AuthorName { get; set; }
    /// <summary>Their profile; null once they have no account.</summary>
    public int? AuthorUserID { get; set; }
    public DateTime CreatedAt { get; set; }
    /// <summary>Whether the caller may delete it: its writer, or one of the blog's writers.</summary>
    public bool CanDelete { get; set; }
}

/// <summary>What a reader writes of a comment.</summary>
public class WriteBlogCommentRequest
{
    public string? Body { get; set; }
}

/// <summary>Who is asking: the signed-in user, if any, and whether they write the blog.</summary>
public record BlogViewer(int? UserID, bool IsWriter)
{
    public static BlogViewer Anonymous { get; } = new(null, false);
}

/// <summary>The message of a post's announcement on Discord (<see cref="BlogOutbox.Announce"/>).</summary>
public record BlogAnnouncePayload(int BlogPostID);

/// <summary>The blog's Discord messages, sent through the outbox.</summary>
public static class BlogOutbox
{
    public const string Announce = "blog.announce";
}

public class BlogPostNotFoundException(int blogPostID) : Exception($"Blog post {blogPostID} does not exist");

public class BlogCommentNotFoundException(int blogCommentID) : Exception($"Blog comment {blogCommentID} does not exist");

/// <summary>Someone tried to delete another's comment.</summary>
public class BlogForbiddenException() : Exception("Only its writer or the blog's writers can delete a comment.");
