using GrifballWebApp.Application.Database;
using GrifballWebApp.Domain.Players;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using GrifballWebApp.Application.Profile;

namespace GrifballWebApp.Server.Profile;

[ApiController]
public class ProfileController : ControllerBase
{
    private readonly IApplicationDbContext _context;
    private readonly ProfileStatsService _profiles;
    private readonly ProfileCommendationsService _commendations;

    public ProfileController(IApplicationDbContext context, ProfileStatsService profiles, ProfileCommendationsService commendations)
    {
        _context = context;
        _profiles = profiles;
        _commendations = commendations;
    }

    /// <summary>A player's current gamertag.</summary>
    [AllowAnonymous]
    [HttpGet("users/{userID:int}/gamertag", Name = "GetGamertag")]
    [ProducesResponseType<ProfileDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<ProfileDto>> GetGamertag([FromRoute] int userID, CancellationToken ct)
    {
        var profile = await _context.Users
            .Where(x => x.Id == userID)
            .Select(x => new ProfileDto()
            {
                Gamertag = x.XboxUser!.Gamertag
            })
            .FirstOrDefaultAsync(ct);
        return profile is null ? this.NotFoundProblem(ApiProblems.NoSuchUser) : profile;
    }

    /// <summary>A player's profile stats.</summary>
    [AllowAnonymous]
    [HttpGet("users/{userID:int}/stats", Name = "GetProfileStats")]
    [ProducesResponseType<ProfileStatsDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<ProfileStatsDto>> GetProfileStats([FromRoute] int userID, CancellationToken ct)
    {
        var profile = await _profiles.GetAsync(userID, ct);
        if (profile is null)
            return this.NotFoundProblem(ApiProblems.NoSuchUser);
        return profile;
    }

    /// <summary>The player's most earned Halo Infinite medals; empty for an unknown user or one with no Xbox account.</summary>
    [AllowAnonymous]
    [HttpGet("users/{userID:int}/commendations", Name = "GetCommendations")]
    [ProducesResponseType<ProfileCommendationsDto>(StatusCodes.Status200OK)]
    public Task<ProfileCommendationsDto> GetCommendations([FromRoute] int userID, [FromQuery] int top = ProfileCommendationsService.DefaultTop, CancellationToken ct = default)
    {
        return _commendations.GetAsync(userID, top, ct);
    }
}
