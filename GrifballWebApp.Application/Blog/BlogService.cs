using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Extensions;
using GrifballWebApp.Domain.Blog;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.Blog;

/// <summary>
/// The blog: everyone reads the published posts; commissioners and sysadmins (the controller's role check) write them and
/// see the drafts.
/// </summary>
public class BlogService
{
    private readonly IApplicationDbContext _context;
    private readonly TimeProvider _time;

    public BlogService(IApplicationDbContext context, TimeProvider? time = null)
    {
        _context = context;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>The posts: the drafts first, newest first, when <paramref name="withDrafts"/>, then the published ones, last
    /// published first.</summary>
    public async Task<List<BlogPostSummaryDto>> ListAsync(bool withDrafts, CancellationToken ct = default)
    {
        var posts = await _context.BlogPosts.AsNoTracking()
            .Where(p => withDrafts || p.PublishedAt != null)
            .ToListAsync(ct);
        var names = await AuthorNamesAsync(posts, ct);
        return posts
            .OrderBy(p => p.PublishedAt is null ? 0 : 1)
            .ThenByDescending(p => p.PublishedAt ?? p.CreatedAt)
            .ThenByDescending(p => p.BlogPostID)
            .Select(p => new BlogPostSummaryDto
            {
                BlogPostID = p.BlogPostID,
                Title = p.Title,
                Excerpt = BlogContent.Excerpt(p.Content),
                AuthorName = AuthorName(p, names),
                PublishedAt = p.PublishedAt,
            })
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

    public async Task<BlogPostDto> PublishAsync(int blogPostID, bool published, CancellationToken ct = default)
    {
        var post = await FindAsync(blogPostID, ct);
        if (published)
            post.Publish(_time.GetUtcNow().UtcDateTime);
        else
            post.Unpublish();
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
        return new BlogImageDto { BlogImageID = image.BlogImageID, Url = BlogContent.ImagePath + image.BlogImageID };
    }

    /// <summary>An image's bytes, or null when there is none.</summary>
    public Task<BlogImageContent?> GetImageAsync(Guid blogImageID, CancellationToken ct = default)
        => _context.BlogImages.Where(i => i.BlogImageID == blogImageID)
            .Select(i => new BlogImageContent(i.Content, i.ContentType))
            .FirstOrDefaultAsync(ct);

    private async Task<BlogPost> FindAsync(int blogPostID, CancellationToken ct)
        => await _context.BlogPosts.FirstOrDefaultAsync(p => p.BlogPostID == blogPostID, ct)
            ?? throw new BlogPostNotFoundException(blogPostID);

    private async Task<BlogPostDto> ToDtoAsync(BlogPost post, CancellationToken ct)
    {
        var names = await AuthorNamesAsync([post], ct);
        return new BlogPostDto
        {
            BlogPostID = post.BlogPostID,
            Title = post.Title,
            Excerpt = BlogContent.Excerpt(post.Content),
            AuthorName = AuthorName(post, names),
            PublishedAt = post.PublishedAt,
            Content = post.Content,
        };
    }

    private static string? AuthorName(BlogPost post, Dictionary<int, string> names)
        => post.CreatedByID is int author ? names.GetValueOrDefault(author) : null;

    /// <summary>The writers' public names: never their login names, which are private.</summary>
    private async Task<Dictionary<int, string>> AuthorNamesAsync(IReadOnlyCollection<BlogPost> posts, CancellationToken ct)
    {
        var ids = posts.Select(p => p.CreatedByID).OfType<int>().Distinct().ToList();
        if (ids.Count == 0)
            return [];
        var users = await _context.Users.AsNoTracking().Include(u => u.XboxUser).Include(u => u.DiscordUser)
            .Where(u => ids.Contains(u.Id)).ToListAsync(ct);
        return users
            .Select(u => (u.Id, Name: UserNames.Pick(u.XboxUser?.Gamertag, u.DiscordUser?.DiscordUsername, u.DisplayName, null)))
            .Where(u => !string.IsNullOrWhiteSpace(u.Name))
            .ToDictionary(u => u.Id, u => u.Name!);
    }
}
