using System.Text.RegularExpressions;
using System.Xml.Linq;
using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Extensions;
using GrifballWebApp.Application.Outbox;
using GrifballWebApp.Domain.Blog;
using GrifballWebApp.Domain.Shared;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.Blog;

/// <summary>
/// The blog: everyone reads the published posts and their comments; the blog's writers (the controller's role check) write
/// posts and see the drafts; signed-in readers comment.
/// </summary>
public partial class BlogService
{
    /// <summary>How many comments one user can make in <see cref="CommentWindow"/>.</summary>
    public const int CommentsPerWindow = 10;
    public static readonly TimeSpan CommentWindow = TimeSpan.FromMinutes(10);
    /// <summary>The posts the feed holds.</summary>
    public const int FeedLength = 20;

    private readonly IApplicationDbContext _context;
    private readonly TimeProvider _time;
    private readonly IOutbox? _outbox;
    private readonly IConfiguration? _configuration;

    public BlogService(IApplicationDbContext context, TimeProvider? time = null, IOutbox? outbox = null, IConfiguration? configuration = null)
    {
        _context = context;
        _time = time ?? TimeProvider.System;
        _outbox = outbox;
        _configuration = configuration;
    }

    /// <summary>The posts: the drafts first, newest first, when <paramref name="withDrafts"/>, then the published ones, last
    /// published first.</summary>
    public async Task<List<BlogPostSummaryDto>> ListAsync(bool withDrafts, CancellationToken ct = default)
    {
        var posts = await _context.BlogPosts.AsNoTracking()
            .Where(p => withDrafts || p.PublishedAt != null)
            .ToListAsync(ct);
        var names = await AuthorNamesAsync(posts.Select(p => p.CreatedByID), ct);
        return posts
            .OrderBy(p => p.PublishedAt is null ? 0 : 1)
            .ThenByDescending(p => p.PublishedAt ?? p.CreatedAt)
            .ThenByDescending(p => p.BlogPostID)
            .Select(p => Summary(p, names))
            .ToList();
    }

    /// <summary>A post; <see cref="BlogPostNotFoundException"/> when there is none, or it is a draft and not
    /// <paramref name="withDrafts"/>.</summary>
    public async Task<BlogPostDto> GetAsync(int blogPostID, bool withDrafts, CancellationToken ct = default)
    {
        var post = await _context.BlogPosts.AsNoTracking()
            .FirstOrDefaultAsync(p => p.BlogPostID == blogPostID && (withDrafts || p.PublishedAt != null), ct)
            ?? throw new BlogPostNotFoundException(blogPostID);
        return await ToDtoAsync(post, ct);
    }

    /// <summary>A new draft.</summary>
    public async Task<BlogPostDto> CreateAsync(SaveBlogPostRequest request, CancellationToken ct = default)
    {
        var post = BlogPost.Draft(request.Title, request.Content);
        _context.BlogPosts.Add(post);
        await _context.SaveChangesAsync(ct);
        return await ToDtoAsync(post, ct);
    }

    public async Task<BlogPostDto> EditAsync(int blogPostID, SaveBlogPostRequest request, CancellationToken ct = default)
    {
        var post = await FindAsync(blogPostID, ct);
        post.Edit(request.Title, request.Content);
        await _context.SaveChangesAsync(ct);
        return await ToDtoAsync(post, ct);
    }

    /// <summary>Publishes the post (announcing it on Discord the first time), or takes it back to a draft.</summary>
    public async Task<BlogPostDto> PublishAsync(int blogPostID, bool published, CancellationToken ct = default)
    {
        var post = await FindAsync(blogPostID, ct);
        var now = _time.GetUtcNow().UtcDateTime;
        if (!published)
            post.Unpublish();
        else
        {
            post.Publish(now);
            if (_outbox is not null && post.Announce(now))
                await _outbox.EnqueueAsync(BlogOutbox.Announce, new BlogAnnouncePayload(post.BlogPostID), $"blog:{post.BlogPostID}", ct);
        }

        await _context.SaveChangesAsync(ct);
        return await ToDtoAsync(post, ct);
    }

    public async Task DeleteAsync(int blogPostID, CancellationToken ct = default)
    {
        var post = await FindAsync(blogPostID, ct);
        _context.BlogPosts.Remove(post);
        await _context.SaveChangesAsync(ct);
    }

    public async Task<BlogImageDto> UploadImageAsync(byte[] content, CancellationToken ct = default)
    {
        var image = BlogImage.Upload(content, _time.GetUtcNow().UtcDateTime);
        _context.BlogImages.Add(image);
        await _context.SaveChangesAsync(ct);
        return new BlogImageDto { BlogImageID = image.BlogImageID, Url = RichTextContent.ImagePath + image.BlogImageID };
    }

