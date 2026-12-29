using System.ComponentModel;
using GrifballWebApp.Application.Identity;
using GrifballWebApp.Application.Seasons;

namespace GrifballWebApp.Application.Tools;

/// <summary>
/// A season's awards as staff see them, read only (#885): the archive's and the ones staff gave, drafts too, and what the season's
/// leaders could be given. Commissioners and sysadmins; <see cref="CommissionerAwardTools"/> gives, changes and publishes them.
/// </summary>
[ToolRoles(SiteRoles.Commissioner, SiteRoles.Sysadmin)]
public class StaffAwardTools
{
    private readonly ToolCaller _caller;
    private readonly SeasonAwardService _awards;
    private readonly SeasonAwardVotingService _voting;
    private readonly SeasonService _seasons;
    private readonly SeasonVisibility _visibility;

    public StaffAwardTools(ToolCaller caller, SeasonAwardService awards, SeasonAwardVotingService voting, SeasonService seasons, SeasonVisibility visibility)
    {
        _caller = caller;
        _awards = awards;
        _voting = voting;
        _seasons = seasons;
        _visibility = visibility;
    }

    [Description("A season's awards as staff see them: the historical archive's and the ones staff gave, each with its winners (a player, a team, or "
        + "a player of a team) and whether it is published (a draft is seen by staff alone). Commissioners and sysadmins.")]
    public async Task<List<StaffSeasonAwardDto>> GetSeasonAwards(
        [Description("The season's ID; left out, the running season, else the one that ended last.")] int? seasonID = null,
        CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        return await _awards.GetAsync(await StaffSeasons.SeasonOrDefault(_seasons, _visibility, _caller, seasonID, SeasonPurpose.Current, ct), ct);
    }

    [Description("What a season's leaders could be given as awards: for each stat the season counts (regular season), its leaders under the "
        + "award name the league's past seasons gave for it, never a name made up. A stat the past awards never named has no suggestion. "
        + "Staff decide: give one with give_season_award. Commissioners and sysadmins.")]
    public async Task<List<SuggestedSeasonAwardDto>> SuggestSeasonAwards(
        [Description("The season's ID; left out, the running season, else the one that ended last.")] int? seasonID = null,
        CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        return await _awards.SuggestAsync(await StaffSeasons.SeasonOrDefault(_seasons, _visibility, _caller, seasonID, SeasonPurpose.Current, ct), ct);
    }

    [Description("A season's award voting as staff set it up: the awards the players vote on (a player or a team wins each), whether voting is open, closed "
        + "or not opened, and when it closes. Never a count: nobody sees one while voting is open, and nobody's vote is ever shown. Commissioners and sysadmins.")]
    public async Task<AwardVotingDto> GetSeasonAwardVoting(
        [Description("The season's ID; left out, the running season, else the one that ended last.")] int? seasonID = null,
        CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        return await _voting.GetAsync(await StaffSeasons.SeasonOrDefault(_seasons, _visibility, _caller, seasonID, SeasonPurpose.Current, ct), ct);
    }
}
