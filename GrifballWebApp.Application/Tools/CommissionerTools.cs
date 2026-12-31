using System.ComponentModel;
using GrifballWebApp.Application.Brackets;
using GrifballWebApp.Application.Identity;
using GrifballWebApp.Application.MatchPlanner;
using GrifballWebApp.Application.Jobs;
using GrifballWebApp.Application.Reschedule;
using GrifballWebApp.Application.Rules;
using GrifballWebApp.Application.Scheduler;
using GrifballWebApp.Application.SeasonMatchPage;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Application.Signups;
using GrifballWebApp.Application.Teams;
using GrifballWebApp.Application.Trades;
using GrifballWebApp.Application.EventOrganizer;

namespace GrifballWebApp.Application.Tools;

/// <summary>
/// Commissioners' actions, as the dashboard, the season match page and the season's setup pages do them, on the same services
/// as those pages and /admin: deciding reschedules and trades, reporting and undoing results, scheduling, generating matches, making and
/// seeding the bracket, locking the draft's captains. A service's refusal (a match already reported, a season already played)
/// is the answer, as the site's 400 is. A season left out is the one its purpose means for staff, who see one not announced yet.
/// </summary>
public class CommissionerTools
{
    private readonly ToolCaller _caller;
    private readonly SeasonService _seasons;
    private readonly SeasonVisibility _visibility;
    private readonly RescheduleService _reschedules;
    private readonly SeasonMatchService _seasonMatches;
    private readonly MatchPlannerService _matchPlanner;
    private readonly IBracketService _brackets;
    private readonly TeamService _teams;
    private readonly ScheduleRecommendations _recommendations;
    private readonly IScheduleRecommendationRuns _runs;
    private readonly SignupsService _signups;
    private readonly TradeService _trades;
    private readonly SeasonRulesService _rules;

    public CommissionerTools(ToolCaller caller, SeasonService seasons, SeasonVisibility visibility, RescheduleService reschedules,
        SeasonMatchService seasonMatches, MatchPlannerService matchPlanner, IBracketService brackets, TeamService teams,
        ScheduleRecommendations recommendations, IScheduleRecommendationRuns runs, SignupsService signups, SeasonRulesService rules, TradeService trades)
    {
        _signups = signups;
        _rules = rules;
        _trades = trades;
        _recommendations = recommendations;
        _runs = runs;
        _caller = caller;
        _seasons = seasons;
        _visibility = visibility;
        _reschedules = reschedules;
        _seasonMatches = seasonMatches;
        _matchPlanner = matchPlanner;
        _brackets = brackets;
        _teams = teams;
    }

    private Task<int> SeasonMatch(int seasonMatchID, CancellationToken ct) => StaffSeasons.SeasonMatch(_visibility, _caller, seasonMatchID, ct);

    private Task<int> Season(int? seasonID, SeasonPurpose purpose, CancellationToken ct)
        => StaffSeasons.SeasonOrDefault(_seasons, _visibility, _caller, seasonID, purpose, ct);

    [Description("Approves or rejects a reschedule request (get_commissioner_dashboard lists the pending ones), as the dashboard does: approved, "
        + "the match moves to the requested time. The notes are the commissioner's, shown with the decision. Commissioners and sysadmins.")]
    [ToolRoles(SiteRoles.Commissioner, SiteRoles.Sysadmin)]
    public async Task<string> DecideReschedule(
        [Description("The reschedule request's ID.")] int rescheduleID,
        [Description("True to approve, false to reject.")] bool approve,
        [Description("Notes for the players, optional.")] string? notes = null,
        CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        try
        {
            await _reschedules.ProcessRescheduleAsync(rescheduleID, new ProcessRescheduleDto { Approved = approve, CommissionerNotes = notes }, _caller.Me(), ct);
        }
        catch (ArgumentException e)
        {
            // No such request: the service's own word for it, as /admin replies
            throw new ToolException(e.Message);
        }
        return approve ? "Approved." : "Rejected.";
    }

