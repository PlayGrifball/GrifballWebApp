using DiscordInterface.Generated;
using GrifballWebApp.Application.Outbox;
using GrifballWebApp.Application.Queries;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Infrastructure.Discord;
using GrifballWebApp.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NetCord.Rest;
using System.Net;

namespace GrifballWebApp.Infrastructure.Teams;

/// <summary>
/// The private message to a captain who lost the lead on a player (<see cref="DraftOutbidHandler"/>), queued with the bid that beat
/// theirs, in a group of its own (a captain and a player) so it never waits for the draft channel's messages.
/// </summary>
public static class DraftOutbid
{
    public const string Kind = "draft.outbid";

    public static string Group(int seasonId, int userId, int captainUserId) => $"draft-outbid:{seasonId}:{userId}:{captainUserId}";

    /// <summary>
    /// A bid by <paramref name="teamID"/> beat <paramref name="previousTeamID"/>'s (none: a first bid, which beats no one): that captain is
    /// told. The team that made it may have been told before and led again: that captain has the earlier message set right.
    /// </summary>
    public static async Task EnqueueAsync(this IOutbox outbox, GrifballContext context, int seasonId, int userId, int? previousTeamID, int teamID, CancellationToken ct)
    {
        if (previousTeamID is int previous && previous != teamID && await CaptainOf(context, previous, ct) is int beaten)
            await outbox.EnqueueAsync(Kind, new DraftOutbidPayload(seasonId, userId, beaten), Group(seasonId, userId, beaten), ct);
        if (await CaptainOf(context, teamID, ct) is int leading && await context.SentResultAsync<DraftOutbidResult>(Group(seasonId, userId, leading), Kind, ct) is { Over: false })
            await outbox.EnqueueAsync(Kind, new DraftOutbidPayload(seasonId, userId, leading), Group(seasonId, userId, leading), ct);
    }

    /// <summary>The bidding on the player ended some other way (sold, the bid taken away): each captain already told has the last message set right.</summary>
    public static async Task EnqueueEndedAsync(this IOutbox outbox, GrifballContext context, int seasonId, int userId, CancellationToken ct)
    {
        var prefix = $"draft-outbid:{seasonId}:{userId}:";
        var told = await context.Outbox.AsNoTracking().Where(m => m.Kind == Kind && m.Status == OutboxStatus.Sent && m.GroupKey!.StartsWith(prefix))
            .Select(m => m.GroupKey!).Distinct().ToListAsync(ct);
        foreach (var group in told)
        {
            var captain = int.Parse(group[prefix.Length..], System.Globalization.CultureInfo.InvariantCulture);
            await outbox.EnqueueAsync(Kind, new DraftOutbidPayload(seasonId, userId, captain), group, ct);
        }
    }

    private static Task<int?> CaptainOf(GrifballContext context, int teamID, CancellationToken ct)
        => context.Teams.AsNoTracking().Where(t => t.TeamID == teamID).Select(t => t.Captain != null ? (int?)t.Captain.UserID : null).FirstOrDefaultAsync(ct);
}

/// <summary>Whom to tell of what became of the bidding on <paramref name="UserId"/>: <paramref name="CaptainUserId"/>, who was outbid.</summary>
public sealed record DraftOutbidPayload(int SeasonId, int UserId, int CaptainUserId);

/// <summary>The captain's last message about a player: <paramref name="Over"/>, it says how it ended and has no button.</summary>
public sealed record DraftOutbidResult(ulong ChannelId, ulong MessageId, bool Over);

/// <summary>
/// Tells a captain, in a private message, that their team lost the lead on a player: who leads, with what, when it is won, what they
/// have left, and the Bid button of the draft channel's message (it opens the same form). An edit alerts no one, so each time is a new
/// message and the earlier one for that player is deleted. Once the player is sold, the bid is taken away, or the captain leads again,
/// the last message is edited to say so and loses its button. Built as <c>SignupNoticeHandler</c> is: the user's Discord ID, a direct
/// message channel, and a closed message box is no failure. Nothing for a bid whose time is up, or a draft paused; a burst of bids on a player
/// sends only the newest message queued. The state is read as the database has it when this is sent.
/// </summary>
public sealed partial class DraftOutbidHandler(IDiscordRestClient discord, TimeProvider time, ILogger<DraftOutbidHandler> logger) : OutboxHandler<DraftOutbidPayload>
{
    public override string Kind => DraftOutbid.Kind;

    // Worth sending only while it is news
    public override TimeSpan MaxAge => TimeSpan.FromMinutes(10);

    public override bool DeadLetterSkipsGroup => false;

    private enum State { Nothing, Outbid, Ended }

