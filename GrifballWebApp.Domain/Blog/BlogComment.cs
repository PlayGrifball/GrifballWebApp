using GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Domain.Blog;

/// <summary>A signed-in reader's comment on a published post: plain text, written by whoever made it (the audit columns), and
/// deleted with its post.</summary>
[AggregateRoot]
public class BlogComment : AuditableEntity
{
    /// <summary>The longest a comment can be (its column's length).</summary>
    public const int BodyMaxLength = 2000;

    /// <summary>For EF. A comment begins through <see cref="Write"/>.</summary>
    private BlogComment() { }

    /// <summary>A comment on the post <paramref name="blogPostID"/>; refuses (<see cref="BlogRuleException"/>) a blank or too long one.</summary>
    public static BlogComment Write(int blogPostID, string? body)
    {
        var trimmed = body?.Trim();
        if (string.IsNullOrEmpty(trimmed))
            throw new BlogRuleException("A comment can't be empty.");
        if (trimmed.Length > BodyMaxLength)
            throw new BlogRuleException($"A comment is {BodyMaxLength} characters at most.");
        return new() { BlogPostID = blogPostID, Body = trimmed };
    }

    public int BlogCommentID { get; private set; }
    public int BlogPostID { get; private set; }
    public string Body { get; private set; } = null!;
}