    [Description("Approves or rejects a trade both captains agreed to (list_waiting_trades lists them), as the trades page does: approved, "
        + "both players change teams at once. Refused when it can't happen any more, or when you are part of it (traded, or a captain): someone else on staff decides that. The notes are for the two captains. Commissioners and sysadmins.")]
    [ToolRoles(SiteRoles.Commissioner, SiteRoles.Sysadmin)]
    public async Task<string> DecideTrade(
        [Description("The trade's ID.")] int tradeID,
        [Description("True to approve, false to reject.")] bool approve,
        [Description("Notes for the captains, optional, at most 1000 characters.")] string? notes = null,
        CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        await TradeCallers.OrRefused(() => _trades.DecideAsync(tradeID, new DecideTradeDto { Approve = approve, Notes = notes }, _caller.Me(), ct));
        return approve ? "Approved: both players have changed teams." : "Rejected.";
    }

    [Description("Reports a recorded Halo game as one of a season match's games, as the match page does (get_season_match lists the possible "
        + "games). Replacing one of its games: that game's series game ID. Commissioners and sysadmins.")]
    [ToolReachesHalo]
    [ToolRoles(SiteRoles.Commissioner, SiteRoles.Sysadmin)]
    public async Task<string> ReportSeasonMatchGame(
        [Description("The season match's ID.")] int seasonMatchID,
        [Description("The Halo game's match ID, a GUID.")] Guid matchID,
        [Description("The series game it replaces, if any.")] int? replacesSeriesGameID = null,
        CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        await _seasonMatches.ReportMatch(await SeasonMatch(seasonMatchID, ct), matchID, replacesSeriesGameID, ct);
        return "Reported.";
    }

    [Description("Forfeits a season match, as the match page does: home, away or both forfeit. Commissioners and sysadmins.")]
    [ToolRoles(SiteRoles.Commissioner, SiteRoles.Sysadmin)]
    public async Task<string> ForfeitSeasonMatch(
        [Description("The season match's ID.")] int seasonMatchID,
        [Description("Who forfeits: home, away or both.")] string side,
        CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        var id = await SeasonMatch(seasonMatchID, ct);
        await (side.Trim().ToLowerInvariant() switch
        {
            "home" => _seasonMatches.HomeForfeit(id, ct),
            "away" => _seasonMatches.AwayForfeit(id, ct),
            "both" => _seasonMatches.DoubleForfeit(id, ct),
            _ => throw new ToolException("Say who forfeits: home, away or both."),
        });
        return $"Forfeited ({side.Trim().ToLowerInvariant()}).";
    }

    [Description("Undoes a season match's result (its reported games or forfeit), as the match page does. Commissioners and sysadmins.")]
    [ToolRoles(SiteRoles.Commissioner, SiteRoles.Sysadmin)]
    public async Task<string> UndoSeasonMatchResult([Description("The season match's ID.")] int seasonMatchID, CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        await _seasonMatches.UndoResult(await SeasonMatch(seasonMatchID, ct), ct);
        return "The result is undone.";
    }

    [Description("Schedules a season match at a time, in UTC, as the schedule page does. Commissioners and sysadmins.")]
    [ToolRoles(SiteRoles.Commissioner, SiteRoles.Sysadmin)]
    public async Task<string> SetSeasonMatchTime(
        [Description("The season match's ID.")] int seasonMatchID,
        [Description("When it's played, in UTC (2026-11-20T20:00:00Z).")] DateTime time,
        CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        var utc = time.Kind is DateTimeKind.Local ? time.ToUniversalTime() : DateTime.SpecifyKind(time, DateTimeKind.Utc);
        var conflicts = await _matchPlanner.UpdateMatchTime(new UpdateMatchTimeDto { SeasonMatchID = await SeasonMatch(seasonMatchID, ct), Time = utc }, ct) ?? [];
        // Set all the same: what is wrong with it (the season's rules) for the model to pass on
        var warnings = Scheduling.ScheduleConflict.Warnings(conflicts, " ");
        return $"The match is set for {utc:yyyy-MM-dd HH:mm} UTC.{warnings}";
    }

