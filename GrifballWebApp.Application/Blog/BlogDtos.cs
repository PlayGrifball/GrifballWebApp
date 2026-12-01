namespace GrifballWebApp.Application.Blog;

/// <summary>A post in the blog's list.</summary>
public class BlogPostSummaryDto
{
    public int BlogPostID { get; set; }
    public string Title { get; set; } = null!;
    /// <summary>The start of its text.</summary>
    public string Excerpt { get; set; } = null!;
    /// <summary>Who wrote it, when they still have an account.</summary>
    public string? AuthorName { get; set; }
    /// <summary>Null for a draft, which only commissioners and sysadmins get.</summary>
    public DateTime? PublishedAt { get; set; }
}

/// <summary>A post with its content.</summary>
public class BlogPostDto : BlogPostSummaryDto
{
    /// <summary>The rich text, a JSON document: paragraphs and images, text marked bold, italic, a link, a size or a font.</summary>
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

public class BlogPostNotFoundException(int blogPostID) : Exception($"Blog post {blogPostID} does not exist");
