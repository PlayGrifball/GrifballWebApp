using DiscordInterface.Generated;
using GrifballWebApp.Application.Discord;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Infrastructure.Discord;
using GrifballWebApp.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NetCord;
using NetCord.Rest;

namespace GrifballWebApp.Infrastructure.Trades;

/// <summary>Whom a trade's post waits for, and so the buttons under it.</summary>
/// <remarks>Kept in queued messages: add at the end.</remarks>
public enum TradeButtons
{
    /// <summary>The other captain: Accept, Decline.</summary>
    Answer,
    /// <summary>Staff: Approve, Reject.</summary>
    Decide,
    /// <summary>Nobody: it tells the captain who offered it what came of it.</summary>
    None,
}

/// <summary>
/// A trade's Discord messages, sent through the outbox in the trade's group: a post for the other captain, one for staff once
/// accepted, each post's end (its buttons gone, and what came of it) once it is dealt with, wherever that was, and what came of
/// it for the captain who offered it.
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

/// <summary>A post: its text, its buttons, and the one user (their Discord ID) it may mention; null: nobody.</summary>
public sealed record TradePostPayload(int TradeId, string Content, TradeButtons Buttons, int? ToUserId = null);

/// <summary>The end of a trade's post: its text then, and where the post is for a trade that is gone (else the trade knows).</summary>
public sealed record TradeClosePayload(int TradeId, string Content, ulong? ChannelId = null, ulong? MessageId = null);

/// <summary>Posts to the captains' and staff's trades channel; none set: nothing, as an offer isn't for a channel others read. On a retry, the post an earlier try made is kept.
/// One with buttons is kept on the trade, to be ended whenever that is; none is posted for a trade that has moved on already, or is gone.</summary>
public sealed class TradePostHandler(IDiscordRestClient discord, IOptions<DiscordOptions> options, ILogger<TradePostHandler> logger) : OutboxHandler<TradePostPayload>
{
    public override string Kind => TradeOutbox.Post;

    // A post that couldn't be sent doesn't keep the next one, for staff, from going
    public override bool DeadLetterSkipsGroup => false;

    protected override async Task<OutboxOutcome> HandleAsync(OutboxMessage message, TradePostPayload payload, GrifballContext context, CancellationToken ct)
    {
        _ = logger;
        var channel = options.Value.StaffTradesChannel;
        if (channel is 0)
            return OutboxOutcome.Done;
        var trade = await context.Trades.FirstOrDefaultAsync(t => t.TradeID == payload.TradeId, ct);
        var found = message.Attempts > 1 ? await discord.FindBotPostAsync(channel, x => x.Content == payload.Content, ct) : null;
        if (found is null && !StillWaits(trade, payload.Buttons))
            return OutboxOutcome.Done;
        var id = found?.Id ?? (await discord.SendMessageAsync(channel, new MessageProperties
        {
            Content = payload.Content,
            Components = payload.Buttons is TradeButtons.None ? null : [new ActionRowProperties(Buttons(payload))],
            // Only that one: a team's name or staff's notes may say @everyone
            AllowedMentions = AllowedMentionsProperties.None,
        }, cancellationToken: ct)).Id;
        if (payload.Buttons is not TradeButtons.None)
            trade?.PostedAs(channel, id);
        return OutboxOutcome.Done;
    }

    /// <summary>Whether the trade is still where a post with these buttons is for it; one without is always for what came of it.</summary>
    private static bool StillWaits(Trade? trade, TradeButtons buttons) => buttons switch
    {
        TradeButtons.Answer => trade?.Status is TradeStatus.Offered,
        TradeButtons.Decide => trade?.Status is TradeStatus.Accepted,
        _ => true,
    };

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
        var post = await context.Trades.AsNoTracking().Where(t => t.TradeID == payload.TradeId)
            .Select(t => new { t.DiscordChannelID, t.DiscordMessageID }).FirstOrDefaultAsync(ct);
        if ((post?.DiscordChannelID ?? payload.ChannelId) is not { } channel || (post?.DiscordMessageID ?? payload.MessageId) is not { } id)
            return OutboxOutcome.Done;
        try
        {
            await discord.ModifyMessageAsync(channel, id, x => x.WithContent(payload.Content).WithComponents([]).WithAllowedMentions(AllowedMentionsProperties.None), cancellationToken: ct);
        }
        catch (Exception ex) when (DiscordPosts.IsNotFound(ex))
        {
            // The post was deleted: nothing left to rewrite
        }
        return OutboxOutcome.Done;
    }
}
