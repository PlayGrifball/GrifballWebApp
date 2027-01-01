using GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Domain.League;

// The League context's domain events (IDomainEvent): what happened to a season, its teams, matches, signups, reschedules,
// VODs and stats. Each carries the aggregate it happened to, read once the change is saved (a new one's key is set then).

/// <summary>A season began: an organizer's (<see cref="Season.Organized"/>) or the archive's (<see cref="Season.Imported"/>).</summary>
public sealed record SeasonCreated(Season Season) : IDomainEvent;

/// <summary>What the season is changed: its name, league, game, division, format, or the archive source it is kept as.</summary>
public sealed record SeasonEdited(Season Season) : IDomainEvent;

/// <summary>The season's dates changed (<see cref="Season.Schedule"/>, <see cref="Season.ScheduleArchived"/>).</summary>
public sealed record SeasonScheduled(Season Season) : IDomainEvent;

/// <summary>When the season is public changed (<see cref="Season.Announce"/>).</summary>
public sealed record SeasonAnnounced(Season Season) : IDomainEvent;

/// <summary>The season's timeslots changed.</summary>
public sealed record SeasonTimeslotsChanged(Season Season) : IDomainEvent;

/// <summary>The season's captains were locked (the draft is on) or unlocked.</summary>
public sealed record CaptainsLockChanged(Season Season) : IDomainEvent;

/// <summary>Another season's signups or teams were copied to this one, in place of its own.</summary>
public sealed record SeasonCopiedFrom(Season Season) : IDomainEvent;

/// <summary>The season's champions' titles changed: recorded, taken away, or moved by a user merge.</summary>
public sealed record SeasonChampionsChanged(Season Season) : IDomainEvent;

/// <summary>The season's awards changed: recorded from the archive, given, changed, arranged or removed by staff, taken back to a
/// draft, removed with a team, or moved by a user merge. <paramref name="UserIDs"/> are the players whose awards it touched, when it
/// says (their profiles show them).</summary>
public sealed record SeasonAwardsChanged(Season Season, IReadOnlyCollection<int>? UserIDs = null) : IDomainEvent;

/// <summary>Staff published awards of the season (<see cref="Season.PublishAwards"/>): they show on its page and their winners'
/// profiles now. <paramref name="Names"/> are the awards, <paramref name="UserIDs"/> their players.</summary>
public sealed record SeasonAwardsPublished(Season Season, IReadOnlyCollection<string> Names, IReadOnlyCollection<int> UserIDs) : IDomainEvent;

/// <summary>A team began: a captain's of the draft, the archive's, or a copy of another season's.</summary>
public sealed record TeamFormed(Team Team) : IDomainEvent;

/// <summary>The team is about to go (<see cref="Team.Disband"/>): removed by the draft or the import, with its roster.</summary>
public sealed record TeamDisbanded(Team Team, IReadOnlyCollection<int> UserIDs) : IDomainEvent;

/// <summary>The team was renamed.</summary>
public sealed record TeamRenamed(Team Team) : IDomainEvent;

/// <summary>The team's captain changed, or their place among the season's captains.</summary>
public sealed record TeamCaptainChanged(Team Team) : IDomainEvent;

/// <summary>
/// The team's roster changed for <paramref name="UserIDs"/> outside the draft: a player put on it (the import's roster) or
/// taken off it, or a merge. The draft's own moves are <see cref="PlayerDrafted"/>, <see cref="PlayerUndrafted"/> and
/// <see cref="PickMoved"/>, and those after it <see cref="PlayerJoinedTeam"/> and <see cref="PlayerLeftTeam"/>.
/// </summary>
public sealed record TeamRosterChanged(Team Team, IReadOnlyCollection<int> UserIDs) : IDomainEvent;

/// <summary>The draft picked <paramref name="UserID"/> for the team, in <paramref name="Round"/>, its captain's pick; in a bid draft,
/// for <paramref name="WinningBid"/>.</summary>
public sealed record PlayerDrafted(Team Team, int UserID, int Round, int? CaptainUserID, int? WinningBid = null) : IDomainEvent;

/// <summary>Staff changed a bid draft's rules, or a user merge moved a player of it.</summary>
public sealed record BidDraftRulesChanged(BidDraft Draft) : IDomainEvent;

/// <summary>Staff set what a player of a bid draft is worth (null: no value now).</summary>
public sealed record PlayerValueChanged(BidDraft Draft, int UserID, int? Value) : IDomainEvent;

