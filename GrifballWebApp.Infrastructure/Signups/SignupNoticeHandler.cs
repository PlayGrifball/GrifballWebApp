using DiscordInterface.Generated;
using GrifballWebApp.Application.Signups;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NetCord.Rest;
using System.Net;

namespace GrifballWebApp.Infrastructure.Signups;

public static class SignupOutboxExtensions
{
    public static IServiceCollection AddSignupOutboxHandlers(this IServiceCollection services)
        => services.AddOutboxHandler<SignupNoticeHandler>();
}

/// <summary>
/// Sends a player the private Discord message that staff changed their signup (<see cref="SignupNoticePayload"/>, queued with the change). Nothing for a
/// player with no Discord linked by now, and a player whose private messages are closed is no failure: the change stands, and it is logged. A retry
/// finds the message an earlier try sent.
/// </summary>
public sealed partial class SignupNoticeHandler(IDiscordRestClient discord, ILogger<SignupNoticeHandler> logger) : OutboxHandler<SignupNoticePayload>
{
    public override string Kind => SignupNoticePayload.Kind;

    // The change is the news: a message that can't be sent for a day is not worth sending
    public override TimeSpan MaxAge => TimeSpan.FromHours(24);

    public override bool DeadLetterSkipsGroup => false;

    protected override async Task<OutboxOutcome> HandleAsync(OutboxMessage message, SignupNoticePayload payload, GrifballContext context, CancellationToken ct)
    {
        var discordUserID = await context.Users.AsNoTracking().Where(u => u.Id == payload.UserID).Select(u => u.DiscordUserID).FirstOrDefaultAsync(ct);
        if (discordUserID is not { } id)
            return OutboxOutcome.Done;
        try
        {
            var channel = await discord.GetDMChannelAsync((ulong)id, null, ct);
            // A retry finds the message an earlier try sent
            if (message.Attempts > 1)
            {
                var since = new DateTimeOffset(message.CreatedAt, TimeSpan.Zero).AddSeconds(-5);
                if (await discord.FindBotPostAsync(channel.Id, x => x.Content == payload.Content && x.CreatedAt >= since, ct, count: 10) is not null)
                    return OutboxOutcome.Done;
            }
            await discord.SendMessageAsync(channel.Id, new MessageProperties().WithContent(payload.Content).WithAllowedMentions(AllowedMentionsProperties.None), cancellationToken: ct);
        }
        catch (RestException ex) when (ex.StatusCode == HttpStatusCode.Forbidden)
        {
            LogClosedMessages(logger, payload.UserID);
        }
        return OutboxOutcome.Done;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Could not tell user {UserID} on Discord that staff changed their signup: their private messages are closed")]
    private static partial void LogClosedMessages(ILogger logger, int userID);
}
