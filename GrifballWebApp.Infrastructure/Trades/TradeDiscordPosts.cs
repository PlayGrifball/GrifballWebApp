using System.Globalization;
using GrifballWebApp.Application;
using GrifballWebApp.Application.DomainEvents;
using GrifballWebApp.Application.Outbox;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Infrastructure.Teams;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Infrastructure.Trades;

/// <summary>
/// A trade's Discord messages, for its domain events: queued on <paramref name="outbox"/> before the change commits, so they are sent
/// once it has and never for one rolled back (as the draft's, <see cref="DraftDiscordPosts"/>). The other captain is told of an
/// offer and staff of an accepted one, each with its buttons, in the trades channel, and the captain who offered it of what comes
/// of it: each post mentions that captain alone. Once approved, the league is told in the draft channel, where its rosters' moves are. A season not announced yet posts nothing (#435).
/// </summary>
public sealed class TradeDiscordPosts(GrifballContext context, IOutbox outbox, UrlService urls, TimeProvider? time = null)
    : IBeforeCommitHandler<TradeOffered>, IBeforeCommitHandler<TradeChanged>, IBeforeCommitHandler<TradeRemoved>
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public async Task Handle(TradeOffered domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken)
    {
        var trade = domainEvent.Trade;
        if (!await IsPublic(trade.SeasonID, cancellationToken))
            return;
        var captain = trade.OtherTeam.TeamPlayers.FirstOrDefault(p => trade.OtherTeam.IsCaptainedBy(p.UserID));
        var to = captain is null ? trade.OtherTeam.TeamName : await DiscordMention.ForUser(context, captain.UserID, cancellationToken);
        await Post(trade, $"{await Terms(trade, cancellationToken)}\n{to}, do you accept it?", TradeButtons.Answer, to, cancellationToken);
    }

    public async Task Handle(TradeChanged domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken)
    {
        var trade = domainEvent.Trade;
        if (!await IsPublic(trade.SeasonID, cancellationToken))
            return;
        var terms = await Terms(trade, cancellationToken);
        await outbox.EnqueueAsync(TradeOutbox.Close, new TradeClosePayload(trade.TradeID, $"{terms}\n{Outcome(trade)}"), TradeOutbox.Group(trade.TradeID), cancellationToken);
        var offerer = await DiscordMention.ForUser(context, trade.OfferedByUserID, cancellationToken);
        if (trade.Status is TradeStatus.Accepted)
            await Post(trade, $"{terms}\n{offerer}, it is accepted. Both captains agree: a commissioner decides it.", TradeButtons.Decide, offerer, cancellationToken);
        // What they did themselves, or what no captain did, needs no word to them
        if (trade.Status is TradeStatus.Declined or TradeStatus.Approved or TradeStatus.Rejected)
            await Post(trade, $"{offerer}, your trade #{trade.TradeID}: {Outcome(trade)}", TradeButtons.None, offerer, cancellationToken);
        if (trade.Status is TradeStatus.Approved)
        {
            var player = await DiscordMention.ForUser(context, trade.PlayerUserID, cancellationToken);
            var other = await DiscordMention.ForUser(context, trade.OtherPlayerUserID, cancellationToken);
            await outbox.EnqueuePostAsync(trade.SeasonID,
                $"**Trade:** {player} moves from {Quiet(trade.Team)} to {Quiet(trade.OtherTeam)}, and {other} from {Quiet(trade.OtherTeam)} to {Quiet(trade.Team)}", cancellationToken);
        }
    }

    public async Task Handle(TradeRemoved domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken)
    {
        var trade = domainEvent.Trade;
        // One that ended has its post ended too
        if (trade.IsOpen && await IsPublic(trade.SeasonID, cancellationToken))
            await outbox.EnqueueAsync(TradeOutbox.Close, new TradeClosePayload(trade.TradeID, $"**Trade #{trade.TradeID}:** called off, as one of its teams is no more.",
                trade.DiscordChannelID, trade.DiscordMessageID), TradeOutbox.Group(trade.TradeID), cancellationToken);
    }

    /// <param name="to">Whom the post names (<see cref="DiscordMention.ForUser"/>): mentioned, and nobody else, when their Discord account is linked.</param>
    private Task Post(Trade trade, string content, TradeButtons buttons, string to, CancellationToken ct)
        => outbox.EnqueueAsync(TradeOutbox.Post, new TradePostPayload(trade.TradeID, content, buttons, Mentioned(to)), TradeOutbox.Group(trade.TradeID), ct);

    private static ulong? Mentioned(string to)
        => to.StartsWith("<@", StringComparison.Ordinal) && ulong.TryParse(to.AsSpan(2, to.Length - 3), CultureInfo.InvariantCulture, out var id) ? id : null;

    /// <summary>A team's name where the post may mention anyone it names (the draft channel's): one like "@everyone" mentions nobody.</summary>
    private static string Quiet(Team team) => team.TeamName.Replace("@", "@\u200b", StringComparison.Ordinal);

    /// <summary>What the trade is. The players are named, not mentioned: they hear of a trade once it is made.</summary>
    private async Task<string> Terms(Trade trade, CancellationToken ct)
    {
        var ids = new[] { trade.PlayerUserID, trade.OtherPlayerUserID };
        var names = await context.Users.Where(u => ids.Contains(u.Id)).Select(User.Named).ToDictionaryAsync(n => n.UserID, n => n.Name, ct);
        string Name(int userID) => names.GetValueOrDefault(userID) ?? "Unknown Spartan";
        return $"**[Trade #{trade.TradeID}](<{urls.SeasonTrades(trade.SeasonID)}>):** {trade.Team.TeamName} offers {Name(trade.PlayerUserID)} for {Name(trade.OtherPlayerUserID)} of {trade.OtherTeam.TeamName}";
    }

    private static string Outcome(Trade trade) => trade.Status switch
    {
        TradeStatus.Accepted => "Accepted by both captains.",
        TradeStatus.Declined => "Declined.",
        TradeStatus.Withdrawn => "Withdrawn.",
        TradeStatus.Approved => "Approved.",
        TradeStatus.CaptainChanged => "Closed: one of the teams has a new captain, so it needs a new offer.",
        _ => trade.StaffNotes is { } notes ? $"Rejected: {notes}" : "Rejected.",
    };

    private Task<bool> IsPublic(int seasonID, CancellationToken ct)
        => context.Seasons.Where(Season.PublicAsOf(_time.GetUtcNow().UtcDateTime)).AnyAsync(s => s.SeasonID == seasonID, ct);
}
