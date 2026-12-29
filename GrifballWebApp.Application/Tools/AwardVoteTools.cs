using System.ComponentModel;
using GrifballWebApp.Application.Identity;
using GrifballWebApp.Application.Seasons;

namespace GrifballWebApp.Application.Tools;

/// <summary>
/// The awards a season's players vote on (#885), read: which are open, who each may go to, and the caller's own choices. Theirs
/// alone, so only in private (<see cref="GrifTools.PrivateOnly"/>). Players, commissioners and sysadmins; only a player on a team's roster votes.
/// </summary>
[ToolRoles(SiteRoles.Player, SiteRoles.Commissioner, SiteRoles.Sysadmin)]
public class AwardVotingReadTools
{
    private readonly ToolCaller _caller;
    private readonly SeasonAwardVotingService _voting;
    private readonly SeasonService _seasons;
    private readonly SeasonVisibility _visibility;

    public AwardVotingReadTools(ToolCaller caller, SeasonAwardVotingService voting, SeasonService seasons, SeasonVisibility visibility)
    {
        _caller = caller;
        _voting = voting;
        _seasons = seasons;
        _visibility = visibility;
    }

    [Description("The awards open to the caller's vote in a season: whether voting is open and when it closes, whether the caller may vote (they are on a "
        + "team's roster of the season), and each award with the players or teams they may choose and who they chose. Their own choices only: nobody's "
        + "votes or counts are shown. Cast a vote with cast_award_vote.")]
    public async Task<MyAwardVotingDto> GetAwardVoting(
        [Description("The season's ID; left out, the running season, else the one that ended last.")] int? seasonID = null,
        CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        return await _voting.GetMineAsync(await StaffSeasons.SeasonOrDefault(_seasons, _visibility, _caller, seasonID, SeasonPurpose.Current, ct), _caller.Me(), ct);
    }
}

/// <summary>Casting the caller's own vote on a season's award (#885), as the voting page does. Players, commissioners and sysadmins; the season's rules decide who votes.</summary>
[ToolRoles(SiteRoles.Player, SiteRoles.Commissioner, SiteRoles.Sysadmin)]
public class AwardVoteTools
{
    private readonly ToolCaller _caller;
    private readonly SeasonAwardVotingService _voting;
    private readonly SeasonService _seasons;
    private readonly SeasonVisibility _visibility;

    public AwardVoteTools(ToolCaller caller, SeasonAwardVotingService voting, SeasonService seasons, SeasonVisibility visibility)
    {
        _caller = caller;
        _voting = voting;
        _seasons = seasons;
        _visibility = visibility;
    }

    [Description("Casts the caller's vote on an award a season's players are voting on, or changes it (one vote an award, until voting closes). "
        + "Only the season's players, those on a team's roster, vote. Give the player's userID, or the team's teamID for an award a team wins "
        + "(get_award_voting lists the open awards and who may be chosen).")]
    public async Task<string> CastAwardVote(
        [Description("The award's name, as get_award_voting gives it.")] string award,
        [Description("The player chosen, for an award a player wins.")] int? userID = null,
        [Description("The team chosen, for an award a team wins.")] int? teamID = null,
        [Description("The season's ID; left out, the running season, else the one that ended last.")] int? seasonID = null,
        CancellationToken ct = default)
    {
        _caller.RequireRolesOf();
        var id = await StaffSeasons.SeasonOrDefault(_seasons, _visibility, _caller, seasonID, SeasonPurpose.Current, ct);
        await _voting.CastAsync(id, _caller.Me(), new CastAwardVoteRequestDto { Award = award, UserID = userID, TeamID = teamID }, ct);
        return $"Your vote for {award.Trim()} is in. You can change it until voting closes.";
    }
}