    [Description("Makes a season's matches from its teams (each team's home matches against the others), as the season setup does. Refused "
        + "once any match of it is played: it replaces the matches. Commissioners and sysadmins.")]
    [ToolRoles(SiteRoles.Commissioner, SiteRoles.Sysadmin)]
    public async Task<string> GenerateSeasonMatches(
        [Description("Home matches per team, at least 1.")] int homeMatchesPerTeam,
        [Description("Games per match (best of), at least 1.")] int bestOf,
        [Description("The season's ID; left out, the running season, else the next to start.")] int? seasonID = null,
        CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        if (homeMatchesPerTeam <= 0 || bestOf <= 0)
            throw new ToolException("Home matches per team and best of must be at least 1.");
        await _matchPlanner.CreateSeasonMatches(await Season(seasonID, SeasonPurpose.Active, ct), homeMatchesPerTeam, bestOf, ct);
        return "The matches are made.";
    }

    [Description("Makes a season's playoff bracket, as the bracket setup does: single or double elimination. Refused once any of it is played. "
        + "Seed it next (seed_season_bracket). Commissioners and sysadmins.")]
    [ToolRoles(SiteRoles.Commissioner, SiteRoles.Sysadmin)]
    public async Task<string> CreateSeasonBracket(
        [Description("How many teams play in it.")] int participants,
        [Description("Double elimination (a losers' bracket) rather than single.")] bool doubleElimination,
        [Description("Games per match (best of).")] int bestOf,
        [Description("The season's ID; left out, the running season, else the next to start.")] int? seasonID = null,
        CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        if (participants <= 0)
            throw new ToolException("A bracket needs participants.");
        if (bestOf <= 0)
            throw new ToolException("Best of must be at least 1.");
        await _brackets.CreateBracket(participants, await Season(seasonID, SeasonPurpose.Active, ct), doubleElimination, bestOf, ct);
        return "The bracket is made.";
    }

    [Description("Seeds a season's bracket by its standings, as the bracket page does. Commissioners and sysadmins.")]
    [ToolRoles(SiteRoles.Commissioner, SiteRoles.Sysadmin)]
    public async Task<string> SeedSeasonBracket(
        [Description("The season's ID; left out, the running season, else the one that ended last.")] int? seasonID = null,
        CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        await _brackets.SetSeeds(await Season(seasonID, SeasonPurpose.Current, ct), ct: ct);
        return "The bracket is seeded by the standings.";
    }

    [Description("Locks or unlocks a season's draft captains, as the draft page does: locked, they can't be changed and the draft can run. "
        + "Commissioners and sysadmins.")]
    [ToolRoles(SiteRoles.Commissioner, SiteRoles.Sysadmin)]
    public async Task<string> SetCaptainsLocked(
        [Description("True to lock, false to unlock.")] bool locked,
        [Description("The season's ID; left out, the next to start, else the running one.")] int? seasonID = null,
        CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        var warnings = await _teams.LockCaptains(await Season(seasonID, SeasonPurpose.Upcoming, ct), locked, ct: ct);
        return locked ? "The captains are locked." + (warnings.Count > 0 ? $" Check: {string.Join(' ', warnings)}" : "") : "The captains are unlocked.";
    }

    [Description("Publishes a season's rules, written on the site (the rules editor), so everyone can read them on its rules page; or takes them back to a draft "
        + "only staff see. Refused for a season with no rules written yet. Commissioners and sysadmins.")]
    [ToolRoles(SiteRoles.Commissioner, SiteRoles.Sysadmin)]
    public async Task<string> PublishSeasonRules(
        [Description("True to publish, false to take them back to a draft.")] bool publish = true,
        [Description("The season's ID; left out, the next to start, else the running one.")] int? seasonID = null,
        CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        var id = await Season(seasonID, SeasonPurpose.Upcoming, ct);
        try
        {
            await _rules.PublishCurrentAsync(id, publish, ct);
        }
        catch (Exception e) when (e is SeasonRefusedException or SeasonRulesConflictException)
        {
            // The service's own word for it, as the site says it
            throw new ToolException(e.Message);
        }
        return publish ? "The rules are published." : "The rules are a draft again, only staff see them.";
    }

