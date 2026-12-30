using GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Domain.Blog;

/// <summary>
/// A post of the site's blog: a title and a rich text document (<see cref="RichTextContent"/>). It starts as a draft, which only
/// staff see, until it is published.
/// </summary>
[AggregateRoot]
public class BlogPost : AuditableEntity
{
    /// <summary>The longest a title can be (its column's length).</summary>
    public const int TitleMaxLength = 150;

    /// <summary>For EF. A post begins through <see cref="Draft"/>.</summary>
    private BlogPost() { }

    /// <summary>A new draft. Refuses (<see cref="BlogRuleException"/>) a title or content <see cref="Edit"/> would.</summary>
    public static BlogPost Draft(string? title, string? content)
    {
        var post = new BlogPost();
        post.Edit(title, content);
        return post;
    }

    public int BlogPostID { get; private set; }
    public string Title { get; private set; } = null!;
    /// <summary>The document, as <see cref="RichTextContent.Clean"/> writes it.</summary>
    public string Content { get; private set; } = null!;
    /// <summary>When it was first published (UTC); null while it is a draft.</summary>
    public DateTime? PublishedAt { get; private set; }

    /// <summary>The content as the rich text rules clean it, refused (<see cref="BlogRuleException"/>) in the blog's own words: it is a post.</summary>
    private static string CleanContent(string? content)
    {
        try
        {
            return RichTextContent.Clean(content);
        }
        catch (RichTextRuleException refused)
        {
            throw new BlogRuleException(refused.Reason switch
            {
                RichTextRefusal.Empty => "A post needs some text or an image.",
                RichTextRefusal.Unreadable => "The post's content couldn't be read.",
                RichTextRefusal.TooLong => "The post is too long.",
                _ => refused.Message,
            });
        }
    }

    /// <summary>
    /// Changes the title and the content, published or not. Refuses (<see cref="BlogRuleException"/>) a blank or too long
    /// title, and a content <see cref="RichTextContent.Clean"/> refuses.
    /// </summary>
    public void Edit(string? title, string? content)
    {
        var trimmed = title?.Trim();
        if (string.IsNullOrEmpty(trimmed))
            throw new BlogRuleException("A post needs a title.");
        if (trimmed.Length > TitleMaxLength)
            throw new BlogRuleException($"A title is {TitleMaxLength} characters at most.");
        var cleaned = CleanContent(content);
        Title = trimmed;
        Content = cleaned;
    }

    /// <summary>When it was announced on Discord (UTC); null before. A post is announced once, however often it is published.</summary>
    public DateTime? AnnouncedAt { get; private set; }

    /// <summary>Shows the post to everyone. A published one keeps its date.</summary>
    public void Publish(DateTime at) => PublishedAt ??= at;

    /// <summary>Takes note that the post is announced; false when it was already, or it is a draft.</summary>
    public bool Announce(DateTime at)
    {
        if (PublishedAt is null || AnnouncedAt is not null)
            return false;
        AnnouncedAt = at;
        return true;
    }

    /// <summary>Back to a draft.</summary>
    public void Unpublish() => PublishedAt = null;
}

/// <summary>A change to the blog its rules refuse; the message is written for the writer.</summary>
public class BlogRuleException(string message) : Exception(message);
