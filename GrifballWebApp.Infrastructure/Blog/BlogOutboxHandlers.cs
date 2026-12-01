using DiscordInterface.Generated;
using GrifballWebApp.Application;
using GrifballWebApp.Application.Blog;
using GrifballWebApp.Application.Discord;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Infrastructure.Discord;
using GrifballWebApp.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NetCord.Rest;

namespace GrifballWebApp.Infrastructure.Blog;

public static class BlogOutboxExtensions
{
    public static IServiceCollection AddBlogOutboxHandlers(this IServiceCollection services)
        => services.AddOutboxHandler<BlogAnnouncementHandler>();
}

/// <summary>
/// Announces a published post in the blog channel (<see cref="DiscordOptions.BlogChannel"/>; none set, nothing sent): its title
/// and its address, which Discord shows as the post's own preview (its title, text and first image). A post taken back to a draft
/// meanwhile is not announced.
/// </summary>
public sealed class BlogAnnouncementHandler(IDiscordRestClient discord, IOptions<DiscordOptions> options, IConfiguration configuration) : OutboxHandler<BlogAnnouncePayload>
{
    public override string Kind => BlogOutbox.Announce;

    protected override async Task<OutboxOutcome> HandleAsync(OutboxMessage message, BlogAnnouncePayload payload, GrifballContext context, CancellationToken ct)
    {
        var channel = options.Value.BlogChannel;
        if (channel is 0)
            return OutboxOutcome.Done;
        var post = await context.BlogPosts.AsNoTracking().Where(p => p.BlogPostID == payload.BlogPostID && p.PublishedAt != null)
            .Select(p => new { p.Title }).FirstOrDefaultAsync(ct);
        if (post is null)
            return OutboxOutcome.Done;

        // The site's home page, which the handler reads when it sends (a host with no Discord never needs it)
        var urls = new UrlService((configuration["BaseUrl"] ?? throw new InvalidOperationException("Missing BaseUrl from configuration")).TrimEnd('/'));
        var content = $"New on the blog: **{post.Title}**\n{urls.BlogPost(payload.BlogPostID)}";
        // A retry finds the message an earlier try sent
        if (message.Attempts > 1)
        {
            var since = new DateTimeOffset(message.CreatedAt, TimeSpan.Zero).AddSeconds(-5);
            if (await discord.FindBotPostAsync(channel, x => x.Content == content && x.CreatedAt >= since, ct, count: 20) is not null)
                return OutboxOutcome.Done;
        }

        await discord.SendMessageAsync(channel, new MessageProperties().WithContent(content), cancellationToken: ct);
        return OutboxOutcome.Done;
    }
}
