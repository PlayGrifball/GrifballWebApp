using System.ComponentModel;
using GrifballWebApp.Application.Commissioner;
using GrifballWebApp.Application.Historical;
using GrifballWebApp.Application.Dtos;
using GrifballWebApp.Application.Identity;
using GrifballWebApp.Application.Jobs;
using GrifballWebApp.Application.Profile;
using GrifballWebApp.Application.Scheduler;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Application.Signups;
using GrifballWebApp.Application.Trades;
using GrifballWebApp.Domain.Archive;

namespace GrifballWebApp.Application.Tools;

/// <summary>A season's schedule recommendation: whether one is being worked out, and the latest one worked out (null: none yet).</summary>
public sealed record ScheduleRecommendationStatusDto(int SeasonID, OnDemandJobStatusDto Run, ScheduleRecommendationDto? Latest);

/// <summary>
/// What staff's pages show, read only: the commissioner dashboard, the pending gamertag claims, a season's schedule
/// recommendation and the background jobs. Each tool for the roles its page is for (<see cref="ToolRolesAttribute"/>); the MCP
/// server lists them to those alone, and the Discord bot's chat, which answers in a public channel, doesn't get them.
/// </summary>
public class StaffTools
{
    private readonly ToolCaller _caller;
    private readonly CommissionerDashboardService _dashboard;
    private readonly GamertagClaimService _claims;
    private readonly SeasonService _seasons;
    private readonly SeasonVisibility _visibility;
    private readonly ScheduleRecommendations _recommendations;
    private readonly IScheduleRecommendationRuns _runs;
    private readonly IJobControl _jobs;
    private readonly DuplicateSuggestionService _duplicates;
    private readonly UserMergeAuditService _merges;
    private readonly SignupsService _signups;
    private readonly TradeService _trades;

    public StaffTools(ToolCaller caller, CommissionerDashboardService dashboard, GamertagClaimService claims, SeasonService seasons,
        SeasonVisibility visibility, ScheduleRecommendations recommendations, IScheduleRecommendationRuns runs, IJobControl jobs,
        DuplicateSuggestionService duplicates, UserMergeAuditService merges, SignupsService signups, TradeService trades)
    {
        _trades = trades;
        _caller = caller;
        _dashboard = dashboard;
        _claims = claims;
        _seasons = seasons;
        _visibility = visibility;
        _recommendations = recommendations;
        _runs = runs;
        _jobs = jobs;
        _duplicates = duplicates;
        _merges = merges;
        _signups = signups;
    }

    [Description("The commissioner dashboard: a season's stage, counts and checklist of what is still to do; what waits for staff in every season, "
        + "most urgent first; the pending reschedule requests (each one's ID for decide_reschedule), the matches overdue to be "
        + "played with how many hours late, the seasons still to start that won't be public by the time their signups open, the counts, and staff's latest changes. "
        + "Commissioners and sysadmins.")]
    [ToolRoles(SiteRoles.Commissioner, SiteRoles.Sysadmin)]
    public async Task<CommissionerDashboardDto> GetCommissionerDashboard(
        [Description("The season's ID; left out, the running season, else the next to start, else the one that ended last.")] int? seasonID = null,
        CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        if (seasonID is int id && !await _visibility.CanSeeSeason(id, _caller.Viewer, ct))
            throw new ToolException($"There is no season {id}: list_seasons has their IDs.");
        return await _dashboard.GetAsync(seasonID, ct);
    }

    [Description("A player's signup for a season as staff see it: their team name, whether they will captain, whether they need drafting help, and every timeslot the season offers (its optionID) with whether they can play it. "
        + "A player with no signup yet gets the same with none checked: the form add_season_signup starts from. cannotSignUpAgain (with blockReason) says staff withdrew them and chose that they can't sign up again this season: add_season_signup or allow_season_signup lifts it. Times are league time (US Eastern), as /availability shows them (the site's signup form shows them in the viewer's own time zone). Commissioners and sysadmins.")]
    [ToolRoles(SiteRoles.Commissioner, SiteRoles.Sysadmin)]
    public async Task<StaffPlayerSignupDto> GetPlayerSignup(
        [Description("The player's user ID (search finds them by gamertag); they need a gamertag.")] int userID,
        [Description("The season's ID; left out, the next season to start, else the running one.")] int? seasonID = null,
        CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        var season = await StaffSeasons.SeasonOrDefault(_seasons, _visibility, _caller, seasonID, SeasonPurpose.Upcoming, ct);
        return StaffPlayerSignupDto.Of(await _signups.GetSignupForStaff(season, userID, 0, ct), await _signups.GetBlock(season, userID, ct));
    }

