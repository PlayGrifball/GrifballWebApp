using System.Text.Json;
using DiscordInterface.Generated;
using GrifballWebApp.Application.Signups;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Infrastructure.Outbox;
using GrifballWebApp.Infrastructure.Signups;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NetCord.Rest;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace GrifballWebApp.Infrastructure.Test;

/// <summary>The private message that tells a player staff changed their signup: sent once to their Discord, nothing without one, and a
/// closed message box is no failure.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class SignupNoticeHandlerTests : SqliteContextFixture
{
    private const ulong DmChannel = 5555UL;
    private const ulong BotId = 1UL;
    private static readonly DateTime QueuedAt = new(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);

    private readonly IDiscordRestClient _discord = Substitute.For<IDiscordRestClient>();

    [SetUp]
    public void SetUp()
    {
        var channel = Substitute.For<IDiscordDMChannel>();
        channel.Id.Returns(DmChannel);
        _discord.GetDMChannelAsync(Arg.Any<ulong>(), Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>()).Returns(channel);
        var me = Substitute.For<IDiscordCurrentUser>();
        me.Id.Returns(BotId);
        _discord.GetCurrentUserAsync(Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>()).Returns(me);
        _discord.GetMessagesAsync(Arg.Any<ulong>(), Arg.Any<PaginationProperties<ulong>>(), Arg.Any<RestRequestProperties>())
            .Returns(_ => AsyncEnumerable.Empty<IDiscordRestMessage>());
    }

    private SignupNoticeHandler Handler() => new(_discord, NullLogger<SignupNoticeHandler>.Instance);

    private static OutboxMessage Message(int userID, string content, int attempts = 1) => new()
    {
        Kind = SignupNoticePayload.Kind,
        Payload = JsonSerializer.Serialize(new SignupNoticePayload(userID, content), OutboxJson.Options),
        Attempts = attempts,
        CreatedAt = QueuedAt,
    };

    private async Task<int> AddUser(bool withDiscord)
    {
        var user = User.Seed(userName: "chief", discordUser: withDiscord ? GrifballWebApp.Domain.Players.DiscordUser.FromDiscord(777, "chief#1") : null);
        Context.Users.Add(user);
        await Context.SaveChangesAsync();
        return user.Id;
    }

    [Test]
    public async Task ThePlayerIsSentTheMessage_AsAPrivateMessage()
    {
        var id = await AddUser(withDiscord: true);

        var outcome = await Handler().HandleAsync(Message(id, "A commissioner added you."), Context, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(outcome, Is.EqualTo(OutboxOutcome.Done));
            await _discord.Received(1).GetDMChannelAsync(777UL, Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>());
            await _discord.Received(1).SendMessageAsync(DmChannel, Arg.Is<MessageProperties>(m => m.Content == "A commissioner added you." && m.AllowedMentions != null), Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>());
        }
    }

    [Test]
    public async Task APlayerWithNoDiscordLinked_IsSentNothing()
    {
        var id = await AddUser(withDiscord: false);

        var outcome = await Handler().HandleAsync(Message(id, "Hello"), Context, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(outcome, Is.EqualTo(OutboxOutcome.Done));
            await _discord.DidNotReceiveWithAnyArgs().SendMessageAsync(default, default!, default, default);
        }
    }

    [Test]
    public async Task AClosedMessageBox_IsNotAFailure()
    {
        var id = await AddUser(withDiscord: true);
        _discord.SendMessageAsync(DmChannel, Arg.Any<MessageProperties>(), Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new RestException(System.Net.HttpStatusCode.Forbidden, "Forbidden", new RestError(50007, "Cannot send messages to this user", null)));

        var outcome = await Handler().HandleAsync(Message(id, "Hello"), Context, CancellationToken.None);

        Assert.That(outcome, Is.EqualTo(OutboxOutcome.Done));
    }

    [Test]
    public async Task ARetry_FindsTheMessageAnEarlierTrySent_AndDoesNotSendItAgain()
    {
        var id = await AddUser(withDiscord: true);
        var sent = Substitute.For<IDiscordRestMessage>();
        sent.Author.Id.Returns(BotId);
        sent.Content.Returns("Hello");
        sent.CreatedAt.Returns(new DateTimeOffset(QueuedAt, TimeSpan.Zero).AddSeconds(1));
        _discord.GetMessagesAsync(DmChannel, Arg.Any<PaginationProperties<ulong>>(), Arg.Any<RestRequestProperties>()).Returns(_ => new[] { sent }.ToAsyncEnumerable());

        var outcome = await Handler().HandleAsync(Message(id, "Hello", attempts: 2), Context, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(outcome, Is.EqualTo(OutboxOutcome.Done));
            await _discord.DidNotReceiveWithAnyArgs().SendMessageAsync(default, default!, default, default);
        }
    }

    [Test]
    public async Task ARetry_ThatFindsNothing_SendsTheMessage()
    {
        var id = await AddUser(withDiscord: true);

        var outcome = await Handler().HandleAsync(Message(id, "Hello", attempts: 2), Context, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(outcome, Is.EqualTo(OutboxOutcome.Done));
            await _discord.Received(1).SendMessageAsync(DmChannel, Arg.Is<MessageProperties>(m => m.Content == "Hello"), Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>());
        }
    }

    [Test]
    public void TheMessage_IsDroppedAfterADay_AndAFailureDoesNotHoldBackTheGroup()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(Handler().MaxAge, Is.EqualTo(TimeSpan.FromHours(24)));
            Assert.That(Handler().DeadLetterSkipsGroup, Is.False);
        }
    }

    [Test]
    public void TheHandlerIsRegistered_ForItsKind()
    {
        var services = new ServiceCollection().AddSignupOutboxHandlers();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Handler().Kind, Is.EqualTo(SignupNoticePayload.Kind));
            Assert.That(services.Any(d => d.ServiceType == typeof(IOutboxHandler) && d.ImplementationType == typeof(SignupNoticeHandler)), Is.True);
        }
    }
}
