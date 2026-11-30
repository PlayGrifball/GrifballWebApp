using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using GrifballWebApp.Infrastructure.Excel;
using GrifballWebApp.Server.Mcp;

namespace GrifballWebApp.Server.Excel;

[ApiController]
[Authorize(Roles = "Commissioner,Sysadmin")]
[AllowAccessToken]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
public class ExcelController : ControllerBase
{
    private readonly ExcelService _e;
    public ExcelController(ExcelService e)
    {
        _e = e;
    }

    /// <summary>The default Excel sheet to export matches to. Commissioners and sysadmins only.</summary>
    [HttpGet("sheets/default", Name = "DefaultSheetInfo")]
    [ProducesResponseType<SheetDto[]>(StatusCodes.Status200OK)]
    public IActionResult DefaultSheetInfo()
    {
        return Ok(_e.GetDefaultInfo().Select(SheetDto.From).ToArray());
    }

    /// <summary>Appends one match to the given sheet. Commissioners and sysadmins only.</summary>
    [HttpPost("matches/{matchID:guid}/append-to-sheet", Name = "AppendMatch")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> AppendMatch([FromRoute] Guid matchID, [FromBody] SheetDto sheet)
    {
        return await _e.AppendMatch(sheet.ToInfo(), matchID)
            ? NoContent()
            : this.NotFoundProblem("Nothing was written: the match has no team stats to add.");
    }
}
