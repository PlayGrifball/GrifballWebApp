using System.ComponentModel;
using GrifballWebApp.Application.Identity;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Application.Teams;
using GrifballWebApp.Domain.League;

namespace GrifballWebApp.Application.Tools;

/// <summary>
/// Staff's changes of a team's roster once its season has started, as the team page and /admin roster make them
/// (<see cref="RosterService"/>). A refusal of the service (on another team, the captain) is the answer.
/// </summary>
public class RosterTools(ToolCaller caller, SeasonVisibility visibility, RosterService rosters)
{
    private async Task<int> Team(int teamID, CancellationToken ct)
        => await visibility.CanSeeTeam(teamID, caller.Viewer, ct) ? teamID : throw new ToolException($"There is no team {teamID}: search finds teams by name.");

    [Description("Puts a player on a team's roster once its season has started, as the team page does. Not for a free agent or a substitute: they play "
        + "the matches they are needed for and are never on a roster. A trade is not this either. Commissioners and sysadmins.")]
    [ToolRoles(SiteRoles.Commissioner, SiteRoles.Sysadmin)]
    public async Task<string> AddPlayerToRoster(
        [Description("The team's ID.")] int teamID,
        [Description("The player's user ID.")] int userID,
        [Description("When they joined, in UTC (2026-11-20T20:00:00Z), for a player who has played for the team already: their games since then count for "
            + "it. No earlier than the season's start; left out, now.")] DateTime? joinedAt = null,
        CancellationToken ct = default)
    {
        caller.RequireRolesOf();
        await rosters.AddAsync(await Team(teamID, ct), userID, joinedAt, ct);
        return "The player is on the team.";
    }

    [Description("Takes a player off a team's roster once its season has started, as the team page does. Their games for the team still count for it. "
        + "The captain can't be taken off: change the captain first (change_team_captain). Commissioners and sysadmins.")]
    [ToolRoles(SiteRoles.Commissioner, SiteRoles.Sysadmin)]
    public async Task<string> RemovePlayerFromRoster(
        [Description("The team's ID.")] int teamID,
        [Description("The player's user ID.")] int userID,
        [Description("Why: quit (they quit the season early), banned, or removed (any other reason).")] string reason,
        CancellationToken ct = default)
    {
        caller.RequireRolesOf();
        var why = reason.Trim().ToLowerInvariant() switch
        {
            "quit" => RosterLeave.QuitSeasonEarly,
            "banned" => RosterLeave.Banned,
            "removed" => RosterLeave.RemovedByStaff,
            _ => throw new ToolException("Say why: quit, banned or removed."),
        };
        await rosters.RemoveAsync(await Team(teamID, ct), userID, why, ct);
        return "The player is off the team.";
    }

    [Description("Makes another of a team's players its captain once its season has started, as the team page does; the captain before stays on the team. "
        + "Commissioners and sysadmins.")]
    [ToolRoles(SiteRoles.Commissioner, SiteRoles.Sysadmin)]
    public async Task<string> ChangeTeamCaptain(
        [Description("The team's ID.")] int teamID,
        [Description("The new captain's user ID, one of the team's players.")] int userID,
        CancellationToken ct = default)
    {
        caller.RequireRolesOf();
        await rosters.ChangeCaptainAsync(await Team(teamID, ct), userID, ct);
        return "The team has a new captain.";
    }
}
