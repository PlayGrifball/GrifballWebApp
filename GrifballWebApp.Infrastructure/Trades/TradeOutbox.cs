using DiscordInterface.Generated;
using GrifballWebApp.Application.Discord;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Infrastructure.Discord;
using GrifballWebApp.Infrastructure.Outbox;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NetCord;
using NetCord.Rest;

namespace GrifballWebApp.Infrastructure.Trades;

/// <summary>Whom a trade's post waits for, and so the buttons under it.</summary>
public enum TradeButtons
{
    /// <summary>The other captain: Accept, Decline.</summary>
    Answer,
    /// <summary>Staff: Approve, Reject.</summary>
    Decide,
}

/// <summary>
/// A trade's Discord messages, sent through the outbox in the trade's group: a post for the other captain, one for staff once
/// accepted, and each post's end (its buttons gone, and what came of it) once it is dealt with, wherever that was.
/// </summary>
public static class TradeOutbox
{
    public const string Post = "trade.post";
    public const string Close = "trade.close";

    public static string Group(int tradeId) => $"trade:{tradeId}";

    public static IServiceCollection AddTradeOutboxHandlers(this IServiceCollection services) => services
        .AddOutboxHandler<TradePostHandler>()
        .AddOutboxHandler<TradeCloseHandler>();
}

public sealed record TradePostPayload(int TradeId, string Content, TradeButtons Buttons);

public sealed record TradePostResult(ulong ChannelId, ulong MessageId);

public sealed record TradeClosePayload(int TradeId, string Content);

/// <summary>Posts to the trades channel (the reschedules' without one; neither: nothing). On a retry, the post an earlier try made is kept.</summary>
public sealed class TradePostHandler(IDiscordRestClient discord, IOptions<DiscordOptions> options) : OutboxHandler<TradePostPayload>
{
    public override string Kind => TradeOutbox.Post;

    // A post that couldn't be sent doesn't keep the next one, for staff, from going
    public override bool DeadLetterSkipsGroup => false;

    protected override async Task<OutboxOutcome> HandleAsync(OutboxMessage message, TradePostPayload payload, GrifballContext context, CancellationToken ct)
    {
        var channel = options.Value.TradesChannel is not 0 and var trades ? trades : options.Value.ReschedulesChannel;
        if (channel is 0)
            return OutboxOutcome.Done;
        var found = message.Attempts > 1 ? await discord.FindBotPostAsync(channel, x => x.Content == payload.Content, ct) : null;
        var id = found?.Id ?? (await discord.SendMessageAsync(channel, new MessageProperties
        {
            Content = payload.Content,
            Components = [new ActionRowProperties(Buttons(payload))],
        }, cancellationToken: ct)).Id;
        SetResult(message, new TradePostResult(channel, id));
        return OutboxOutcome.Done;
    }

    private static ButtonProperties[] Buttons(TradePostPayload payload)
    {
        ButtonProperties Button(string button, string label, ButtonStyle style) => new(DiscordButtonContants.TradeWithParams(button, payload.TradeId), label, style);
        return payload.Buttons is TradeButtons.Answer
            ? [Button(DiscordButtonContants.TradeAccept, "Accept", ButtonStyle.Success), Button(DiscordButtonContants.TradeDecline, "Decline", ButtonStyle.Danger)]
            : [Button(DiscordButtonContants.TradeApprove, "Approve", ButtonStyle.Success), Button(DiscordButtonContants.TradeReject, "Reject", ButtonStyle.Danger)];
    }
}

/// <summary>Rewrites the trade's latest post without its buttons; nothing when there is none, or it was deleted.</summary>
public sealed class TradeCloseHandler(IDiscordRestClient discord) : OutboxHandler<TradeClosePayload>
{
    public override string Kind => TradeOutbox.Close;

    public override bool DeadLetterSkipsGroup => false;

    protected override async Task<OutboxOutcome> HandleAsync(OutboxMessage message, TradeClosePayload payload, GrifballContext context, CancellationToken ct)
    {
        if (await context.SentResultAsync<TradePostResult>(TradeOutbox.Group(payload.TradeId), TradeOutbox.Post, ct) is not { } post)
            return OutboxOutcome.Done;
        try
        {
            await discord.ModifyMessageAsync(post.ChannelId, post.MessageId, x => x.WithContent(payload.Content).WithComponents([]), cancellationToken: ct);
        }
        catch (Exception ex) when (DiscordPosts.IsNotFound(ex))
        {
            // The post was deleted: nothing left to rewrite
        }
        return OutboxOutcome.Done;
    }
}
