using GrifballWebApp.Application.Historical;
using GrifballWebApp.Application.Seasons;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GrifballWebApp.Server.Historical;

/// <summary>Where what a page shows came from (the archive's sheets and cells): everyone's, as the pages are.</summary>
[ApiController]
[AllowAnonymous]
public class PageSourcesController : ControllerBase
{
    /// <summary>
    /// The sheets and cells behind a page: <paramref name="page"/> is which kind and <paramref name="key"/> its ID (a Halo
    /// match's GUID), a page of rows at a time (at most <see cref="HistoricalProvenanceService.MaxRows"/>; a
    /// <paramref name="take"/> of 0 only counts them). A season not announced yet is staff's alone.
    /// </summary>
    [HttpGet("sources/{page}/{key}", Name = "GetPageSources")]
    [ProducesResponseType<PageSourcesDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<PageSourcesDto>> Get([FromRoute] SourcePage page, [FromRoute] string key,
        [FromServices] HistoricalProvenanceService provenance, CancellationToken ct, [FromQuery] int skip = 0, [FromQuery] int take = 100)
    {
        var sources = await provenance.ForPage(page, key, SeasonVisibility.For(User), skip, take, ct);
        return sources is null ? this.NotFoundProblem("There is no such page") : sources;
    }
}
