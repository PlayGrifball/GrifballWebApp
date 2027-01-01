using GrifballWebApp.Application.DomainEvents;
using GrifballWebApp.Domain.Archive;
using GrifballWebApp.Domain.LateLeague;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Infrastructure.Audit;

// The staff audit log's writers: a before-commit handler for each domain event the log keeps, by what it is about. Each hands
// its event's description (StaffActionDescriptions) to the StaffActionLog, which writes it when a staff member made the change.

/// <summary>The log's seasons: made, edited, announced, scheduled, their awards, champions, timeslots, captains' lock, copies and rules text.</summary>
public sealed class SeasonStaffActions(StaffActionLog log)
    : IBeforeCommitHandler<SeasonCreated>, IBeforeCommitHandler<SeasonEdited>, IBeforeCommitHandler<SeasonAnnounced>,
        IBeforeCommitHandler<SeasonScheduled>, IBeforeCommitHandler<SeasonAwardsChanged>, IBeforeCommitHandler<SeasonAwardsPublished>, IBeforeCommitHandler<AwardVotingChanged>, IBeforeCommitHandler<SeasonChampionsChanged>,
        IBeforeCommitHandler<SeasonTimeslotsChanged>, IBeforeCommitHandler<CaptainsLockChanged>, IBeforeCommitHandler<SeasonCopiedFrom>, IBeforeCommitHandler<SeasonRulesChanged>
{
    public Task Handle(SeasonCreated domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken) => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
    public Task Handle(SeasonEdited domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken) => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
    public Task Handle(SeasonAnnounced domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken) => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
    public Task Handle(SeasonScheduled domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken) => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
    public Task Handle(SeasonAwardsChanged domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken) => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
    public Task Handle(SeasonAwardsPublished domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken) => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
    public Task Handle(AwardVotingChanged domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken) => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
    public Task Handle(SeasonChampionsChanged domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken) => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
    public Task Handle(SeasonTimeslotsChanged domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken) => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
    public Task Handle(CaptainsLockChanged domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken) => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
    public Task Handle(SeasonCopiedFrom domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken) => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
    public Task Handle(SeasonRulesChanged domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken) => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
}

/// <summary>The log's season matches: made, scheduled, given teams, decided, reopened, their result changed, canceled, and their reschedules.</summary>
public sealed class MatchStaffActions(StaffActionLog log)
    : IBeforeCommitHandler<SeasonMatchCreated>, IBeforeCommitHandler<SeasonMatchCanceled>, IBeforeCommitHandler<SeasonMatchScheduled>,
        IBeforeCommitHandler<SeasonMatchTeamsChanged>, IBeforeCommitHandler<SeasonMatchDecided>, IBeforeCommitHandler<SeasonMatchReopened>,
        IBeforeCommitHandler<SeasonMatchResultChanged>, IBeforeCommitHandler<RescheduleChanged>
{
    public Task Handle(SeasonMatchCreated domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken) => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
    public Task Handle(SeasonMatchCanceled domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken) => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
    public Task Handle(SeasonMatchScheduled domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken) => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
    public Task Handle(SeasonMatchTeamsChanged domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken) => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
    public Task Handle(SeasonMatchDecided domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken) => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
    public Task Handle(SeasonMatchReopened domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken) => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
    public Task Handle(SeasonMatchResultChanged domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken) => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
    // Their own request is a player's; their decision (it is no longer pending) is staff's
    public Task Handle(RescheduleChanged domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken)
        => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken, actor => domainEvent.Reschedule.Status == RescheduleStatus.Pending && domainEvent.Reschedule.RequestedByUserID == actor);
}

/// <summary>The log's bid drafts: their rules, the teams' money and the players' values, bids by staff for a captain, bids taken away, the bidding ended or opened.</summary>
public sealed class BidDraftStaffActions(StaffActionLog log)
    : IBeforeCommitHandler<BidDraftRulesChanged>, IBeforeCommitHandler<PlayerValueChanged>, IBeforeCommitHandler<TeamMoneyChanged>, IBeforeCommitHandler<BidPlaced>,
        IBeforeCommitHandler<BidRemoved>, IBeforeCommitHandler<BiddingEndedChanged>
{
    public Task Handle(BidDraftRulesChanged domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken) => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
    public Task Handle(PlayerValueChanged domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken) => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
    public Task Handle(TeamMoneyChanged domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken) => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
    // A captain's own bid is a player's action, not a staff one
    public Task Handle(BidPlaced domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken)
        => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken, domainEvent.Team.IsCaptainedBy);
    public Task Handle(BidRemoved domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken) => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
    // Ended by a sale: whoever it was made for (a bid, a pause) didn't end it
    public Task Handle(BiddingEndedChanged domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken)
        => commit.OfType<PlayerDrafted>().Any(e => e.WinningBid is not null && e.Team.SeasonID == domainEvent.Draft.SeasonID)
            ? Task.CompletedTask
            : log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
}

