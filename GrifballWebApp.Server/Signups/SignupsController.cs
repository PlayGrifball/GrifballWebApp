using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using GrifballWebApp.Application.Signups;
using GrifballWebApp.Server.Mcp;

namespace GrifballWebApp.Server.Signups;

/// <summary>A season's signups: the public list, and the signed-in player's own signup and its timeslots.</summary>
[ApiController]
public class SignupsController : ControllerBase
{
    private const string NotSignedIn = "You must be logged in to sign up for a season";

    private readonly SignupsService _signupsService;

    public SignupsController(SignupsService signupsService)
    {
        _signupsService = signupsService;
    }

    /// <summary>The season's signups, each by the name the app shows for the player (never their login name).</summary>
    [AllowAnonymous]
    [HttpGet("seasons/{seasonID:int}/signups", Name = "GetSignups")]
    [ProducesResponseType<List<SignupResponseDto>>(StatusCodes.Status200OK)]
    public Task<List<SignupResponseDto>> GetSignups([FromRoute] int seasonID, CancellationToken ct)
    {
        return _signupsService.GetSignups(seasonID: seasonID, ct);
    }

    /// <summary>The season's timeslots, checked where the signed-in player's signup has them, in their time zone (offset in minutes).</summary>
    [Authorize]
    [HttpGet("seasons/{seasonID:int}/signups/mine/timeslots", Name = "GetTimeslots")]
    [ProducesResponseType<TimeslotDto[]>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    public async Task<ActionResult<TimeslotDto[]>> GetTimeslots([FromRoute] int seasonID, [FromQuery] int offset, CancellationToken ct)
    {
        var userID = GetUserID();
        if (userID == 0)
            return this.UnauthorizedProblem(NotSignedIn);

        return await _signupsService.GetTimeslots(seasonID: seasonID, offset: offset, userID: userID, ct);
    }

    /// <summary>The signed-in player's signup for the season; 204 when they have none.</summary>
    [Authorize(Roles = "Player,Sysadmin")]
    [HttpGet("seasons/{seasonID:int}/signups/mine", Name = "GetSignup")]
    [ProducesResponseType<SignupResponseDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    public async Task<IActionResult> GetSignup([FromRoute] int seasonID, [FromQuery] int offset, CancellationToken ct)
    {
        var userID = GetUserID();
        if (userID == 0)
            return this.UnauthorizedProblem(NotSignedIn);

        return await _signupsService.GetSignup(seasonID: seasonID, offset: offset, userID: userID, ct) is { } signup ? Ok(signup) : NoContent();
    }

    /// <summary>Signs the signed-in player up for the season, or changes their signup.</summary>
    [Authorize(Roles = "Player,Sysadmin")]
    [HttpPost("seasons/{seasonID:int}/signups/mine", Name = "UpsertSignup")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
    public async Task<IActionResult> UpsertSignup([FromRoute] int seasonID, [FromBody] SignupBodyDto signup, CancellationToken ct)
    {
        var userID = GetUserID();
        if (userID == 0)
            return this.UnauthorizedProblem(NotSignedIn);

        // The signed-in player's own signup, for the season in the route
        var signupDto = new SignupRequestDto
        {
            SeasonID = seasonID,
            UserID = userID,
            TeamName = signup.TeamName,
            WillCaptain = signup.WillCaptain,
            RequiresAssistanceDrafting = signup.RequiresAssistanceDrafting,
            Timeslots = signup.Timeslots,
        };
        // Closed signups, no gamertag or a team name too long: refused by GlobalExceptionHandler as 400 ProblemDetails
        await _signupsService.UpsertSignup(signupDto, ct);
        return NoContent();
    }

    /// <summary>A player's signup as staff see it, for the form that adds or corrects it: theirs, or a blank one with the season's timeslots (offset in minutes).</summary>
    [Authorize(Roles = "Commissioner,Sysadmin")]
    [AllowAccessToken]
    [HttpGet("seasons/{seasonID:int}/signups/{userID:int}", Name = "GetSignupForStaff")]
    [ProducesResponseType<SignupResponseDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public Task<SignupResponseDto> GetSignupForStaff([FromRoute] int seasonID, [FromRoute] int userID, [FromQuery] int offset, CancellationToken ct)
        => _signupsService.GetSignupForStaff(seasonID, userID, offset, ct);

    /// <summary>Staff add a signup for a player with a gamertag, after signups close too; never for an imported season.</summary>
    [Authorize(Roles = "Commissioner,Sysadmin")]
    [AllowAccessToken]
    [HttpPost("seasons/{seasonID:int}/signups/{userID:int}/add", Name = "AddSignupByStaff")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> AddSignupByStaff([FromRoute] int seasonID, [FromRoute] int userID, [FromBody] SignupBodyDto signup, CancellationToken ct)
    {
        await _signupsService.AddSignupByStaff(StaffRequest(seasonID, userID, signup), ct);
        return NoContent();
    }

    /// <summary>Staff correct a player's signup (team name, will captain, needs drafting help, timeslots), after signups close too; never for an imported season.</summary>
    [Authorize(Roles = "Commissioner,Sysadmin")]
    [AllowAccessToken]
    [HttpPost("seasons/{seasonID:int}/signups/{userID:int}/change", Name = "ChangeSignupByStaff")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> ChangeSignupByStaff([FromRoute] int seasonID, [FromRoute] int userID, [FromBody] SignupBodyDto signup, CancellationToken ct)
    {
        await _signupsService.ChangeSignupByStaff(StaffRequest(seasonID, userID, signup), ct);
        return NoContent();
    }

    /// <summary>Staff withdraw a player's signup; refused, with the reason, for a player already on one of the season's teams (the roster change comes first) and for an imported season.</summary>
    [Authorize(Roles = "Commissioner,Sysadmin")]
    [AllowAccessToken]
    [HttpPost("seasons/{seasonID:int}/signups/{userID:int}/withdraw", Name = "WithdrawSignupByStaff")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> WithdrawSignupByStaff([FromRoute] int seasonID, [FromRoute] int userID, CancellationToken ct)
    {
        await _signupsService.WithdrawSignupByStaff(seasonID, userID, ct);
        return NoContent();
    }

    private static SignupRequestDto StaffRequest(int seasonID, int userID, SignupBodyDto signup) => new()
    {
        SeasonID = seasonID,
        UserID = userID,
        TeamName = signup.TeamName,
        WillCaptain = signup.WillCaptain,
        RequiresAssistanceDrafting = signup.RequiresAssistanceDrafting,
        Timeslots = signup.Timeslots,
    };

    private int GetUserID()
    {
        var userIDStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userIDStr == null)
            return 0;
        return int.TryParse(userIDStr, out var userID) ? userID : 0;
    }
}

/// <summary>A player's signup as the signup form sends it: whose and for which season are the server's (the signed-in
/// player, the route's season).</summary>
public class SignupBodyDto
{
    public string? TeamName { get; set; }
    public required bool WillCaptain { get; set; }
    public required bool RequiresAssistanceDrafting { get; set; }
    public TimeslotDto[] Timeslots { get; set; } = [];
}
