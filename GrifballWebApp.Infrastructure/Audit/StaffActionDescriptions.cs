using System.Globalization;
using GrifballWebApp.Application.Teams;
using GrifballWebApp.Domain.Archive;
using GrifballWebApp.Domain.LateLeague;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Infrastructure.Audit;

/// <summary>
/// One entry of the staff audit log, before it is written: what happened (<paramref name="Action"/>), to what
/// (<paramref name="Subject"/>: with the action, what one commit writes once), said in a line, and the site page of it.
/// </summary>
internal sealed record StaffActionEntry(string Action, string Subject, string Summary, string? Link);

/// <summary>
/// What each domain event the staff audit log keeps says: its action name, the subject, a one-line summary and the site link.
/// A name is what the event's aggregate already carries (a season's, a team's, a match's teams when they are loaded), else
/// the ID ("Match 123"): describing an event never reads the database. A user's login name is never written (it is private),
/// so a user with no name carried is "User 7".
/// </summary>
internal static class StaffActionDescriptions
{
    // The League's events

    public static StaffActionEntry Of(SeasonCreated e) => ForSeason("Season created", e.Season, SeasonName(e.Season));
    public static StaffActionEntry Of(SeasonEdited e) => ForSeason("Season edited", e.Season, SeasonName(e.Season));
    public static StaffActionEntry Of(SeasonAnnounced e) => ForSeason("Season announced", e.Season,
        e.Season.PublicAt is { } publicAt ? $"{SeasonName(e.Season)}: public from {Time(publicAt)}" : $"{SeasonName(e.Season)}: not public");
    public static StaffActionEntry Of(SeasonScheduled e) => ForSeason("Season scheduled", e.Season,
        $"{SeasonName(e.Season)}: {Time(e.Season.SeasonStart)} to {Time(e.Season.SeasonEnd)}");
    public static StaffActionEntry Of(SeasonAwardsChanged e) => ForSeason("Season awards changed", e.Season, SeasonName(e.Season));
    public static StaffActionEntry Of(SeasonAwardsPublished e) => ForSeason("Season awards published", e.Season, $"{SeasonName(e.Season)}: {string.Join(", ", e.Names)}");
    public static StaffActionEntry Of(AwardVotingChanged e) => ForSeason(e.Change switch
    {
        AwardVotingChange.SetUp => "Award voting set up",
        AwardVotingChange.Opened => "Award voting opened",
        AwardVotingChange.ClosingChanged => "Award voting closing time changed",
        AwardVotingChange.Reopened => "Award voting reopened",
        _ => "Award voting closed",
    }, e.Season, e.Change is AwardVotingChange.Opened or AwardVotingChange.ClosingChanged or AwardVotingChange.Reopened && e.Season.AwardVotingClosesAt is { } closes
        ? $"{SeasonName(e.Season)}: closes {Time(closes)}" : SeasonName(e.Season));
    public static StaffActionEntry Of(SeasonChampionsChanged e) => ForSeason("Season champions changed", e.Season, SeasonName(e.Season));
    public static StaffActionEntry Of(SeasonTimeslotsChanged e) => ForSeason("Season timeslots changed", e.Season, SeasonName(e.Season));
    public static StaffActionEntry Of(CaptainsLockChanged e) => ForSeason("Captains lock changed", e.Season,
        $"{SeasonName(e.Season)}: captains {(e.Season.CaptainsLocked ? "locked" : "unlocked")}");
    public static StaffActionEntry Of(SeasonCopiedFrom e) => ForSeason("Season copied from", e.Season, SeasonName(e.Season));
    // Its rules text's changes: the summary is the season by its ID (the event carries the rules, not the season), the link its rules page
    public static StaffActionEntry Of(SeasonRulesChanged e) => new(
        e.Change switch
        {
            SeasonRulesChange.Published => "Season rules published",
            SeasonRulesChange.Unpublished => "Season rules unpublished",
            SeasonRulesChange.CopiedFrom => "Season rules copied",
            _ => "Season rules written",
        },
        $"seasonrules:{e.Rules.SeasonID}",
        e.Change switch
        {
            SeasonRulesChange.Published => $"Season {e.Rules.SeasonID}: rules published",
            SeasonRulesChange.Unpublished => $"Season {e.Rules.SeasonID}: rules taken back to a draft",
            SeasonRulesChange.CopiedFrom => $"Season {e.Rules.SeasonID}: rules copied from season {e.FromSeasonID}",
            _ => $"Season {e.Rules.SeasonID}: rules written",
        },
        $"/season/{e.Rules.SeasonID}/rules");