    /// <summary>An image's bytes, or null when there is none.</summary>
    public Task<BlogImageContent?> GetImageAsync(Guid blogImageID, CancellationToken ct = default)
        => _context.BlogImages.Where(i => i.BlogImageID == blogImageID)
            .Select(i => new BlogImageContent(i.Content, i.ContentType))
            .FirstOrDefaultAsync(ct);

    /// <summary>
    /// Deletes the images no post or season's rules hold that were uploaded more than <paramref name="olderThan"/> ago (a writer's upload waits that
    /// long for the post that will hold it). Returns how many went.
    /// </summary>
    public async Task<int> RemoveUnusedImagesAsync(TimeSpan olderThan, CancellationToken ct = default)
    {
        var cutoff = _time.GetUtcNow().UtcDateTime - olderThan;
        var old = await _context.BlogImages.Where(i => i.UploadedAt < cutoff).Select(i => i.BlogImageID).ToListAsync(ct);
        if (old.Count == 0)
            return 0;

        // The images in a post, and in a season's rules (written in the same editor, with the same uploads)
        var used = (await _context.BlogPosts.Select(p => p.Content).Concat(_context.SeasonRules.Select(r => r.Content)).ToListAsync(ct))
            .SelectMany(content => ImageAddress().Matches(content).Select(m => Guid.Parse(m.Groups[1].Value)))
            .ToHashSet();
        var unused = old.Where(id => !used.Contains(id)).ToList();
        var removed = 0;
        foreach (var batch in unused.Chunk(500))
            removed += await _context.BlogImages.Where(i => batch.Contains(i.BlogImageID)).ExecuteDeleteAsync(ct);
        return removed;
    }

    [GeneratedRegex("/api/blog/images/([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})", RegexOptions.None, 1000)]
    private static partial Regex ImageAddress();

    /// <summary>A post's comments, oldest first; <see cref="BlogPostNotFoundException"/> for a post the viewer can't read.</summary>
    public async Task<List<BlogCommentDto>> CommentsAsync(int blogPostID, BlogViewer viewer, CancellationToken ct = default)
    {
        await RequireReadableAsync(blogPostID, viewer, ct);
        var comments = await _context.BlogComments.AsNoTracking().Where(c => c.BlogPostID == blogPostID)
            .OrderBy(c => c.CreatedAt).ThenBy(c => c.BlogCommentID).ToListAsync(ct);
        var names = await AuthorNamesAsync(comments.Select(c => c.CreatedByID), ct);
        return comments.Select(c => Comment(c, viewer, names)).ToList();
    }

    /// <summary>Adds the viewer's comment to a published post (or a draft, for a writer). A user can make
    /// <see cref="CommentsPerWindow"/> in <see cref="CommentWindow"/>.</summary>
    public async Task<BlogCommentDto> CommentAsync(int blogPostID, string? body, BlogViewer viewer, CancellationToken ct = default)
    {
        var userID = viewer.UserID ?? throw new BlogRuleException("Sign in to comment.");
        await RequireReadableAsync(blogPostID, viewer, ct);
        var comment = BlogComment.Write(blogPostID, body);
        var since = _time.GetUtcNow().UtcDateTime - CommentWindow;
        if (await _context.BlogComments.CountAsync(c => c.CreatedByID == userID && c.CreatedAt > since, ct) >= CommentsPerWindow)
            throw new BlogRuleException("You are commenting too fast: try again in a few minutes.");
        _context.BlogComments.Add(comment);
        await _context.SaveChangesAsync(ct);
        return Comment(comment, viewer, await AuthorNamesAsync([comment.CreatedByID], ct));
    }

    /// <summary>Deletes a comment: its writer's, or any if the viewer writes the blog.</summary>
    public async Task DeleteCommentAsync(int blogCommentID, BlogViewer viewer, CancellationToken ct = default)
    {
        var comment = await _context.BlogComments.FirstOrDefaultAsync(c => c.BlogCommentID == blogCommentID, ct)
            ?? throw new BlogCommentNotFoundException(blogCommentID);
        if (!CanDelete(comment, viewer))
            throw new BlogForbiddenException();
        _context.BlogComments.Remove(comment);
        await _context.SaveChangesAsync(ct);
    }

