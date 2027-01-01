using System.Security.Claims;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Server.Mcp;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GrifballWebApp.Server.Seasons;

/// <summary>
/// The season's players voting on its awards (#885): staff set the awards up, open voting with a closing time and close it; the players on
/// the season's rosters vote. Nothing here answers a count, or who voted for whom.
/// </summary>
[ApiController]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
public class SeasonAwardVotingController : ControllerBase
{
    private readonly SeasonAwardVotingService _voting;

    public SeasonAwardVotingController(SeasonAwardVotingService voting)
    {
        _voting = voting;
    }

    /// <summary>The season's award voting as staff set it up: its awards, where it is and when it closes. Commissioners and sysadmins only.</summary>
    [Authorize(Roles = "Commissioner,Sysadmin")]
    [AllowAccessToken]
    [HttpGet("seasons/{seasonID:int}/awards/voting", Name = "GetSeasonAwardVoting")]
    [ProducesResponseType<AwardVotingDto>(StatusCodes.Status200OK)]
    public Task<AwardVotingDto> GetSeasonAwardVoting([FromRoute] int seasonID, CancellationToken ct) => _voting.GetAsync(seasonID, ct);

    /// <summary>Puts an award to the vote: a name, and whether a player or a team can win it. Before voting opens. Commissioners and sysadmins only.</summary>
    [Authorize(Roles = "Commissioner,Sysadmin")]
    [AllowAccessToken]
    [HttpPost("seasons/{seasonID:int}/awards/voting/awards", Name = "SetUpSeasonAwardVote")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> SetUpSeasonAwardVote([FromRoute] int seasonID, [FromBody] SetUpAwardVoteRequestDto award, CancellationToken ct)
    {
        await _voting.SetUpAsync(seasonID, award, ct);
        return NoContent();
    }

    /// <summary>Takes an award off the ballot, before voting opens. Commissioners and sysadmins only.</summary>
    [Authorize(Roles = "Commissioner,Sysadmin")]
    [AllowAccessToken]
    [HttpPost("seasons/{seasonID:int}/awards/voting/awards/remove", Name = "RemoveSeasonAwardVote")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> RemoveSeasonAwardVote([FromRoute] int seasonID, [FromQuery] string name, CancellationToken ct)
    {
        await _voting.RemoveAsync(seasonID, name, ct);
        return NoContent();
    }

    /// <summary>Opens voting on the awards set up, until a closing time (UTC). Commissioners and sysadmins only.</summary>
    [Authorize(Roles = "Commissioner,Sysadmin")]
    [AllowAccessToken]
    [HttpPost("seasons/{seasonID:int}/awards/voting/open", Name = "OpenSeasonAwardVoting")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> OpenSeasonAwardVoting([FromRoute] int seasonID, [FromBody] AwardVotingCloseRequestDto close, CancellationToken ct)
    {
        await _voting.OpenAsync(seasonID, close.ClosesAt, ct);
        return NoContent();
    }

    /// <summary>Changes when open voting closes. Commissioners and sysadmins only.</summary>
    [Authorize(Roles = "Commissioner,Sysadmin")]
    [AllowAccessToken]
    [HttpPost("seasons/{seasonID:int}/awards/voting/closes", Name = "ChangeSeasonAwardVotingClose")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> ChangeSeasonAwardVotingClose([FromRoute] int seasonID, [FromBody] AwardVotingCloseRequestDto close, CancellationToken ct)
    {
        await _voting.ChangeCloseAsync(seasonID, close.ClosesAt, ct);
        return NoContent();
    }

    /// <summary>
    /// Opens closed voting again until a closing time (UTC), keeping the votes. Announced winners must be confirmed: they stay shown until
    /// the new result is published. Commissioners and sysadmins only.
    /// </summary>
    [Authorize(Roles = "Commissioner,Sysadmin")]
    [AllowAccessToken]
    [HttpPost("seasons/{seasonID:int}/awards/voting/reopen", Name = "ReopenSeasonAwardVoting")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> ReopenSeasonAwardVoting([FromRoute] int seasonID, [FromBody] ReopenAwardVotingRequestDto reopen, CancellationToken ct)
    {
        await _voting.ReopenAsync(seasonID, reopen.ClosesAt, reopen.ConfirmAnnounced, ct);
        return NoContent();
    }

    /// <summary>Closes open voting now and counts it: the winners are drafts, for staff to publish. Commissioners and sysadmins only.</summary>
    [Authorize(Roles = "Commissioner,Sysadmin")]
    [AllowAccessToken]
    [HttpPost("seasons/{seasonID:int}/awards/voting/close", Name = "CloseSeasonAwardVoting")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> CloseSeasonAwardVoting([FromRoute] int seasonID, CancellationToken ct)
    {
        await _voting.CloseAsync(seasonID, ct);
        return NoContent();
    }

    /// <summary>The voting as the signed-in player sees it: whether it is open and they may vote, and while it is open its awards, who they may choose and their own choices.</summary>
    [Authorize]
    [AllowAccessToken]
    [HttpGet("seasons/{seasonID:int}/voting/mine", Name = "GetMyAwardVoting")]
    [ProducesResponseType<MyAwardVotingDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<MyAwardVotingDto>> GetMyAwardVoting([FromRoute] int seasonID, CancellationToken ct)
        => await _voting.GetMineAsync(seasonID, GetUserID(), ct);

    /// <summary>The signed-in player's vote on an award, or their changed vote; only the season's players (on a team's roster) vote, once an award.</summary>
    [Authorize]
    [AllowAccessToken]
    [HttpPost("seasons/{seasonID:int}/voting/mine", Name = "CastAwardVote")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> CastAwardVote([FromRoute] int seasonID, [FromBody] CastAwardVoteRequestDto vote, CancellationToken ct)
    {
        await _voting.CastAsync(seasonID, GetUserID(), vote, ct);
        return NoContent();
    }

    private int GetUserID() => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userID) ? userID : 0;
}
