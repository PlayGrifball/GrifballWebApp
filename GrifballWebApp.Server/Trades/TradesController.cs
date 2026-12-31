using System.Security.Claims;
using GrifballWebApp.Application.Identity;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Application.Trades;
using GrifballWebApp.Server.Mcp;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GrifballWebApp.Server.Trades;

/// <summary>Trades: offered and answered by the teams' captains, decided by staff. GlobalExceptionHandler answers the service's refusals.</summary>
[ApiController]
[Authorize]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, ProblemJson)]
public class TradesController(TradeService trades, SeasonVisibility visibility) : ControllerBase
{
    private const string ProblemJson = "application/problem+json";
    private const string NoSuchSeason = "There is no such season";

    private int Me => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!, System.Globalization.CultureInfo.InvariantCulture);

    private TradeViewer Viewer => new(User.Identity?.IsAuthenticated is true ? Me : null, SiteRoles.Staff.Any(User.IsInRole));

    /// <summary>A season's trades, newest first: the approved ones to anyone, the rest to staff and the two teams' captains.</summary>
    [AllowAnonymous]
    [HttpGet("seasons/{seasonID:int}/trades", Name = "GetSeasonTrades")]
    [ProducesResponseType<List<TradeDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, ProblemJson)]
    public async Task<ActionResult<List<TradeDto>>> GetSeasonTrades([FromRoute] int seasonID, CancellationToken ct)
        => await visibility.CanSeeSeason(seasonID, SeasonVisibility.For(User), ct)
            ? await trades.ListAsync(seasonID, Viewer, ct)
            : this.NotFoundProblem(NoSuchSeason);

    /// <summary>A team's trades, and for its captain the players to offer and ask for.</summary>
    [AllowAnonymous]
    [HttpGet("teams/{teamID:int}/trades", Name = "GetTeamTrades")]
    [ProducesResponseType<TeamTradesDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, ProblemJson)]
    public async Task<ActionResult<TeamTradesDto>> GetTeamTrades([FromRoute] int teamID, CancellationToken ct)
        => await visibility.CanSeeTeam(teamID, SeasonVisibility.For(User), ct) && await trades.TeamAsync(teamID, Viewer, ct) is { } team
            ? team
            : this.NotFoundProblem("There is no such team");

    /// <summary>A captain offers one of their players for another team's: a 201 with the trade's ID, at the season's trades.</summary>
    [HttpPost("seasons/{seasonID:int}/trades", Name = "OfferTrade")]
    [ProducesResponseType<TradeOfferedDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, ProblemJson)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, ProblemJson)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)]
    public async Task<IActionResult> OfferTrade([FromRoute] int seasonID, [FromBody] OfferTradeDto dto, CancellationToken ct)
        => CreatedAtRoute("GetSeasonTrades", new { seasonID }, new TradeOfferedDto(await trades.OfferAsync(seasonID, dto, Me, ct)));

    /// <summary>The other team's captain accepts or declines the offer.</summary>
    [HttpPost("trades/{tradeID:int}/answer", Name = "AnswerTrade")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, ProblemJson)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, ProblemJson)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)]
    public async Task<IActionResult> AnswerTrade([FromRoute] int tradeID, [FromBody] AnswerTradeDto dto, CancellationToken ct)
    {
        await trades.AnswerAsync(tradeID, dto.Accept, Me, ct);
        return NoContent();
    }

    /// <summary>The offering team's captain takes the offer back, until it is decided.</summary>
    [HttpPost("trades/{tradeID:int}/withdraw", Name = "WithdrawTrade")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, ProblemJson)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, ProblemJson)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)]
    public async Task<IActionResult> WithdrawTrade([FromRoute] int tradeID, CancellationToken ct)
    {
        await trades.WithdrawAsync(tradeID, Me, ct);
        return NoContent();
    }

    /// <summary>Approves an accepted trade, and both players change teams, or rejects it. Not by someone who is part of it.</summary>
    [HttpPost("trades/{tradeID:int}/decision", Name = "DecideTrade")]
    [Authorize(Roles = "Commissioner,Sysadmin")]
    [AllowAccessToken]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, ProblemJson)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, ProblemJson)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)]
    public async Task<IActionResult> DecideTrade([FromRoute] int tradeID, [FromBody] DecideTradeDto dto, CancellationToken ct)
    {
        await trades.DecideAsync(tradeID, dto, Me, ct);
        return NoContent();
    }

    /// <summary>The trades waiting for staff, in every season, the one waiting longest first.</summary>
    [HttpGet("trades/waiting", Name = "GetWaitingTrades")]
    [Authorize(Roles = "Commissioner,Sysadmin")]
    [AllowAccessToken]
    [ProducesResponseType<List<TradeDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, ProblemJson)]
    public Task<List<TradeDto>> GetWaitingTrades(CancellationToken ct) => trades.ListWaitingAsync(Me, ct);
}
