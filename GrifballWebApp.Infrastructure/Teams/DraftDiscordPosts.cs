using GrifballWebApp.Application.DomainEvents;
using GrifballWebApp.Application.Draft;
using GrifballWebApp.Application.Outbox;
using GrifballWebApp.Application.Queries;
using GrifballWebApp.Application.Teams;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Shared;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Infrastructure.Teams;

/// <summary>
/// The draft channel's messages, for the draft's domain events: queued on <paramref name="outbox"/> before the change
/// commits, so they are sent once it has and never for one rolled back, worded as <see cref="DraftOutbox"/> words them and
/// with the on-deck pick menus as the change left the draft. The channel is public, so a season not announced yet posts
/// nothing there: staff run its draft unseen (#435).
/// </summary>
public sealed class DraftDiscordPosts(GrifballContext context, IOutbox outbox, TeamService teams, TimeProvider? time = null, DraftHelperService? helper = null)
    : IBeforeCommitHandler<PlayerDrafted>, IBeforeCommitHandler<PlayerUndrafted>, IBeforeCommitHandler<PickMoved>, IBeforeCommitHandler<CaptainsLockChanged>,
        IBeforeCommitHandler<BidPlaced>, IBeforeCommitHandler<BidRemoved>, IBeforeCommitHandler<BiddingEndedChanged>, IBeforeCommitHandler<DraftBidsClosed>,
        IBeforeCommitHandler<PlayerSignedUp>
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public async Task Handle(PlayerDrafted domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken)
    {
        var seasonID = domainEvent.Team.SeasonID;
        if (await IsPublic(seasonID, cancellationToken))
            await outbox.EnqueuePlayerAddedAsync(context, teams, new AddPlayerToTeamRequestDto
            {
                SeasonID = seasonID,
                CaptainID = domainEvent.CaptainUserID ?? 0,
                PersonID = domainEvent.UserID,
            }, helper, cancellationToken, domainEvent.WinningBid, ended: EndsTheBidding(commit, seasonID));
        // Sold, placed or picked: their message (if a bid ever made one) says so
        if (await IsPublic(seasonID, cancellationToken) && await context.Seasons.AnyAsync(s => s.SeasonID == seasonID && s.DraftType == DraftType.Bid, cancellationToken))
        {
            await outbox.EnqueueBidAsync(seasonID, domainEvent.UserID, cancellationToken);
            // A captain told they were outbid on them has that message set right
            await outbox.EnqueueEndedAsync(context, seasonID, domainEvent.UserID, cancellationToken);
        }
    }

    /// <summary>The bidding ended, or opened again, in the same change, which says what comes next itself.</summary>
    private static bool EndsTheBidding(IReadOnlyList<IDomainEvent> commit, int seasonID)
        => commit.OfType<BiddingEndedChanged>().Any(e => e.Draft.SeasonID == seasonID);

    public async Task Handle(BidPlaced domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken)
    {
        if (!await IsPublic(domainEvent.Draft.SeasonID, cancellationToken))
            return;
        await outbox.EnqueueBidAsync(domainEvent.Draft.SeasonID, domainEvent.UserID, cancellationToken);
        // The captain whose team lost the lead is told in private, and one told earlier who leads again has it set right
        await outbox.EnqueueAsync(context, domainEvent.Draft.SeasonID, domainEvent.UserID, domainEvent.PreviousTeamID, domainEvent.Team.TeamID, cancellationToken);
    }

    public async Task Handle(BidRemoved domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken)
    {
        if (!await IsPublic(domainEvent.Draft.SeasonID, cancellationToken))
            return;
        await outbox.EnqueueBidAsync(domainEvent.Draft.SeasonID, domainEvent.UserID, cancellationToken);
        await outbox.EnqueueEndedAsync(context, domainEvent.Draft.SeasonID, domainEvent.UserID, cancellationToken);
    }

    /// <summary>The draft is over while it ran: the channel is told, and each captain told of a bid beaten has the message set right (their bids went with <see cref="BidRemoved"/>).</summary>
    public async Task Handle(DraftBidsClosed domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken)
    {
        if (await IsPublic(domainEvent.Draft.SeasonID, cancellationToken))
            await outbox.EnqueuePostAsync(domainEvent.Draft.SeasonID, "The draft is over, so the bidding has ended and the open bids were taken away", cancellationToken);
    }

    /// <summary>Someone signed up while the captains pick the players left over: who is on deck, with a menu that has them. Once for a change that signs up several.</summary>
    public async Task Handle(PlayerSignedUp domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken)
    {
        var seasonID = domainEvent.Signup.SeasonID;
        if (commit.OfType<PlayerSignedUp>().FirstOrDefault(e => e.Signup.SeasonID == seasonID) is { } first && !ReferenceEquals(first, domainEvent))
            return;
        // Most signups are of a season whose draft isn't on: one read
        if (!await context.Seasons.AnyAsync(s => s.SeasonID == seasonID && s.DraftType == DraftType.Bid && s.CaptainsLocked, cancellationToken)
            || !await IsPublic(seasonID, cancellationToken)
            || await context.ReadBidDraftBoardAsync(seasonID, cancellationToken) is not { Stage: BidDraftStage.PickingTheRest } board
            // One who signed up once the draft was over isn't in it: nothing new to pick from
            || !commit.OfType<PlayerSignedUp>().Any(e => e.Signup.SeasonID == seasonID && board.SignedUp.Contains(e.Signup.UserID))
            || await RosterRules.DraftIsOverAsync(context, seasonID, _time.GetUtcNow().UtcDateTime, cancellationToken))
            return;
        await outbox.EnqueueOnDeckAsync(context, teams, seasonID, helper, cancellationToken);
    }

    public async Task Handle(BiddingEndedChanged domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken)
    {
        if (await IsPublic(domainEvent.Draft.SeasonID, cancellationToken))
            await outbox.EnqueueBiddingEndedAsync(context, teams, domainEvent.Draft, helper, cancellationToken);
    }

    public async Task Handle(PlayerUndrafted domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken)
    {
        var seasonID = domainEvent.Team.SeasonID;
        if (await IsPublic(seasonID, cancellationToken))
            await outbox.EnqueuePlayerRemovedAsync(context, teams, new RemovePlayerFromTeamRequestDto
            {
                SeasonID = seasonID,
                CaptainID = domainEvent.CaptainUserID ?? 0,
                PersonID = domainEvent.UserID,
            }, helper, cancellationToken, ended: EndsTheBidding(commit, seasonID));
    }

    public async Task Handle(PickMoved domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken)
    {
        var seasonID = domainEvent.From.SeasonID;
        if (await IsPublic(seasonID, cancellationToken))
            await outbox.EnqueuePlayerMovedAsync(context, teams, new MovePlayerToTeamRequestDto
            {
                SeasonID = seasonID,
                PreviousCaptainID = domainEvent.FromCaptainUserID ?? 0,
                NewCaptainID = domainEvent.ToCaptainUserID ?? 0,
                PersonID = domainEvent.UserID,
                RoundNumber = domainEvent.Round,
            }, helper, cancellationToken, ended: EndsTheBidding(commit, seasonID));
    }

    public async Task Handle(CaptainsLockChanged domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken)
    {
        var season = domainEvent.Season;
        // Locking or unlocking changes nothing once the draft is over for good (a game reported, a roster changed, a season from the archive): no word of a pause, no one on deck
        if (await RosterRules.DraftEndAsync(context, season.SeasonID, _time.GetUtcNow().UtcDateTime, cancellationToken) is DraftEnd.ForGood or DraftEnd.Archive)
            return;
        if (await IsPublic(season.SeasonID, cancellationToken))
            await outbox.EnqueueLockChangedAsync(context, teams, season.SeasonID, season.CaptainsLocked, helper, cancellationToken, EndsTheBidding(commit, season.SeasonID));
    }

    private Task<bool> IsPublic(int seasonId, CancellationToken ct)
        => context.Seasons.Where(Season.PublicAsOf(_time.GetUtcNow().UtcDateTime)).AnyAsync(s => s.SeasonID == seasonId, ct);
}