    public static StaffActionEntry Of(BidDraftRulesChanged e) => ForBidDraft("Bid draft changed", e.Draft,
        $"Money {e.Draft.Budget}, lowest bid {e.Draft.MinimumBid}, raise {e.Draft.MinimumRaise}, {e.Draft.TeamSize} a team, {e.Draft.Rules.BidTime} a bid");
    public static StaffActionEntry Of(PlayerValueChanged e) => ForBidDraft("Player value changed", e.Draft,
        e.Value is int value ? $"{UserLabel(e.UserID)} is worth {value}" : $"{UserLabel(e.UserID)} has no value", e.UserID);
    public static StaffActionEntry Of(TeamMoneyChanged e) => ForBidDraft("Team money changed", e.Draft, $"{TeamName(e.Team)} has {e.Money ?? e.Draft.Budget}");
    public static StaffActionEntry Of(BidPlaced e) => ForBidDraft("Bid placed for a captain", e.Draft,
        $"{TeamName(e.Team)} bids {e.Amount} on {UserLabel(e.UserID)}", e.UserID);
    public static StaffActionEntry Of(BidRemoved e) => ForBidDraft("Bid taken away", e.Draft, $"The bid on {UserLabel(e.UserID)}", e.UserID);
    public static StaffActionEntry Of(BiddingEndedChanged e) => ForBidDraft("Bidding ended or opened", e.Draft, e.Draft.BiddingEnded ? "The bidding is over" : "The bidding is open again");

    private static StaffActionEntry ForBidDraft(string action, BidDraft draft, string summary, int? userID = null)
        => new(action, userID is { } id ? $"draft:{draft.SeasonID}:user:{id}" : $"draft:{draft.SeasonID}", summary, $"/season/{draft.SeasonID}/draft");

    public static StaffActionEntry Of(TeamFormed e) => ForTeam("Team formed", e.Team, TeamName(e.Team));
    public static StaffActionEntry Of(TeamRenamed e) => ForTeam("Team renamed", e.Team, $"Now {TeamName(e.Team)}");
    public static StaffActionEntry Of(TeamCaptainChanged e) => ForTeam("Team captain changed", e.Team,
        e.Team.Captain is { } captain ? $"{TeamName(e.Team)}: captain is {UserLabel(captain.UserID)}" : $"{TeamName(e.Team)}: no captain");
    public static StaffActionEntry Of(TeamRosterChanged e) => ForTeam("Team roster changed", e.Team,
        $"{TeamName(e.Team)}: {Count(e.UserIDs.Count, "player")} changed");
    public static StaffActionEntry Of(PlayerJoinedTeam e) => ForTeam("Player joined a team", e.Team,
        $"{UserLabel(e.UserID)} to {TeamName(e.Team)}" + (e.Since is { } since ? $", since {Time(since)}" : ""), e.UserID);
    public static StaffActionEntry Of(PlayerLeftTeam e) => ForTeam("Player left a team", e.Team,
        $"{UserLabel(e.UserID)} off {TeamName(e.Team)}: {RosterLeaveText.Of(e.Why)}" + (e.On is { } on ? $", since {Time(on)}" : ""), e.UserID);
    public static StaffActionEntry Of(TeamDisbanded e) => ForTeam("Team disbanded", e.Team,
        $"{TeamName(e.Team)} with {Count(e.UserIDs.Count, "player")}", link: SeasonLink(e.Team.SeasonID));
    public static StaffActionEntry Of(PlayerDrafted e) => ForTeam("Player drafted", e.Team,
        $"{UserLabel(e.UserID)} to {TeamName(e.Team)} in round {e.Round}", e.UserID);
    public static StaffActionEntry Of(PlayerUndrafted e) => ForTeam("Player undrafted", e.Team,
        $"{UserLabel(e.UserID)} off {TeamName(e.Team)}", e.UserID);
    public static StaffActionEntry Of(PickMoved e) => ForTeam("Pick moved", e.To, e.From.TeamID == e.To.TeamID
        ? $"{UserLabel(e.UserID)} to round {e.Round} of {TeamName(e.To)}"
        : $"{UserLabel(e.UserID)} from {TeamName(e.From)} to {TeamName(e.To)}, round {e.Round}", e.UserID);

