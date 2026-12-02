using System.Text.Json;
using DiscordInterface.Generated;
using GrifballWebApp.Application;
using GrifballWebApp.Application.Blog;
using GrifballWebApp.Application.Discord;
using GrifballWebApp.Domain.Blog;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Infrastructure.Blog;
using GrifballWebApp.Infrastructure.Outbox;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NetCord.Rest;
using NSubstitute;

namespace GrifballWebApp.Infrastructure.Test;

/// <summary>A published post's announcement: sent once to the blog channel with its title and address, nothing when no channel is set or
/// the post is a draft again, and a retry finds the message an earlier try sent.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class BlogOutboxHandlersTests : SqliteContextFixture
{
    private const ulong BlogChannel = 444UL;
    private const ulong BotId = 1UL;
    private static readonly DateTime QueuedAt = new(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);
    private const string Content = """{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"Hi"}]}]}""";

    private readonly IDiscordRestClient _discord = Substitute.For<IDiscordRestClient>();

    [SetUp]
    public void SetUp()
    {
        var me = Substitute.For<IDiscordCurrentUser>();
        me.Id.Returns(BotId);
        _discord.GetCurrentUserAsync(Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>()).Returns(me);
        _discord.GetMessagesAsync(Arg.Any<ulong>(), Arg.Any<PaginationProperties<ulong>>(), Arg.Any<RestRequestProperties>())
            .Returns(_ => AsyncEnumerable.Empty<IDiscordRestMessage>());
    }

    private BlogAnnouncementHandler Handler(ulong channel = BlogChannel)
        => new(_discord, Microsoft.Extensions.Options.Options.Create(new DiscordOptions { BlogChannel = channel }), new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["BaseUrl"] = "https://grifball.example/" }).Build());

    private static OutboxMessage Message(int blogPostID, int attempts = 1) => new()
    {
        Kind = BlogOutbox.Announce,
        Payload = JsonSerializer.Serialize(new BlogAnnouncePayload(blogPostID), OutboxJson.Options),
        Attempts = attempts,
        CreatedAt = QueuedAt,
    };

    private async Task<int> AddPost(bool published)
    {
        var post = BlogPost.Draft("Winter Cup recap", Content);
        if (published)
            post.Publish(QueuedAt);
        Context.BlogPosts.Add(post);
        await Context.SaveChangesAsync();
        return post.BlogPostID;
    }

    private static string Announcement(int id) => $"New on the blog: **Winter Cup recap**\nhttps://grifball.example/blog/{id}";

    [Test]
    public async Task APublishedPost_IsAnnouncedWithItsTitleAndAddress()
    {
        var id = await AddPost(published: true);

        var outcome = await Handler().HandleAsync(Message(id), Context, CancellationToken.None);

        Assert.That(outcome, Is.EqualTo(OutboxOutcome.Done));
        await _discord.Received(1).SendMessageAsync(BlogChannel, Arg.Is<MessageProperties>(m => m.Content == Announcement(id)),
            Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task WithNoChannelSet_OrADraftAgain_OrNoPost_NothingIsSent()
    {
        var published = await AddPost(published: true);
        var draft = await AddPost(published: false);

        await Handler(channel: 0).HandleAsync(Message(published), Context, CancellationToken.None);
        await Handler().HandleAsync(Message(draft), Context, CancellationToken.None);
        await Handler().HandleAsync(Message(999), Context, CancellationToken.None);

        await _discord.DidNotReceiveWithAnyArgs().SendMessageAsync(default, default!, default, default);
    }

    [Test]
    public async Task ARetry_WhoseEarlierTrySent_SendsNothingMore()
    {
        var id = await AddPost(published: true);
        BotPosted(Announcement(id), new DateTimeOffset(QueuedAt).AddSeconds(2));

        var outcome = await Handler().HandleAsync(Message(id, attempts: 2), Context, CancellationToken.None);

        Assert.That(outcome, Is.EqualTo(OutboxOutcome.Done));
        await _discord.DidNotReceiveWithAnyArgs().SendMessageAsync(default, default!, default, default);
    }

    [Test]
    public async Task ARetry_FindingNothingOfItsOwn_SendsIt()
    {
        var id = await AddPost(published: true);

        await Handler().HandleAsync(Message(id, attempts: 2), Context, CancellationToken.None);

        await _discord.Received(1).SendMessageAsync(BlogChannel, Arg.Any<MessageProperties>(), Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public void TheHandler_IsTheAnnounceKind_AndIsAddedAsAScopedHandler()
    {
        var services = new ServiceCollection().AddBlogOutboxHandlers();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Handler().Kind, Is.EqualTo(BlogOutbox.Announce));
            Assert.That(services.Any(d => d.ServiceType == typeof(IOutboxHandler) && d.ImplementationType == typeof(BlogAnnouncementHandler) && d.Lifetime == ServiceLifetime.Scoped), Is.True);
        }
    }

    private void BotPosted(string content, DateTimeOffset at)
    {
        var message = Substitute.For<IDiscordRestMessage>();
        message.Id.Returns(55UL);
        message.Author.Id.Returns(BotId);
        message.Content.Returns(content);
        message.CreatedAt.Returns(at);
        _discord.GetMessagesAsync(BlogChannel, Arg.Any<PaginationProperties<ulong>>(), Arg.Any<RestRequestProperties>())
            .Returns(_ => new[] { message }.ToAsyncEnumerable());
    }

    [Test]
    public async Task WithoutABaseUrl_ItCannotMakeTheAddress()
    {
        var id = await AddPost(published: true);
        var handler = new BlogAnnouncementHandler(_discord, Microsoft.Extensions.Options.Options.Create(new DiscordOptions { BlogChannel = BlogChannel }), new ConfigurationBuilder().Build());

        Assert.That(async () => await handler.HandleAsync(Message(id), Context, CancellationToken.None), Throws.TypeOf<InvalidOperationException>());
    }

    [Test]
    public async Task ARetry_FindingTheSameTextFromBeforeItWasQueued_SendsItAgain()
    {
        var id = await AddPost(published: true);
        // The same words, posted by an earlier announcement of a post of the same title: not this message's
        BotPosted(Announcement(id), new DateTimeOffset(QueuedAt).AddMinutes(-10));

        await Handler().HandleAsync(Message(id, attempts: 2), Context, CancellationToken.None);

        await _discord.Received(1).SendMessageAsync(BlogChannel, Arg.Any<MessageProperties>(), Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>());
    }
}
