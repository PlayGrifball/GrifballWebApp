using System.ComponentModel;
using GrifballWebApp.Application.Seasons;

namespace GrifballWebApp.Application.Tools;

/// <summary>
/// The awards a season's players vote on (#885), read: which are open, who each may go to, and the caller's own choices. Theirs
/// alone, so only in private (<see cref="GrifTools.PrivateOnly"/>). Anyone signed in may ask; only a player on a team's roster votes (from the site or Discord).
/// </summary>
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
        + "votes or counts are shown.")]
    public async Task<MyAwardVotingDto> GetAwardVoting(
        [Description("The season's ID; left out, the running season, else the one that ended last.")] int? seasonID = null,
        CancellationToken ct = default)
    {
        if (_caller.InPublic)
            throw new ToolException("Your votes are yours alone, so they aren't shown in a channel: ask in a DM with the bot, or open the ballot on the site.");
        return await _voting.GetMineAsync(await StaffSeasons.SeasonOrDefault(_seasons, _visibility, _caller, seasonID, SeasonPurpose.Current, ct), _caller.Me(), ct);
    }
}