/// <summary>Staff set a team's money in a bid draft, or said it was checked (null: the season's amount).</summary>
public sealed record TeamMoneyChanged(BidDraft Draft, Team Team, int? Money) : IDomainEvent;

/// <summary>The team has the highest bid on <paramref name="UserID"/> now, made by <paramref name="ByUserID"/> (its captain, or staff for them).</summary>
public sealed record BidPlaced(BidDraft Draft, Team Team, int UserID, int Amount, int? ByUserID, int? PreviousTeamID = null) : IDomainEvent;

/// <summary>The highest bid on <paramref name="UserID"/> was taken away, by staff or with its team.</summary>
public sealed record BidRemoved(BidDraft Draft, int UserID) : IDomainEvent;

/// <summary>A bid draft's bidding ended, or opened again, by itself or by staff (<see cref="BidDraft.BiddingEnded"/>).</summary>
public sealed record BiddingEndedChanged(BidDraft Draft) : IDomainEvent;

/// <summary>A player joined the team after the draft (<see cref="Team.Join"/>, <see cref="Team.JoinSince"/>): traded to it, or
/// added by staff. <paramref name="Since"/>: the earlier time (UTC) staff say they joined; null: as it was recorded.</summary>
public sealed record PlayerJoinedTeam(Team Team, int UserID, RosterJoin How, DateTime? Since = null) : IDomainEvent;

/// <summary>A player left the team after the draft (<see cref="Team.Leave"/>, <see cref="Team.LeaveOn"/>); it is in the team's
/// history now. <paramref name="On"/>: the earlier time (UTC) staff say they left; null: as it was recorded.</summary>
public sealed record PlayerLeftTeam(Team Team, int UserID, RosterLeave Why, DateTime? On = null) : IDomainEvent;

/// <summary>The draft took <paramref name="UserID"/>'s pick off the team: back in the player pool.</summary>
public sealed record PlayerUndrafted(Team Team, int UserID, int? CaptainUserID) : IDomainEvent;

/// <summary>
/// The draft moved <paramref name="UserID"/>'s pick to <paramref name="Round"/>: within its team (<paramref name="From"/> is
/// <paramref name="To"/>), or traded to another team of the season.
/// </summary>
public sealed record PickMoved(Team From, Team To, int UserID, int Round, int? FromCaptainUserID, int? ToCaptainUserID) : IDomainEvent;

/// <summary>The team's own timeslots changed, or were cleared (its roster's again).</summary>
public sealed record TeamTimeslotsChanged(Team Team) : IDomainEvent;

/// <summary>What the archive records of the team changed: its record, its placing, its draft.</summary>
public sealed record TeamArchiveRecorded(Team Team) : IDomainEvent;

/// <summary>A match of the season began: scheduled between two teams, placed in a bracket, or imported.</summary>
public sealed record SeasonMatchCreated(SeasonMatch Match) : IDomainEvent;

/// <summary>The match is about to go (<see cref="SeasonMatch.Cancel"/>): removed with its bracket, or by the import.</summary>
public sealed record SeasonMatchCanceled(SeasonMatch Match) : IDomainEvent;

/// <summary>The match was moved to another time, or back to unscheduled.</summary>
public sealed record SeasonMatchScheduled(SeasonMatch Match) : IDomainEvent;

/// <summary>
/// Who plays the match changed: a team or a BYE placed on a side, or a side emptied. <paramref name="ReplacedTeamID"/>: the
/// team that was on the side (its page no longer shows the match).
/// </summary>
public sealed record SeasonMatchTeamsChanged(SeasonMatch Match, int? ReplacedTeamID = null) : IDomainEvent;

/// <summary>The match was decided (or decided again, by an import): by its games, a forfeit, or a BYE.</summary>
public sealed record SeasonMatchDecided(SeasonMatch Match, SeasonMatchDecision DecidedBy) : IDomainEvent;

/// <summary>The match's result was taken back: undecided again.</summary>
public sealed record SeasonMatchReopened(SeasonMatch Match) : IDomainEvent;

/// <summary>The match's score or result changed without deciding it: games scored, a side emptied, a BYE placed.</summary>
public sealed record SeasonMatchResultChanged(SeasonMatch Match) : IDomainEvent;

/// <summary>The games of the series changed: one reported, renumbered or taken out, or all of them cleared.</summary>
public sealed record SeriesGamesChanged(SeasonMatch Match) : IDomainEvent;