    [Description("Starts working out a season's schedule recommendation (when each unscheduled match could be played, from the teams' "
        + "availability), as the scheduler page does: a background job, one per season at a time. get_schedule_recommendation shows it when "
        + "done. Commissioners and sysadmins.")]
    [ToolRoles(SiteRoles.Commissioner, SiteRoles.Sysadmin)]
    public async Task<OnDemandJobStatusDto> RunScheduleRecommendation(
        [Description("The season's ID; left out, the running season, else the next to start.")] int? seasonID = null,
        CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        return await _runs.Queue(await Season(seasonID, SeasonPurpose.Active, ct), _caller.Name, _caller.UserID, ct);
    }

    [Description("Schedules a season's matches as a recommendation suggests (get_schedule_recommendation gives its ID), as the scheduler page "
        + "does. Commissioners and sysadmins.")]
    [ToolRoles(SiteRoles.Commissioner, SiteRoles.Sysadmin)]
    public async Task<string> ApplyScheduleRecommendation([Description("The recommendation's ID.")] int recommendationID, CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        return await _recommendations.Apply(recommendationID, _caller.Name, ct) is int count
            ? $"{count} matches are scheduled."
            : throw new ToolException($"There is no recommendation {recommendationID}, or it was applied already.");
    }

    [Description("Adds a signup for a player, as the season's Signups page does, also after signups close (a late player). The player needs a gamertag and no signup yet; "
        + "never for a season imported from the historical archive. get_player_signup lists the season's timeslot IDs, each with its day and time in league time (US Eastern). Commissioners and sysadmins.")]
    [ToolRoles(SiteRoles.Commissioner, SiteRoles.Sysadmin)]
    public async Task<string> AddSeasonSignup(
        [Description("The player's user ID.")] int userID,
        [Description("The name the player wants for their team, if they captain one; none if left out.")] string? teamName = null,
        [Description("Whether the player will captain a team.")] bool willCaptain = false,
        [Description("Whether the player, a captain, needs help drafting; ignored unless they will captain.")] bool needsDraftingHelp = false,
        [Description("The IDs of the season's timeslots the player can play (get_player_signup lists them); none if left out.")] int[]? timeslotIDs = null,
        [Description("The season's ID; left out, the next season to start, else the running one.")] int? seasonID = null,
        CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        var request = await Request(seasonID, userID, teamName, willCaptain, needsDraftingHelp, timeslotIDs, ct);
        var block = await _signups.GetBlock(request.SeasonID, userID, ct);
        var notice = await _signups.AddSignupByStaff(request, ct);
        return Told("The signup is added.", notice, PlayerNotices.BlockLifted(block));
    }

    [Description("Corrects a player's signup (team name, will captain, needs drafting help, timeslots): what is given replaces what it had, so give all of it (get_player_signup shows it). "
        + "Also after signups close; never for an imported season. Times are league time (US Eastern). Commissioners and sysadmins.")]
    [ToolRoles(SiteRoles.Commissioner, SiteRoles.Sysadmin)]
    public async Task<string> ChangeSeasonSignup(
        [Description("The player's user ID.")] int userID,
        [Description("The name the player wants for their team, if they captain one; none if left out.")] string? teamName = null,
        [Description("Whether the player will captain a team.")] bool willCaptain = false,
        [Description("Whether the player, a captain, needs help drafting; ignored unless they will captain.")] bool needsDraftingHelp = false,
        [Description("The IDs of the season's timeslots the player can play; none if left out.")] int[]? timeslotIDs = null,
        [Description("The IDs of timeslots the player has that the season no longer offers (get_player_signup marks them noLongerOffered) to take off: they stay unless named here.")] int[]? dropTimeslotIDs = null,
        [Description("The season's ID; left out, the next season to start, else the running one.")] int? seasonID = null,
        CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        var request = await Request(seasonID, userID, teamName, willCaptain, needsDraftingHelp, timeslotIDs, ct);
        request.Timeslots = [.. request.Timeslots, .. (dropTimeslotIDs ?? []).Except(timeslotIDs ?? []).Distinct().Select(id => new TimeslotDto { OptionID = id, IsChecked = false })];
        var notice = await _signups.ChangeSignupByStaff(request, ct);
        return Told("The signup is saved.", notice);
    }

