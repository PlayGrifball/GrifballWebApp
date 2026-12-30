using GrifballWebApp.Application.Identity;
using GrifballWebApp.Application.Rules;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Server.Mcp;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GrifballWebApp.Server.Rules;

/// <summary>
/// A season's rules: everyone reads them once published; staff (commissioners and sysadmins) also read a draft, write, publish,
/// unpublish and copy them from another season. A season the caller may not see is a 404 (<c>SeasonVisibilityFilter</c>).
/// </summary>
[ApiController]
public class SeasonRulesController(SeasonRulesService rules) : ControllerBase
{
    private const string Staff = SiteRoles.Commissioner + "," + SiteRoles.Sysadmin;
    private const string ProblemJson = "application/problem+json";

    /// <summary>
    /// A season's rules: the published ones, and for staff a draft too. No rules to show is a 200 with no content, not a 404, so
    /// a season's page can say there are none yet.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("seasons/{seasonID:int}/rules", Name = "GetSeasonRules")]
    [ProducesResponseType<SeasonRulesDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, ProblemJson)]
    public Task<SeasonRulesDto> Get([FromRoute] int seasonID, CancellationToken ct)
        => rules.GetAsync(seasonID, SeasonVisibility.For(User) is SeasonViewer.Staff, ct);

    /// <summary>Saves a season's rules: a new draft, or the text over the rules there. Staff only.</summary>
    [Authorize(Roles = Staff)]
    [AllowAccessToken]
    [HttpPost("seasons/{seasonID:int}/rules", Name = "WriteSeasonRules")]
    [ProducesResponseType<SeasonRulesDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, ProblemJson)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)]
    public Task<SeasonRulesDto> Write([FromRoute] int seasonID, [FromBody] SaveSeasonRulesRequest request, CancellationToken ct)
        => rules.WriteAsync(seasonID, request.Content, request.Version, ct);

    /// <summary>Shows a season's rules to everyone. Staff only.</summary>
    [Authorize(Roles = Staff)]
    [AllowAccessToken]
    [HttpPost("seasons/{seasonID:int}/rules/publish", Name = "PublishSeasonRules")]
    [ProducesResponseType<SeasonRulesDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, ProblemJson)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)]
    public Task<SeasonRulesDto> Publish([FromRoute] int seasonID, [FromBody] SeasonRulesVersionRequest request, CancellationToken ct) => rules.PublishAsync(seasonID, true, request.Version, ct);

    /// <summary>Takes a season's rules back to a draft only staff see. Staff only.</summary>
    [Authorize(Roles = Staff)]
    [AllowAccessToken]
    [HttpPost("seasons/{seasonID:int}/rules/unpublish", Name = "UnpublishSeasonRules")]
    [ProducesResponseType<SeasonRulesDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, ProblemJson)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)]
    public Task<SeasonRulesDto> Unpublish([FromRoute] int seasonID, [FromBody] SeasonRulesVersionRequest request, CancellationToken ct) => rules.PublishAsync(seasonID, false, request.Version, ct);

    /// <summary>
    /// Starts a season's rules from another season's: a copy of the text as an unpublished draft, in place of any the season has.
    /// Editing one never changes the other. Staff only.
    /// </summary>
    [Authorize(Roles = Staff)]
    [AllowAccessToken]
    [HttpPost("seasons/{seasonID:int}/rules/copy", Name = "CopySeasonRules")]
    [ProducesResponseType<SeasonRulesDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, ProblemJson)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)]
    public Task<SeasonRulesDto> Copy([FromRoute] int seasonID, [FromBody] CopySeasonRulesRequest request, CancellationToken ct)
        => rules.CopyAsync(seasonID, request.FromSeasonID, request.Version, ct);
}