/// <summary>The log's teams and the draft: formed, renamed, their captain and roster, players joining and leaving, disbanded, players drafted, undrafted and picks moved.</summary>
public sealed class TeamStaffActions(StaffActionLog log)
    : IBeforeCommitHandler<TeamFormed>, IBeforeCommitHandler<TeamRenamed>, IBeforeCommitHandler<TeamCaptainChanged>,
        IBeforeCommitHandler<TeamRosterChanged>, IBeforeCommitHandler<TeamDisbanded>, IBeforeCommitHandler<PlayerDrafted>,
        IBeforeCommitHandler<PlayerUndrafted>, IBeforeCommitHandler<PickMoved>, IBeforeCommitHandler<PlayerJoinedTeam>,
        IBeforeCommitHandler<PlayerLeftTeam>, IBeforeCommitHandler<TradeChanged>
{
    // Accepting, declining and withdrawing are a captain's; the decision is staff's
    public Task Handle(TradeChanged domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken)
        => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken, _ => domainEvent.Trade.Status is not (TradeStatus.Approved or TradeStatus.Rejected));
    public Task Handle(TeamFormed domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken) => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
    public Task Handle(TeamRenamed domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken) => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
    public Task Handle(TeamCaptainChanged domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken) => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
    public Task Handle(TeamRosterChanged domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken) => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
    public Task Handle(TeamDisbanded domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken) => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
    // A trade's four moves are one change, the trade, which has its own entry
    public Task Handle(PlayerJoinedTeam domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken)
        => domainEvent.How is RosterJoin.Traded ? Task.CompletedTask : log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
    public Task Handle(PlayerLeftTeam domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken)
        => domainEvent.Why is RosterLeave.Traded ? Task.CompletedTask : log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
    // A captain's own pick is a player's action, not a staff one; a player sold went to the highest bid, whoever it was sold for
    public Task Handle(PlayerDrafted domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken)
        => domainEvent.WinningBid is not null ? Task.CompletedTask : log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken, actor => domainEvent.CaptainUserID == actor);
    public Task Handle(PlayerUndrafted domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken)
        => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken, actor => domainEvent.CaptainUserID == actor);
    public Task Handle(PickMoved domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken)
        => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken, actor => domainEvent.FromCaptainUserID == actor || domainEvent.ToCaptainUserID == actor);
}

/// <summary>The log's signups: a signup staff added, corrected or withdrew for a player. A player's own, a copy's and a merge's write nothing.</summary>
public sealed class SignupStaffActions(StaffActionLog log)
    : IBeforeCommitHandler<PlayerSignedUp>, IBeforeCommitHandler<SignupChanged>, IBeforeCommitHandler<SignupWithdrawn>, IBeforeCommitHandler<SignupWithdrawalLifted>
{
    public Task Handle(PlayerSignedUp domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken)
        => domainEvent.ByStaff ? log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken) : Task.CompletedTask;
    public Task Handle(SignupChanged domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken)
        => domainEvent.ByStaff ? log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken) : Task.CompletedTask;
    public Task Handle(SignupWithdrawn domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken)
        => domainEvent.ByStaff ? log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken) : Task.CompletedTask;
    // Only staff lift one (a merge removes its rows without the event)
    public Task Handle(SignupWithdrawalLifted domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken)
        => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
}

/// <summary>The log's accounts: user merges, gamertag claims, stat flags, and a user changed by someone else.</summary>
public sealed class AccountStaffActions(StaffActionLog log)
    : IBeforeCommitHandler<UserMergeChanged>, IBeforeCommitHandler<GamertagClaimChanged>, IBeforeCommitHandler<StatFlagCleared>,
        IBeforeCommitHandler<StatFlagDismissed>, IBeforeCommitHandler<StatFlagReopened>, IBeforeCommitHandler<UserChanged>
{
    public Task Handle(UserMergeChanged domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken) => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
    // Their own claim is a player's; their decision on another's is staff's
    public Task Handle(GamertagClaimChanged domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken)
        => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken, actor => domainEvent.Claim.ClaimantUserID == actor);
    public Task Handle(StatFlagCleared domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken) => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
    public Task Handle(StatFlagDismissed domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken) => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
    public Task Handle(StatFlagReopened domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken) => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
    public Task Handle(UserChanged domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken) => log.RecordUserChange(commit, domainEvent, cancellationToken);
}

/// <summary>
/// The log's Late League: low priority, strikes and bans, rating adjustments, and staff's hand in matches (ended, canceled,
/// sides swapped) and the queue (players put in or taken off). A staff member queueing or leaving the queue themselves is a
/// player's action. The queue's own tick runs with no user, so its matches and spots write nothing.
/// </summary>
public sealed class LateLeagueStaffActions(StaffActionLog log)
    : IBeforeCommitHandler<LowPriorityChanged>, IBeforeCommitHandler<PlayerStruck>, IBeforeCommitHandler<PlayerBanLifted>,
        IBeforeCommitHandler<MmrAdjusted>, IBeforeCommitHandler<LateLeagueMatchDecided>, IBeforeCommitHandler<LateLeagueMatchCanceled>,
        IBeforeCommitHandler<LateLeaguePlayersSwapped>, IBeforeCommitHandler<PlayerQueued>, IBeforeCommitHandler<PlayerLeftQueue>
{
    public Task Handle(LowPriorityChanged domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken)
        // A game served and a merge are the game's own doing, not a staff edit
        => domainEvent.Kind is LowPriorityChangeKind.Served or LowPriorityChangeKind.Merged
            ? Task.CompletedTask
            : log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
    public Task Handle(PlayerStruck domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken) => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
    public Task Handle(PlayerBanLifted domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken) => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
    public Task Handle(MmrAdjusted domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken) => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
    public Task Handle(LateLeagueMatchDecided domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken) => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
    public Task Handle(LateLeagueMatchCanceled domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken) => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
    public Task Handle(LateLeaguePlayersSwapped domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken) => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken);
    public Task Handle(PlayerQueued domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken)
        => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken, actor => domainEvent.Spot.UserID == actor);
    public Task Handle(PlayerLeftQueue domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken)
        => log.Record(commit, StaffActionDescriptions.Of(domainEvent), cancellationToken, actor => domainEvent.Spot.UserID == actor);
}
