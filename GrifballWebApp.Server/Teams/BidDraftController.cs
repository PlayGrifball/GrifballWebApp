using System.Globalization;
using System.Security.Claims;
using GrifballWebApp.Application.Draft;
using GrifballWebApp.Server.Mcp;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GrifballWebApp.Server.Teams;

/// <summary>
/// A season's bid draft: how it is drafted and the rules, the teams' money, the players' values, the board and the bids. Its pages hear of every change
/// through the draft's live topic, which comes with the board.
/// </summary>
[ApiController]
public class BidDraftController(BidDraftService bids) : ControllerBase
{
    /// <summary>How the season is drafted, and a bid draft's rules (the defaults until set).</summary>
    [AllowAnonymous]
    [HttpGet("seasons/{seasonID:int}/draft/settings", Name = "GetDraftSettings")]
    [ProducesResponseType<DraftSettingsDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> GetDraftSettings([FromRoute] int seasonID, CancellationToken ct)
        => await bids.SettingsAsync(seasonID, ct) is { } settings ? Ok(settings) : this.NotFoundProblem(Seasons.SeasonVisibilityFilter.NoSuchSeason);

    /// <summary>Chooses how the season is drafted (until its draft starts) and sets a bid draft's rules (while the captains are unlocked).</summary>
    [Authorize(Roles = "Commissioner,Sysadmin")]
    [AllowAccessToken]
    [HttpPost("seasons/{seasonID:int}/draft/settings", Name = "SetDraftSettings")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    public async Task<IActionResult> SetDraftSettings([FromRoute] int seasonID, [FromBody] DraftSettingsDto settings, CancellationToken ct)
    {
        await bids.SetSettingsAsync(seasonID, settings, ct);
        return NoContent();
    }

    /// <summary>The bid draft's board: the teams' money and the players still up; a 204 for a season drafted in turns.</summary>
    [AllowAnonymous]
    [HttpGet("seasons/{seasonID:int}/draft/bids", Name = "GetBidDraft")]
    [ProducesResponseType<BidDraftDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> GetBidDraft([FromRoute] int seasonID, CancellationToken ct)
        => await bids.BoardAsync(seasonID, ct) is { } board ? Ok(board) : NoContent();

    /// <summary>Sets teams' money (null: the season's amount), never less than a team has spent and bid; only while the captains are unlocked.</summary>
    [Authorize(Roles = "Commissioner,Sysadmin")]
    [AllowAccessToken]
    [HttpPost("seasons/{seasonID:int}/draft/money", Name = "SetTeamMoney")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    public async Task<IActionResult> SetTeamMoney([FromRoute] int seasonID, [FromBody] List<TeamMoneyDto> money, CancellationToken ct)
    {
        await bids.SetMoneyAsync(seasonID, money, ct);
        return NoContent();
    }

    /// <summary>Sets what players are worth: the lowest bid on them.</summary>
    [Authorize(Roles = "Commissioner,Sysadmin")]
    [AllowAccessToken]
    [HttpPost("seasons/{seasonID:int}/draft/values", Name = "SetPlayerValues")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    public async Task<IActionResult> SetPlayerValues([FromRoute] int seasonID, [FromBody] List<PlayerValueDto> values, CancellationToken ct)
    {
        await bids.SetValuesAsync(seasonID, values, ct);
        return NoContent();
    }

    /// <summary>What was paid in the league's last bid draft for the players with no value yet and the value that makes, and what the captains had to spend then; a 204 when there was none.</summary>
    [Authorize(Roles = "Commissioner,Sysadmin")]
    [AllowAccessToken]
    [HttpGet("seasons/{seasonID:int}/draft/last", Name = "GetLastBidDraft")]
    [ProducesResponseType<LastBidDraftDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    public async Task<IActionResult> GetLastBidDraft([FromRoute] int seasonID, CancellationToken ct)
        => await bids.LastBidDraftAsync(seasonID, ct) is { } last ? Ok(last) : NoContent();

    /// <summary>A bid on a player, by a captain for their own team or by staff for a captain.</summary>
    [Authorize(Roles = "Commissioner,Sysadmin,Player")]
    [HttpPost("seasons/{seasonID:int}/draft/bids", Name = "PlaceBid")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    public async Task<IActionResult> PlaceBid([FromRoute] int seasonID, [FromBody] PlaceBidDto bid, CancellationToken ct)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), NumberStyles.None, CultureInfo.InvariantCulture, out var userID))
            return this.UnauthorizedProblem("You must be logged in to bid");
        await bids.BidAsync(seasonID, bid, userID, ct);
        return NoContent();
    }

    /// <summary>Takes the highest bid on a player away: no bid on them then.</summary>
    [Authorize(Roles = "Commissioner,Sysadmin")]
    [AllowAccessToken]
    [HttpPost("seasons/{seasonID:int}/draft/bids/remove", Name = "RemoveBid")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    public async Task<IActionResult> RemoveBid([FromRoute] int seasonID, [FromBody] RemoveBidDto dto, CancellationToken ct)
    {
        await bids.RemoveBidAsync(seasonID, dto.PersonID, ct);
        return NoContent();
    }

    /// <summary>Ends the bidding: the captains pick the players left in turn. Refused while a bid is open.</summary>
    [Authorize(Roles = "Commissioner,Sysadmin")]
    [AllowAccessToken]
    [HttpPost("seasons/{seasonID:int}/draft/bidding/end", Name = "EndBidding")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    public async Task<IActionResult> EndBidding([FromRoute] int seasonID, CancellationToken ct)
    {
        await bids.EndBiddingAsync(seasonID, ended: true, ct);
        return NoContent();
    }

    /// <summary>Opens the bidding again after it was ended.</summary>
    [Authorize(Roles = "Commissioner,Sysadmin")]
    [AllowAccessToken]
    [HttpPost("seasons/{seasonID:int}/draft/bidding/reopen", Name = "ReopenBidding")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    public async Task<IActionResult> ReopenBidding([FromRoute] int seasonID, CancellationToken ct)
    {
        await bids.EndBiddingAsync(seasonID, ended: false, ct);
        return NoContent();
    }
}
