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
/// offer and staff of an accepted one, each with its buttons, in the trades channel; once approved, the league is told in the
/// draft channel, where its rosters' moves are. A season not announced yet posts nothing (#435).
/// </summary>
public sealed class TradeDiscordPosts(GrifballContext context, IOutbox outbox, UrlService urls, TimeProvider? time = null)
    : IBeforeCommitHandler<TradeOffered>, IBeforeCommitHandler<TradeChanged>
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public async Task Handle(TradeOffered domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken)
    {
        var trade = domainEvent.Trade;
        if (!await IsPublic(trade.SeasonID, cancellationToken))
            return;
        var captain = trade.OtherTeam.TeamPlayers.FirstOrDefault(p => trade.OtherTeam.IsCaptainedBy(p.UserID));
        var to = captain is null ? trade.OtherTeam.TeamName : await DiscordMention.ForUser(context, captain.UserID, cancellationToken);
        await Post(trade, $"{await Terms(trade, cancellationToken)}\n{to}, do you accept it?", TradeButtons.Answer, cancellationToken);
    }

    public async Task Handle(TradeChanged domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken)
    {
        var trade = domainEvent.Trade;
        if (!await IsPublic(trade.SeasonID, cancellationToken))
            return;
        var terms = await Terms(trade, cancellationToken);
        await outbox.EnqueueAsync(TradeOutbox.Close, new TradeClosePayload(trade.TradeID, $"{terms}\n{Outcome(trade)}"), TradeOutbox.Group(trade.TradeID), cancellationToken);
        if (trade.Status is TradeStatus.Accepted)
            await Post(trade, $"{terms}\nBoth captains agree: a commissioner decides it.", TradeButtons.Decide, cancellationToken);
        if (trade.Status is TradeStatus.Approved)
        {
            var player = await DiscordMention.ForUser(context, trade.PlayerUserID, cancellationToken);
            var other = await DiscordMention.ForUser(context, trade.OtherPlayerUserID, cancellationToken);
            await outbox.EnqueuePostAsync(trade.SeasonID,
                $"**Trade:** {player} moves from {trade.Team.TeamName} to {trade.OtherTeam.TeamName}, and {other} from {trade.OtherTeam.TeamName} to {trade.Team.TeamName}", cancellationToken);
        }
    }

    private Task Post(Trade trade, string content, TradeButtons buttons, CancellationToken ct)
        => outbox.EnqueueAsync(TradeOutbox.Post, new TradePostPayload(trade.TradeID, content, buttons), TradeOutbox.Group(trade.TradeID), ct);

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
        _ => trade.StaffNotes is { } notes ? $"Rejected: {notes}" : "Rejected.",
    };

    private Task<bool> IsPublic(int seasonID, CancellationToken ct)
        => context.Seasons.Where(Season.PublicAsOf(_time.GetUtcNow().UtcDateTime)).AnyAsync(s => s.SeasonID == seasonID, ct);
}