    [Description("Withdraws a player's signup, as the season's Signups page does. The player chooses nothing: staff do. Withdrawn with canSignUpAgain false (the default), the player can't sign up again for this season (their own signup is refused everywhere) until staff add them back or allow_season_signup lets them; with it true they may sign up again while signups are open. The player is sent a private Discord message naming the season and the choice, where they have a Discord linked and the season is announced. Refused, with the reason, for a player already on one of the season's teams (take them off the roster first) and for an imported season. Commissioners and sysadmins.")]
    [ToolRoles(SiteRoles.Commissioner, SiteRoles.Sysadmin)]
    public async Task<string> WithdrawSeasonSignup(
        [Description("The player's user ID.")] int userID,
        [Description("True: the player can sign up again while signups are open. False (the default): they can't sign up again this season.")] bool canSignUpAgain = false,
        [Description("A short reason (at most 300 characters) for the player: it is in the message they are sent, and on the signup page and the replies that refuse them when they can't sign up again. Staff see it too; nobody else does. Optional.")] string? reason = null,
        [Description("The season's ID; left out, the next season to start, else the running one.")] int? seasonID = null,
        CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        var notice = await _signups.WithdrawSignupByStaff(await Season(seasonID, SeasonPurpose.Upcoming, ct), userID, canSignUpAgain, reason, ct);
        return Told(canSignUpAgain ? "The signup is withdrawn: the player can sign up again." : "The signup is withdrawn: the player can't sign up again this season.", notice);
    }

    [Description("Lets a player sign up for a season again after staff withdrew them and chose that they can't (withdraw_season_signup with canSignUpAgain false), without adding a signup for them: they can sign up themselves again, while signups are open. The player is sent a private Discord message. Commissioners and sysadmins.")]
    [ToolRoles(SiteRoles.Commissioner, SiteRoles.Sysadmin)]
    public async Task<string> AllowSeasonSignup(
        [Description("The player's user ID.")] int userID,
        [Description("The season's ID; left out, the next season to start, else the running one.")] int? seasonID = null,
        CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        var notice = await _signups.AllowSignupAgain(await Season(seasonID, SeasonPurpose.Upcoming, ct), userID, ct);
        return Told("The player can sign up again.", notice);
    }

    /// <summary>What the tool says: what was done, and whether the player was told (and why not).</summary>
    private static string Told(string done, PlayerNotice notice, string extra = "")
        => string.Join(" ", new[] { done, extra, PlayerNotices.Say(notice) }.Where(part => part.Length > 0));

    private async Task<SignupRequestDto> Request(int? seasonID, int userID, string? teamName, bool willCaptain, bool needsDraftingHelp, int[]? timeslotIDs, CancellationToken ct) => new()
    {
        SeasonID = await Season(seasonID, SeasonPurpose.Upcoming, ct),
        UserID = userID,
        TeamName = teamName,
        WillCaptain = willCaptain,
        RequiresAssistanceDrafting = needsDraftingHelp,
        Timeslots = [.. (timeslotIDs ?? []).Distinct().Select(id => new TimeslotDto { OptionID = id, IsChecked = true })],
    };
}
