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
/// once it has and never for one rolled back (as the draft's, <see cref="DraftDiscordPosts"/>). An offer is seen only by the two
/// captains and staff: the other captain is asked in a private message, with Accept and Decline, and what comes of it is told
/// privately to the captains it concerns. The staff's trades channel has only an accepted trade, with Approve and Reject. No message
/// mentions anyone. Once approved, the league is told in the draft channel, where its rosters' moves are. A season not announced yet sends nothing (#435).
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
        if (trade.OtherTeam.TeamPlayers.FirstOrDefault(p => trade.OtherTeam.IsCaptainedBy(p.UserID)) is { } captain)
            await Post(trade, $"{await Terms(trade, cancellationToken)}\nDo you accept it?", TradeButtons.Answer, captain.UserID, cancellationToken);
    }

    public async Task Handle(TradeChanged domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken)
    {
        var trade = domainEvent.Trade;
        if (!await IsPublic(trade.SeasonID, cancellationToken))
            return;
        var terms = await Terms(trade, cancellationToken);
        var outcome = $"{terms}\n{Outcome(trade)}";
        await outbox.EnqueueAsync(TradeOutbox.Close, new TradeClosePayload(trade.TradeID, outcome), TradeOutbox.Group(trade.TradeID), cancellationToken);
        if (trade.Status is TradeStatus.Accepted)
            await Post(trade, $"{terms}\nBoth captains agree: a commissioner or sysadmin decides it.", TradeButtons.Decide, null, cancellationToken);
        foreach (var captain in Told(trade))
            await Post(trade, outcome, TradeButtons.None, captain, cancellationToken);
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

    /// <summary>
    /// The captains told what became of the trade, privately: the one who offered it, but of their own withdrawal, and the one who
    /// accepted it, once something else became of it. A captain's own answer needs no word to them.
    /// </summary>
    private static IEnumerable<int> Told(Trade trade)
    {
        if (trade.Status is not TradeStatus.Withdrawn)
            yield return trade.OfferedByUserID;
        if (trade.AnsweredByUserID is int answerer && trade.Status is not (TradeStatus.Accepted or TradeStatus.Declined))
            yield return answerer;
    }

    /// <param name="to">The captain whose private messages it is for; null: the staff's trades channel.</param>
    private Task Post(Trade trade, string content, TradeButtons buttons, int? to, CancellationToken ct)
        => outbox.EnqueueAsync(TradeOutbox.Post, new TradePostPayload(trade.TradeID, content, buttons, to), TradeOutbox.Group(trade.TradeID), ct);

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
        TradeStatus.Accepted => "Accepted by both captains: a commissioner decides it next.",
        TradeStatus.Declined => "Declined.",
        TradeStatus.Withdrawn => "Withdrawn.",
        TradeStatus.Approved => "Approved.",
        TradeStatus.CaptainChanged => "Closed: one of the teams has a new captain, so it needs a new offer.",
        _ => trade.StaffNotes is { } notes ? $"Rejected: {notes}" : "Rejected.",
    };

    private Task<bool> IsPublic(int seasonID, CancellationToken ct)
        => context.Seasons.Where(Season.PublicAsOf(_time.GetUtcNow().UtcDateTime)).AnyAsync(s => s.SeasonID == seasonID, ct);
}