/// <summary>A player signed up for a season, or a signup was copied to another season. <paramref name="ByStaff"/>: staff added it for the player.</summary>
public sealed record PlayerSignedUp(SeasonSignup Signup, bool ByStaff = false) : IDomainEvent;

/// <summary>A player changed their signup, or a merge moved it to the account kept. <paramref name="ByStaff"/>: staff corrected it.</summary>
public sealed record SignupChanged(SeasonSignup Signup, bool ByStaff = false) : IDomainEvent;

/// <summary>The signup is about to go (<see cref="SeasonSignup.Withdraw"/>): the player withdrew, or a merge or a copy replaced it, or (<paramref name="ByStaff"/>) staff withdrew it. <paramref name="CannotSignUpAgain"/>: staff chose that the player can't sign up again this season.</summary>
public sealed record SignupWithdrawn(SeasonSignup Signup, bool ByStaff = false, bool CannotSignUpAgain = false, string? Reason = null) : IDomainEvent;

/// <summary>Staff withdrew a player's signup and chose that they can't sign up again this season (<see cref="SignupWithdrawal"/>).</summary>
public sealed record SignupWithdrawalRecorded(SignupWithdrawal Withdrawal) : IDomainEvent;

/// <summary>The player can sign up for the season again: staff added them back, or allowed it without adding a signup.</summary>
public sealed record SignupWithdrawalLifted(SignupWithdrawal Withdrawal) : IDomainEvent;

/// <summary>A reschedule of a match was asked for.</summary>
public sealed record RescheduleRequested(MatchReschedule Reschedule) : IDomainEvent;

/// <summary>A reschedule request was approved or denied, closed because the match was decided, or given its thread.</summary>
public sealed record RescheduleChanged(MatchReschedule Reschedule) : IDomainEvent;

/// <summary>A captain offered a trade.</summary>
public sealed record TradeOffered(Trade Trade) : IDomainEvent;

/// <summary>A trade was accepted, declined, withdrawn, approved, rejected, or closed as a captain changed (<see cref="Trade.Status"/> says which).</summary>
public sealed record TradeChanged(Trade Trade) : IDomainEvent;

/// <summary>The trade is about to go (<see cref="Trade.Remove"/>): one of its teams does, taken apart by the draft or replaced by another season's.</summary>
public sealed record TradeRemoved(Trade Trade) : IDomainEvent;

/// <summary>A VOD was found, refreshed, or matched to a season and its match (or dismissed).</summary>
public sealed record VodChanged(Vod Vod) : IDomainEvent;

/// <summary>A player's season stats from a stats sheet were recorded or restated, or lost their team.</summary>
public sealed record PlayerSeasonStatsChanged(PlayerSeasonStat Stat) : IDomainEvent;

/// <summary>The season's scheduling rules changed.</summary>
public sealed record SchedulingRulesChanged(SeasonSchedulingRules Rules) : IDomainEvent;

/// <summary>A schedule was proposed for a season's matches, or applied to them.</summary>
public sealed record ScheduleRecommendationChanged(ScheduleRecommendation Recommendation) : IDomainEvent;

/// <summary>The draft is over (a game was reported, or a roster changed) while bids were open or the bidding ran: it ended for good and the open bids were taken away.</summary>
public sealed record DraftBidsClosed(BidDraft Draft) : IDomainEvent;

/// <summary>What happened to a season's rules (<see cref="SeasonRulesChanged"/>).</summary>
public enum SeasonRulesChange
{
    /// <summary>The text was written or edited.</summary>
    Written,
    Published,
    Unpublished,
    /// <summary>The text was taken from another season's rules.</summary>
    CopiedFrom,
}

/// <summary>A season's rules were written, published, taken back to a draft, or copied from another season's.</summary>
/// <param name="Rules">The season's rules.</param>
/// <param name="Change">What happened to them.</param>
/// <param name="FromSeasonID">The season they were copied from, for <see cref="SeasonRulesChange.CopiedFrom"/>.</param>
public sealed record SeasonRulesChanged(SeasonRules Rules, SeasonRulesChange Change, int? FromSeasonID = null) : IDomainEvent;

/// <summary>The season's award voting changed (#885): awards set up or taken off, voting opened, its closing time changed, or closed and counted.
/// Says nothing of any vote: who voted for whom is never told.</summary>
public sealed record AwardVotingChanged(Season Season, AwardVotingChange Change) : IDomainEvent;