    public static StaffActionEntry Of(PlayerSignedUp e) => ForSignup("Signup added", e.Signup, "added to");
    public static StaffActionEntry Of(SignupChanged e) => ForSignup("Signup changed", e.Signup, "changed in");
    public static StaffActionEntry Of(SignupWithdrawn e) => ForSignup("Signup withdrawn", e.Signup, "withdrawn from", $" ({(e.CannotSignUpAgain ? "can't sign up again this season" : "can sign up again")}{(e.Reason is null ? "" : $"; reason: {e.Reason}")})");
    public static StaffActionEntry Of(SignupWithdrawalLifted e) => new("Signup allowed again", $"signup:{e.Withdrawal.SeasonID}:{e.Withdrawal.UserID}",
        $"{UserLabel(e.Withdrawal.UserID)} allowed to sign up for {(e.Withdrawal.Season is { } season ? SeasonName(season) : $"Season {e.Withdrawal.SeasonID}")} again", $"/season/{e.Withdrawal.SeasonID}/signups");

    public static StaffActionEntry Of(SeasonMatchCreated e) => ForMatch("Match created", e.Match, MatchName(e.Match));
    public static StaffActionEntry Of(SeasonMatchCanceled e) => ForMatch("Match canceled", e.Match, MatchName(e.Match), SeasonLink(e.Match.SeasonID));
    public static StaffActionEntry Of(SeasonMatchScheduled e) => ForMatch("Match scheduled", e.Match,
        e.Match.ScheduledTime is { } at ? $"{MatchName(e.Match)} at {Time(at)}" : $"{MatchName(e.Match)} unscheduled");
    public static StaffActionEntry Of(SeasonMatchTeamsChanged e) => ForMatch("Match teams changed", e.Match, MatchName(e.Match));
    public static StaffActionEntry Of(SeasonMatchDecided e) => ForMatch("Match decided", e.Match,
        $"{MatchName(e.Match)} by {e.DecidedBy.ToString().ToLowerInvariant()}");
    public static StaffActionEntry Of(SeasonMatchReopened e) => ForMatch("Match reopened", e.Match, MatchName(e.Match));
    public static StaffActionEntry Of(SeasonMatchResultChanged e) => ForMatch("Match result changed", e.Match, MatchName(e.Match));
    public static StaffActionEntry Of(RescheduleChanged e) => new("Reschedule changed", $"reschedule:{e.Reschedule.MatchRescheduleID}",
        $"Reschedule of match {e.Reschedule.SeasonMatchID} is {e.Reschedule.Status.ToString().ToLowerInvariant()}", MatchLink(e.Reschedule.SeasonMatchID));

    public static StaffActionEntry Of(TradeChanged e) => new($"Trade {e.Trade.Status.ToString().ToLowerInvariant()}", $"trade:{e.Trade.TradeID}",
        $"{UserLabel(e.Trade.PlayerUserID)} of {TeamName(e.Trade.Team)} for {UserLabel(e.Trade.OtherPlayerUserID)} of {TeamName(e.Trade.OtherTeam)}",
        $"/season/{e.Trade.SeasonID}/trades");

    // The Archive's and the Players'

    public static StaffActionEntry Of(UserMergeChanged e) => new(e.Merge.UndoneAt is null ? "Users merged" : "Merge undone", $"merge:{e.Merge.UserMergeID}",
        e.Merge.UndoneAt is null ? $"{UserLabel(e.Merge.SourceUserID)} merged into {UserLabel(e.Merge.TargetUserID)}"
            : $"Merge of {UserLabel(e.Merge.SourceUserID)} into {UserLabel(e.Merge.TargetUserID)} undone",
        "/usermanagement/merges");
    public static StaffActionEntry Of(GamertagClaimChanged e) => new($"Gamertag claim {e.Claim.Status.ToString().ToLowerInvariant()}", $"claim:{e.Claim.GamertagClaimID}",
        $"Claim of {e.Claim.Gamertag} is {e.Claim.Status.ToString().ToLowerInvariant()}", "/usermanagement/claims");
    public static StaffActionEntry Of(StatFlagCleared e) => ForFlag("Stat flag cleared", e.Flag);
    public static StaffActionEntry Of(StatFlagDismissed e) => ForFlag("Stat flag dismissed", e.Flag);
    public static StaffActionEntry Of(StatFlagReopened e) => ForFlag("Stat flag reopened", e.Flag);
    public static StaffActionEntry Of(UserChanged e) => new("User changed", $"user:{e.User.Id}",
        string.IsNullOrWhiteSpace(e.User.DisplayName) ? UserLabel(e.User.Id) : e.User.DisplayName, $"/profile/{e.User.Id}");

    // The Late League's: low priority, strikes and bans, rating adjustments, and staff's hand in matches and the queue

    public static StaffActionEntry Of(LowPriorityChanged e) => new(
        e.Kind switch { LowPriorityChangeKind.Lifted => "Low priority lifted", LowPriorityChangeKind.Given => "Low priority given", _ => "Low priority changed" }, $"lowpriority:{e.User.Id}",
        e.Kind == LowPriorityChangeKind.Lifted ? $"{UserLabel(e.User.Id)}: off low priority"
            : $"{UserLabel(e.User.Id)}: {Count(e.Games, "game")} left" + (e.MmrForfeited > 0 ? $", a game forfeited ({e.MmrForfeited} MMR)" : ""),
        $"/profile/{e.User.Id}");
    public static StaffActionEntry Of(PlayerStruck e) => new("Strike given", $"strike:{e.Strike.PlayerStrikeID}:{e.Strike.UserID}",
        $"{UserLabel(e.Strike.UserID)}: {e.Strike.Reason}" + e.Strike.BanKind switch
        {
            StrikeBanKind.ForATime => $" (banned until {Time(e.Strike.BanEndsAt!.Value)})",
            StrikeBanKind.UntilLifted => " (banned until lifted)",
            _ => "",
        }, $"/profile/{e.Strike.UserID}");
    public static StaffActionEntry Of(PlayerBanLifted e) => new("Ban lifted", $"ban:{e.Strike.UserID}",
        $"{UserLabel(e.Strike.UserID)}: ban lifted", $"/profile/{e.Strike.UserID}");
    public static StaffActionEntry Of(MmrAdjusted e) => new("Rating adjusted", $"mmr:{e.User.Id}",
        $"{UserLabel(e.User.Id)}: {(e.Adjustment.Change > 0 ? "+" : "")}{e.Adjustment.Change} MMR ({e.Adjustment.MmrBefore} to {e.Adjustment.MmrAfter}): {e.Adjustment.Reason}",
        $"/profile/{e.User.Id}");
    public static StaffActionEntry Of(LateLeagueMatchDecided e) => new(
        e.Match.Status == MatchedMatchStatus.StaffDecided ? "Late League match ended by staff" : "Late League match decided", $"lateleague:{e.Match.Id}",
        $"Late League match {e.Match.Id}" + (e.Match.WinnerSide is { } side ? $": {side.ToString().ToLowerInvariant()} won" : ""), "/late-league");
    public static StaffActionEntry Of(LateLeagueMatchCanceled e) => new("Late League match canceled", $"lateleague:{e.Match.Id}",
        $"Late League match {e.Match.Id}", "/late-league");
    public static StaffActionEntry Of(LateLeaguePlayersSwapped e) => new("Late League players swapped", $"lateleague:{e.Match.Id}",
        $"Late League match {e.Match.Id}: {UserLabel(e.UserID)} and {UserLabel(e.OtherUserID)} swapped sides", "/late-league");
    public static StaffActionEntry Of(PlayerQueued e) => new("Added to the queue", $"queue:{e.Spot.UserID}",
        $"{UserLabel(e.Spot.UserID)} put in the Late League queue", "/late-league");
    public static StaffActionEntry Of(PlayerLeftQueue e) => new("Taken off the queue", $"queue:{e.Spot.UserID}",
        $"{UserLabel(e.Spot.UserID)} taken off the Late League queue", "/late-league");

    /// <summary>
    /// The users the commit's more specific events name, so the commit's <see cref="UserChanged"/> for them says nothing more:
    /// drafted, undrafted and moved players, rosters, a captain, a merge's two users, a claim's, a stat flag's player.
    /// </summary>
    public static HashSet<int> UsersNamed(IEnumerable<IDomainEvent> commit)
    {
        var named = new HashSet<int>();
        foreach (var domainEvent in commit)
        {
            switch (domainEvent)
            {
                case PlayerJoinedTeam e: named.Add(e.UserID); break;
                case PlayerLeftTeam e: named.Add(e.UserID); break;
                case PlayerDrafted e: named.Add(e.UserID); break;
                case PlayerUndrafted e: named.Add(e.UserID); break;
                case PlayerValueChanged e: named.Add(e.UserID); break;
                case PickMoved e: named.Add(e.UserID); break;
                case TeamRosterChanged e: named.UnionWith(e.UserIDs); break;
                case TeamDisbanded e: named.UnionWith(e.UserIDs); break;
                case TradeChanged e: named.Add(e.Trade.PlayerUserID); named.Add(e.Trade.OtherPlayerUserID); break;
                case TeamCaptainChanged { Team.Captain: { } captain }: named.Add(captain.UserID); break;
                case UserMergeChanged e: named.Add(e.Merge.SourceUserID); named.Add(e.Merge.TargetUserID); break;
                case GamertagClaimChanged e:
                    AddIfSet(named, e.Claim.ClaimantUserID);
                    AddIfSet(named, e.Claim.PlaceholderUserID);
                    break;
                case StatFlagCleared e: AddIfSet(named, e.Flag.PlayerUserID); break;
                case StatFlagDismissed e: AddIfSet(named, e.Flag.PlayerUserID); break;
                case StatFlagReopened e: AddIfSet(named, e.Flag.PlayerUserID); break;
                case LowPriorityChanged e: named.Add(e.User.Id); break;
                case MmrAdjusted e: named.Add(e.User.Id); break;
                case LateLeaguePlayersSwapped e: named.Add(e.UserID); named.Add(e.OtherUserID); break;
            }
        }
        return named;
    }

    private static void AddIfSet(HashSet<int> users, int? userID)
    {
        if (userID is { } id)
            users.Add(id);
    }

    private static StaffActionEntry ForSeason(string action, Season season, string summary)
        => new(action, $"season:{season.SeasonID}", summary, SeasonLink(season.SeasonID));

    /// <param name="userID">The player the change is about, where it is one of several in a commit (a draft's pick).</param>
    // A removed team has no page left: the caller gives the season's link instead
    private static StaffActionEntry ForTeam(string action, Team team, string summary, int? userID = null, string? link = null)
        => new(action, userID is { } id ? $"team:{team.TeamID}:user:{id}" : $"team:{team.TeamID}", summary, link ?? $"/season/{team.SeasonID}/team/{team.TeamID}");

    // A canceled match has no page left: the caller gives the season's link instead
    private static StaffActionEntry ForMatch(string action, SeasonMatch match, string summary, string? link = null)
        => new(action, $"match:{match.SeasonMatchID}", summary, link ?? MatchLink(match.SeasonMatchID));

    // A player's login name is never written: the player is their ID
    private static StaffActionEntry ForSignup(string action, SeasonSignup signup, string what, string after = "")
        => new(action, $"signup:{signup.SeasonID}:{signup.UserID}",
            $"{UserLabel(signup.UserID)} {what} the signups of {(signup.Season is { } season ? SeasonName(season) : $"Season {signup.SeasonID}")}{after}",
            $"/season/{signup.SeasonID}/signups");

    private static StaffActionEntry ForFlag(string action, StatFlag flag)
        => new(action, $"flag:{flag.StatFlagID}", $"Flag {flag.StatFlagID}: {flag.Reason}", "/stat-flags");

    private static string SeasonLink(int seasonID) => $"/season/{seasonID}";

    private static string MatchLink(int seasonMatchID) => $"/seasonmatch/{seasonMatchID}";

    private static string SeasonName(Season season) => string.IsNullOrWhiteSpace(season.SeasonName) ? $"Season {season.SeasonID}" : season.SeasonName;

    private static string TeamName(Team team) => string.IsNullOrWhiteSpace(team.TeamName) ? $"Team {team.TeamID}" : team.TeamName;

    /// <summary>"Match 123", and its teams when both are loaded: "Match 123: Alpha vs Beta".</summary>
    private static string MatchName(SeasonMatch match)
        => match.HomeTeam is { } home && match.AwayTeam is { } away ? $"Match {match.SeasonMatchID}: {TeamName(home)} vs {TeamName(away)}" : $"Match {match.SeasonMatchID}";

    private static string UserLabel(int userID) => $"User #{userID}";

    private static string Count(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count} {noun}s";

    private static string Time(DateTime time) => time.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);
}
