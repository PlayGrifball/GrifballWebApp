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

    /// <summary>Staff add a signup for a player with a gamertag, after signups close too, and lift a withdrawal that said they can't sign up again; never for an imported season. The player is sent a private Discord message where they can be.</summary>
    [Authorize(Roles = "Commissioner,Sysadmin")]
    [AllowAccessToken]
    [HttpPost("seasons/{seasonID:int}/signups/{userID:int}/add", Name = "AddSignupByStaff")]
    [ProducesResponseType<StaffSignupResultDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<StaffSignupResultDto> AddSignupByStaff([FromRoute] int seasonID, [FromRoute] int userID, [FromBody] SignupBodyDto signup, CancellationToken ct)
    {
        var block = await _signupsService.GetBlock(seasonID, userID, ct);
        var notice = await _signupsService.AddSignupByStaff(StaffRequest(seasonID, userID, signup), ct);
        return new StaffSignupResultDto { PlayerNotice = string.Join(" ", new[] { PlayerNotices.BlockLifted(block), PlayerNotices.Say(notice) }.Where(part => part.Length > 0)) };
    }

    /// <summary>Staff correct a player's signup (team name, will captain, needs drafting help, timeslots), after signups close too; never for an imported season. The player is told what changed, where they can be.</summary>
    [Authorize(Roles = "Commissioner,Sysadmin")]
    [AllowAccessToken]
    [HttpPost("seasons/{seasonID:int}/signups/{userID:int}/change", Name = "ChangeSignupByStaff")]
    [ProducesResponseType<StaffSignupResultDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<StaffSignupResultDto> ChangeSignupByStaff([FromRoute] int seasonID, [FromRoute] int userID, [FromBody] SignupBodyDto signup, CancellationToken ct)
        => ResultOf(await _signupsService.ChangeSignupByStaff(StaffRequest(seasonID, userID, signup), ct));

    /// <summary>Staff withdraw a player's signup, choosing whether the player can sign up again this season; refused, with the reason, for a player already on one of the season's teams (the roster change comes first) and for an imported season. The player is told, the choice included, where they can be.</summary>
    [Authorize(Roles = "Commissioner,Sysadmin")]
    [AllowAccessToken]
    [HttpPost("seasons/{seasonID:int}/signups/{userID:int}/withdraw", Name = "WithdrawSignupByStaff")]
    [ProducesResponseType<StaffSignupResultDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<StaffSignupResultDto> WithdrawSignupByStaff([FromRoute] int seasonID, [FromRoute] int userID, [FromBody] WithdrawSignupBodyDto body, CancellationToken ct)
        => ResultOf(await _signupsService.WithdrawSignupByStaff(seasonID, userID, body.CanSignUpAgain, body.Reason, ct));

    /// <summary>Staff let a player sign up for the season again, without adding a signup for them: a withdrawal that said they can't is lifted. The player is told where they can be.</summary>
    [Authorize(Roles = "Commissioner,Sysadmin")]
    [AllowAccessToken]
    [HttpPost("seasons/{seasonID:int}/signups/{userID:int}/allow", Name = "AllowSignupByStaff")]
    [ProducesResponseType<StaffSignupResultDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<StaffSignupResultDto> AllowSignupByStaff([FromRoute] int seasonID, [FromRoute] int userID, CancellationToken ct)
        => ResultOf(await _signupsService.AllowSignupAgain(seasonID, userID, ct));

    /// <summary>The players staff withdrew from the season and chose that they can't sign up again, newest first.</summary>
    [Authorize(Roles = "Commissioner,Sysadmin")]
    [AllowAccessToken]
    [HttpGet("seasons/{seasonID:int}/signups/withdrawn", Name = "GetWithdrawals")]
    [ProducesResponseType<List<SignupWithdrawalDto>>(StatusCodes.Status200OK)]
    public Task<List<SignupWithdrawalDto>> GetWithdrawals([FromRoute] int seasonID, CancellationToken ct)
        => _signupsService.GetWithdrawals(seasonID, ct);

    /// <summary>Whether the signed-in player can't sign up again for the season (staff withdrew them and chose so): the signup form says so in place of the form.</summary>
    [Authorize]
    [HttpGet("seasons/{seasonID:int}/signups/mine/status", Name = "GetSignupStatus")]
    [ProducesResponseType<SignupStatusDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    public async Task<ActionResult<SignupStatusDto>> GetSignupStatus([FromRoute] int seasonID, CancellationToken ct)
    {
        var userID = GetUserID();
        if (userID == 0)
            return this.UnauthorizedProblem(NotSignedIn);

        return await _signupsService.GetSignupStatus(seasonID, userID, ct);
    }

    private static StaffSignupResultDto ResultOf(PlayerNotice notice) => new() { PlayerNotice = PlayerNotices.Say(notice) };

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

/// <summary>How staff withdraw a player's signup: whether the player can sign up again this season. The caller chooses: no default.</summary>
public class WithdrawSignupBodyDto
{
    public required bool CanSignUpAgain { get; set; }

    /// <summary>Why, for the player to see (and staff): at most 300 characters, refused when longer; none when staff give none.</summary>
    public string? Reason { get; set; }
}

/// <summary>What staff are told after changing a player's signup: whether the player was sent a message, and why not.</summary>
public class StaffSignupResultDto
{
    /// <summary>"They were sent a Discord message.", or why they weren't told; empty when nothing changed.</summary>
    public required string PlayerNotice { get; set; }
}
