using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Server.Mcp;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GrifballWebApp.Server.Seasons;

/// <summary>
/// The awards staff give a season (#885): prepared as drafts only they see, then published to the season's page and the winners'
/// profiles. Commissioners and sysadmins only; the published awards are part of the season's summary for everyone.
/// </summary>
[ApiController]
[Authorize(Roles = "Commissioner,Sysadmin")]
[AllowAccessToken]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
public class SeasonAwardsController : ControllerBase
{
    private readonly SeasonAwardService _awards;

    public SeasonAwardsController(SeasonAwardService awards)
    {
        _awards = awards;
    }

    /// <summary>The season's awards as staff see them: the archive's and the ones staff gave, drafts too, with which are published.</summary>
    [HttpGet("seasons/{seasonID:int}/awards/staff", Name = "GetStaffSeasonAwards")]
    [ProducesResponseType<List<StaffSeasonAwardDto>>(StatusCodes.Status200OK)]
    public Task<List<StaffSeasonAwardDto>> GetStaffSeasonAwards([FromRoute] int seasonID, CancellationToken ct)
        => _awards.GetAsync(seasonID, ct);

    /// <summary>
    /// What the season's leaders could be given: for each stat the season counts, its leaders under the award name the league's past
    /// seasons used for it. A stat the past awards never named has none. Staff decide what is given.
    /// </summary>
    [HttpGet("seasons/{seasonID:int}/awards/suggestions", Name = "GetSuggestedSeasonAwards")]
    [ProducesResponseType<List<SuggestedSeasonAwardDto>>(StatusCodes.Status200OK)]
    public Task<List<SuggestedSeasonAwardDto>> GetSuggestedSeasonAwards([FromRoute] int seasonID, CancellationToken ct)
        => _awards.SuggestAsync(seasonID, ct);

    /// <summary>Gives the season an award, as a draft: a name and its winners (a player, a team, or a player of a team).</summary>
    [HttpPost("seasons/{seasonID:int}/awards", Name = "GiveSeasonAward")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> GiveSeasonAward([FromRoute] int seasonID, [FromBody] SeasonAwardRequestDto award, CancellationToken ct)
    {
        await _awards.GiveAsync(seasonID, award, ct);
        return NoContent();
    }

    /// <summary>Changes an award staff gave: its name and winners, in their order. It stays as published as it was.</summary>
    /// <param name="seasonID">The season.</param>
    /// <param name="name">The award's name now.</param>
    /// <param name="award">What it is to be.</param>
    /// <param name="ct">Canceled when the caller goes away.</param>
    [HttpPost("seasons/{seasonID:int}/awards/change", Name = "ChangeSeasonAward")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> ChangeSeasonAward([FromRoute] int seasonID, [FromQuery] string name, [FromBody] SeasonAwardRequestDto award, CancellationToken ct)
    {
        await _awards.ChangeAsync(seasonID, name, award, ct);
        return NoContent();
    }

    /// <summary>Takes an award staff gave away, with all its winners.</summary>
    /// <param name="seasonID">The season.</param>
    /// <param name="name">The award's name.</param>
    /// <param name="ct">Canceled when the caller goes away.</param>
    [HttpPost("seasons/{seasonID:int}/awards/remove", Name = "RemoveSeasonAward")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> RemoveSeasonAward([FromRoute] int seasonID, [FromQuery] string name, CancellationToken ct)
    {
        await _awards.RemoveAsync(seasonID, name, ct);
        return NoContent();
    }

    /// <summary>Sets the order of the awards staff gave: those named first, in this order.</summary>
    [HttpPost("seasons/{seasonID:int}/awards/order", Name = "ArrangeSeasonAwards")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> ArrangeSeasonAwards([FromRoute] int seasonID, [FromBody] SeasonAwardNamesDto order, CancellationToken ct)
    {
        await _awards.ArrangeAsync(seasonID, order.Names, ct);
        return NoContent();
    }

    /// <summary>Publishes the drafts named (all of them when none are) to the season's page and the winners' profiles, and tells Discord.</summary>
    [HttpPost("seasons/{seasonID:int}/awards/publish", Name = "PublishSeasonAwards")]
    [ProducesResponseType<SeasonAwardsChangedDto>(StatusCodes.Status200OK)]
    public async Task<SeasonAwardsChangedDto> PublishSeasonAwards([FromRoute] int seasonID, [FromBody] SeasonAwardNamesDto awards, CancellationToken ct)
        => new() { Names = await _awards.PublishAsync(seasonID, awards.Names, ct) };

    /// <summary>Takes the published awards named (all of staff's when none are) back to drafts: only staff see them again.</summary>
    [HttpPost("seasons/{seasonID:int}/awards/withdraw", Name = "WithdrawSeasonAwards")]
    [ProducesResponseType<SeasonAwardsChangedDto>(StatusCodes.Status200OK)]
    public async Task<SeasonAwardsChangedDto> WithdrawSeasonAwards([FromRoute] int seasonID, [FromBody] SeasonAwardNamesDto awards, CancellationToken ct)
        => new() { Names = await _awards.WithdrawAsync(seasonID, awards.Names, ct) };
}