    [Description("The trades both captains agreed to, waiting for a commissioner or sysadmin in every season, the one waiting longest first: each one's ID "
        + "(for decide_trade), the two teams and players, and why it can't happen any more if so. Commissioners and sysadmins.")]
    [ToolRoles(SiteRoles.Commissioner, SiteRoles.Sysadmin)]
    public async Task<List<TradeDto>> ListWaitingTrades(CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        return await _trades.ListWaitingAsync(_caller.Me(), ct);
    }

    [Description("The possible duplicate users, as the claims page lists them: a placeholder (a gamertag from the archive) and another user (signed up, or a placeholder) "
        + "whose gamertags are close and whose seasons don't conflict, strongest match first, each with both users' IDs and seasons. merge_duplicate_user merges a pair, "
        + "dismiss_duplicate_user says it isn't one. Sysadmins.")]
    [ToolRoles(SiteRoles.Sysadmin)]
    public async Task<List<DuplicateSuggestionDto>> ListDuplicateUsers(
        [Description("How many pairs at most; default 50.")] int max = 50,
        CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        return await _duplicates.List(Math.Clamp(max, 1, 200), ct);
    }

    [Description("The merges of users, newest first, as the merges page lists them: each one's ID (for undo_user_merge), who was merged into whom, why, and whether it was undone. Sysadmins.")]
    [ToolRoles(SiteRoles.Sysadmin)]
    public async Task<PaginationResult<UserMergeDto>> ListUserMerges(
        [Description("The page, from 1; default 1.")] int page = 1,
        [Description("How many merges to a page; default 20.")] int pageSize = 20,
        CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        return await _merges.List(new PaginationFilter { PageNumber = page, PageSize = Math.Clamp(pageSize, 1, 100) }, ct);
    }

    [Description("The gamertag claims waiting for a decision: each one's ID (for decide_gamertag_claim), the gamertag, who claims it, the "
        + "season it was played in, and the user approving it would merge the placeholder into (mergeIntoUserID), if any. Sysadmins.")]
    [ToolRoles(SiteRoles.Sysadmin)]
    public async Task<List<GamertagClaimDto>> ListPendingGamertagClaims(
        [Description("Only claims of this kind: RosterMatch, SetGamertag, XuidLookup, UserClaim or DiscordMatch. Left out, every kind.")] string? kind = null,
        CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        GamertagClaimKind? only = null;
        if (kind is not null)
        {
            // By name only: Enum.TryParse would also take a number or "RosterMatch,SetGamertag", which it ORs into another kind
            var name = Enum.GetNames<GamertagClaimKind>().FirstOrDefault(n => string.Equals(n, kind.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new ToolException($"There is no kind {kind}: RosterMatch, SetGamertag, XuidLookup, UserClaim or DiscordMatch.");
            only = Enum.Parse<GamertagClaimKind>(name);
        }
        return await _claims.List(GamertagClaimStatus.Pending, only, ct);
    }

    [Description("A season's schedule recommendation, as the scheduler page shows it: whether one is being worked out (run_schedule_recommendation "
        + "starts one), and the latest worked out, with its ID (for apply_schedule_recommendation) and each match's suggested time. "
        + "Commissioners and sysadmins.")]
    [ToolRoles(SiteRoles.Commissioner, SiteRoles.Sysadmin)]
    public async Task<ScheduleRecommendationStatusDto> GetScheduleRecommendation(
        [Description("The season's ID; left out, the running season, else the next to start.")] int? seasonID = null,
        CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        var id = await StaffSeasons.SeasonOrDefault(_seasons, _visibility, _caller, seasonID, SeasonPurpose.Active, ct);
        return new ScheduleRecommendationStatusDto(id, await _runs.Status(id, ct), await _recommendations.Latest(id, ct));
    }

    [Description("The background jobs, as the jobs page lists them: each one's group and name (for run_job and set_job_paused), its state "
        + "(Scheduled, Paused, Off, Manual, OnDemand, Error, Blocked) and whether it's on. Sysadmins.")]
    [ToolRoles(SiteRoles.Sysadmin)]
    public async Task<List<JobSummaryDto>> ListJobs(CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        return await _jobs.List(ct);
    }
}