    /// <summary>The blog as an Atom feed of its latest published posts: their titles, links and the start of their text.</summary>
    public async Task<string> FeedAsync(CancellationToken ct = default)
    {
        // The site's home page (BaseUrl), for links that leave it; relative ones without it
        var urls = _configuration?["BaseUrl"] is { Length: > 0 } baseUrl ? new UrlService(baseUrl.TrimEnd('/')) : UrlService.Relative;
        var posts = (await _context.BlogPosts.AsNoTracking().Where(p => p.PublishedAt != null).ToListAsync(ct))
            .OrderByDescending(p => p.PublishedAt).ThenByDescending(p => p.BlogPostID).Take(FeedLength).ToList();
        var names = await AuthorNamesAsync(posts.Select(p => p.CreatedByID), ct);
        XNamespace atom = "http://www.w3.org/2005/Atom";
        var updated = posts.Count > 0 ? posts.Max(p => p.ModifiedAt) : _time.GetUtcNow().UtcDateTime;
        var feed = new XElement(atom + "feed",
            new XElement(atom + "title", "Grifball blog"),
            new XElement(atom + "id", urls.BlogHome()),
            new XElement(atom + "link", new XAttribute("rel", "alternate"), new XAttribute("href", urls.BlogHome())),
            new XElement(atom + "updated", Rfc3339(updated)),
            posts.Select(p => new XElement(atom + "entry",
                new XElement(atom + "title", p.Title),
                new XElement(atom + "id", urls.BlogPost(p.BlogPostID)),
                new XElement(atom + "link", new XAttribute("rel", "alternate"), new XAttribute("href", urls.BlogPost(p.BlogPostID))),
                new XElement(atom + "published", Rfc3339(p.PublishedAt!.Value)),
                new XElement(atom + "updated", Rfc3339(p.ModifiedAt)),
                AuthorName(p.CreatedByID, names) is { } author ? new XElement(atom + "author", new XElement(atom + "name", author)) : null,
                new XElement(atom + "summary", RichTextContent.Excerpt(p.Content, 400)))));
        return new XDocument(new XDeclaration("1.0", "utf-8", null), feed).ToString(SaveOptions.DisableFormatting);
    }

    private static string Rfc3339(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);

    private static bool CanDelete(BlogComment comment, BlogViewer viewer)
        => viewer.IsWriter || (viewer.UserID is int user && comment.CreatedByID == user);

    private async Task RequireReadableAsync(int blogPostID, BlogViewer viewer, CancellationToken ct)
    {
        if (!await _context.BlogPosts.AnyAsync(p => p.BlogPostID == blogPostID && (viewer.IsWriter || p.PublishedAt != null), ct))
            throw new BlogPostNotFoundException(blogPostID);
    }

    private async Task<BlogPost> FindAsync(int blogPostID, CancellationToken ct)
        => await _context.BlogPosts.FirstOrDefaultAsync(p => p.BlogPostID == blogPostID, ct)
            ?? throw new BlogPostNotFoundException(blogPostID);

    private async Task<BlogPostDto> ToDtoAsync(BlogPost post, CancellationToken ct)
    {
        var names = await AuthorNamesAsync([post.CreatedByID], ct);
        var summary = Summary(post, names);
        return new BlogPostDto
        {
            BlogPostID = summary.BlogPostID,
            Title = summary.Title,
            Excerpt = summary.Excerpt,
            ImageUrl = summary.ImageUrl,
            AuthorName = summary.AuthorName,
            PublishedAt = summary.PublishedAt,
            Content = post.Content,
        };
    }

    private static BlogPostSummaryDto Summary(BlogPost post, Dictionary<int, string> names) => new()
    {
        BlogPostID = post.BlogPostID,
        Title = post.Title,
        Excerpt = RichTextContent.Excerpt(post.Content),
        ImageUrl = RichTextContent.FirstImage(post.Content),
        AuthorName = AuthorName(post.CreatedByID, names),
        PublishedAt = post.PublishedAt,
    };

    private static BlogCommentDto Comment(BlogComment comment, BlogViewer viewer, Dictionary<int, string> names) => new()
    {
        BlogCommentID = comment.BlogCommentID,
        Body = comment.Body,
        AuthorName = AuthorName(comment.CreatedByID, names),
        AuthorUserID = comment.CreatedByID is int author && names.ContainsKey(author) ? author : null,
        CreatedAt = comment.CreatedAt,
        CanDelete = CanDelete(comment, viewer),
    };

    private static string? AuthorName(int? author, Dictionary<int, string> names)
        => author is int id ? names.GetValueOrDefault(id) : null;

    /// <summary>The writers' public names: never their login names, which are private.</summary>
    private async Task<Dictionary<int, string>> AuthorNamesAsync(IEnumerable<int?> authors, CancellationToken ct)
    {
        var ids = authors.OfType<int>().Distinct().ToList();
        if (ids.Count == 0)
            return [];
        var users = await _context.Users.AsNoTracking().Include(u => u.XboxUser).Include(u => u.DiscordUser)
            .Where(u => ids.Contains(u.Id)).ToListAsync(ct);
        return users
            .Select(u => (u.Id, Name: UserNames.Pick(u.XboxUser?.Gamertag, u.DiscordUser?.DiscordUsername, u.DisplayName, null)))
            .Where(u => !string.IsNullOrWhiteSpace(u.Name))
            .ToDictionary(u => u.Id, u => u.Name);
    }
}