    protected override async Task<OutboxOutcome> HandleAsync(OutboxMessage message, DraftOutbidPayload payload, GrifballContext context, CancellationToken ct)
    {
        if (message.GroupKey is not null && await context.Outbox.AnyAsync(m => m.GroupKey == message.GroupKey && m.Sequence > message.Sequence && m.SentAt == null, ct))
            return OutboxOutcome.Done;
        var discordUserID = await context.Users.AsNoTracking().Where(u => u.Id == payload.CaptainUserId).Select(u => u.DiscordUserID).FirstOrDefaultAsync(ct);
        if (discordUserID is not { } id)
            return OutboxOutcome.Done;
        var group = message.GroupKey ?? DraftOutbid.Group(payload.SeasonId, payload.UserId, payload.CaptainUserId);
        var last = GetResult<DraftOutbidResult>(message) ?? await context.SentResultAsync<DraftOutbidResult>(group, DraftOutbid.Kind, ct);
        var (state, text) = await ReadAsync(payload, context, ct);
        try
        {
            if (state is State.Outbid)
            {
                var channel = await discord.GetDMChannelAsync((ulong)id, null, ct);
                var properties = new MessageProperties().WithContent(text).WithAllowedMentions(AllowedMentionsProperties.None)
                    .WithComponents([new ActionRowProperties([new ButtonProperties(DiscordButtonContants.DraftBidWithParams(payload.SeasonId, payload.UserId), "Bid", NetCord.ButtonStyle.Primary)])]);
                var sent = await discord.SendMessageAsync(channel.Id, properties, cancellationToken: ct);
                SetResult(message, new DraftOutbidResult(channel.Id, sent.Id, false));
                // Its earlier message goes: an edit alerts no one, and two for one player would be one too many
                if (last is { Over: false })
                    await DeleteAsync(last, ct);
            }
            else if (state is State.Ended && last is { Over: false })
            {
                var properties = new MessageProperties().WithContent(text).WithAllowedMentions(AllowedMentionsProperties.None).WithComponents([]);
                try
                {
                    await discord.UpsertMessageAsync(last.ChannelId, last.MessageId, properties, null, ct);
                }
                catch (Exception ex) when (DiscordPosts.IsNotFound(ex))
                {
                    // Deleted by them: nothing to set right
                }
                SetResult(message, last with { Over = true });
            }
        }
        catch (RestException ex) when (ex.StatusCode == HttpStatusCode.Forbidden)
        {
            LogClosedMessages(logger, payload.CaptainUserId);
        }
        return OutboxOutcome.Done;
    }

    private async Task DeleteAsync(DraftOutbidResult earlier, CancellationToken ct)
    {
        try
        {
            await discord.DeleteMessageAsync(earlier.ChannelId, earlier.MessageId, cancellationToken: ct);
        }
        catch (Exception ex) when (DiscordPosts.IsNotFound(ex))
        {
            // Gone already
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // The news is sent: failing here would have it sent again
            LogNotDeleted(logger, ex, earlier.MessageId);
        }
    }

    private async Task<(State State, string Text)> ReadAsync(DraftOutbidPayload payload, GrifballContext context, CancellationToken ct)
    {
        var (seasonId, userId, captainId) = payload;
        var name = await context.Users.AsNoTracking().Where(u => u.Id == userId).Select(User.Named).Select(n => n.Name).FirstOrDefaultAsync(ct) ?? "A player";
        var sold = await context.Teams.Rosters().Where(p => p.Team.SeasonID == seasonId && p.UserID == userId)
            .Select(p => new { p.Team.TeamName, p.WinningBid }).FirstOrDefaultAsync(ct);
        if (sold is not null)
            return (State.Ended, $"{name} was {(sold.WinningBid is int price ? $"sold to {sold.TeamName} for {price}" : $"picked by {sold.TeamName}")}.");
        if (await context.ReadBidDraftBoardAsync(seasonId, ct) is not { } board)
            return (State.Nothing, "");
        var own = board.TeamOf(captainId);
        if (board.Draft.OpenBidOn(userId) is not { } bid || own is null)
            return (State.Ended, $"The bid on {name} was taken away.");
        if (bid.TeamID == own.TeamID)
            return (State.Ended, $"Your team leads on {name} again: {bid.HighestBid}.");
        // Paused, or its time is up: not news to send
        if (bid.EndsAt is not { } endsAt || endsAt <= time.GetUtcNow().UtcDateTime)
            return (State.Nothing, "");
        var leader = board.Teams.FirstOrDefault(t => t.TeamID == bid.TeamID)?.TeamName ?? "another team";
        var won = $"<t:{new DateTimeOffset(endsAt, TimeSpan.Zero).ToUnixTimeSeconds()}:R>";
        return (State.Outbid, $"You've been outbid on {name}: {bid.HighestBid} by {leader}. It is won {won} unless you bid {board.Draft.LowestBidOn(userId)} or more. "
            + $"You have {board.Draft.MoneyOf(own).Left} left.");
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not delete the earlier private message {MessageID} to an outbid captain: it stays beside the new one")]
    private static partial void LogNotDeleted(ILogger logger, Exception exception, ulong messageID);

    [LoggerMessage(Level = LogLevel.Information, Message = "Could not tell captain {UserID} on Discord that they were outbid: their private messages are closed")]
    private static partial void LogClosedMessages(ILogger logger, int userID);
}
