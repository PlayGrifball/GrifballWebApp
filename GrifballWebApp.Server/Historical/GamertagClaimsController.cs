using GrifballWebApp.Domain.Archive;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using GrifballWebApp.Application.Historical;
using GrifballWebApp.Infrastructure.HaloInfinite;
using GrifballWebApp.Infrastructure.Historical;
using GrifballWebApp.Server.Mcp;

namespace GrifballWebApp.Server.Historical;

/// <summary>
/// Gamertag claims (roster matches the import suggests, placeholders users claimed by setting a gamertag) and the
/// gamertag history they write: sysadmin only. Normal staff actions, same as the MCP tools (decide_gamertag_claim,
/// merge_duplicate_user): a token may call any of it, merges included (audited, and undone on the User Merges page).
/// </summary>
[ApiController]
[Authorize(Roles = "Sysadmin")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
public class GamertagClaimsController : ControllerBase
{
    private readonly GamertagClaimService _claims;
    private readonly XuidLookupService _lookups;
    private readonly XuidLookupSignal _signal;
    private readonly DuplicateSuggestionService? _duplicates;

    private readonly GamertagRefreshService? _refresh;

    public GamertagClaimsController(GamertagClaimService claims, XuidLookupService lookups, XuidLookupSignal signal, DuplicateSuggestionService? duplicates = null,
        GamertagRefreshService? refresh = null)
    {
        _refresh = refresh;
        _claims = claims;
        _lookups = lookups;
        _signal = signal;
        _duplicates = duplicates;
    }

    /// <summary>Placeholders that may be the same player as another user (close gamertags, seasons that don't conflict).</summary>
    [HttpGet("duplicate-suggestions", Name = "GetDuplicateSuggestions")]
    [AllowAccessToken]
    [ProducesResponseType<List<DuplicateSuggestionDto>>(StatusCodes.Status200OK)]
    public Task<List<DuplicateSuggestionDto>> DuplicateSuggestions([FromQuery] int max = 50, CancellationToken ct = default)
        => _duplicates!.List(max, ct);

    /// <summary>Merges a suggested placeholder into the other user (audited).</summary>
    [HttpPost("duplicate-suggestions/merge", Name = "MergeDuplicate")]
    [AllowAccessToken]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> MergeDuplicate([FromBody] DuplicatePairRequest request, CancellationToken ct)
    {
        await _duplicates!.Merge(request.SourceUserID, request.TargetUserID, ct);
        return NoContent();
    }

    /// <summary>The pair are different players: not suggested again.</summary>
    [HttpPost("duplicate-suggestions/dismiss", Name = "DismissDuplicate")]
    [AllowAccessToken]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> DismissDuplicate([FromBody] DuplicatePairRequest request, CancellationToken ct)
    {
        await _duplicates!.Dismiss(request.SourceUserID, request.TargetUserID, ct);
        return NoContent();
    }

    /// <summary>Looks up the XUIDs of import placeholders again (those not found or failed), in the background: the
    /// worker role runs them, throttled.</summary>
    [HttpPost("xuid-lookups/run", Name = "LookUpXuids")]
    [AllowAccessToken]
    [ProducesResponseType<XuidLookupStatusDto>(StatusCodes.Status202Accepted)]
    public async Task<ActionResult<XuidLookupStatusDto>> LookUpXuids(CancellationToken ct)
    {
        await _lookups.LookUpAgainAsync(ct);
        _signal.Notify();
        return Accepted(await _lookups.StatusAsync(ct));
    }

    /// <summary>The background XUID lookup's status.</summary>
    [HttpGet("xuid-lookups/status", Name = "GetXuidLookupStatus")]
    [AllowAccessToken]
    [ProducesResponseType<XuidLookupStatusDto>(StatusCodes.Status200OK)]
    public Task<XuidLookupStatusDto> XuidLookupStatus(CancellationToken ct) => _lookups.StatusAsync(ct);

    /// <summary>An Xbox account's past gamertags, by XUID or by its user's ID.</summary>
    [HttpGet("past-gamertags", Name = "GetPastGamertags")]
    [AllowAccessToken]
    [ProducesResponseType<PastGamertagsDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<PastGamertagsDto>> PastGamertags([FromQuery] long? xboxUserID, [FromQuery] int? userID, CancellationToken ct)
    {
        var result = await _claims.PastGamertags(xboxUserID, userID, ct);
        return result is null ? this.NotFoundProblem("There is no such Xbox account") : result;
    }

    /// <summary>Asks Halo now what gamertag an Xbox account has, by XUID or gamertag, and keeps the old one if it was renamed.</summary>
    [HttpPost("past-gamertags/check", Name = "CheckGamertag")]
    [AllowAccessToken]
    [ProducesResponseType<List<GamertagCheckDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public Task<List<GamertagCheckDto>> CheckGamertag([FromBody] CheckGamertagRequest request, CancellationToken ct)
        => _refresh!.CheckAsync(request.Account, ct);

    /// <summary>Removes a past gamertag entry that was added in error.</summary>
    [HttpPost("past-gamertags/{historyID:int}/remove", Name = "RemoveGamertagHistory")]
    [AllowAccessToken]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> RemoveGamertagHistory([FromRoute] int historyID, CancellationToken ct)
    {
        await _claims.RemoveHistory(historyID, ct);
        return NoContent();
    }

    /// <summary>Gamertag claims, pending by default, of one kind or (left out) every kind.</summary>
    [HttpGet("gamertag-claims", Name = "GetGamertagClaims")]
    [AllowAccessToken]
    [ProducesResponseType<List<GamertagClaimDto>>(StatusCodes.Status200OK)]
    public Task<List<GamertagClaimDto>> GetClaims([FromQuery] GamertagClaimStatus? status = GamertagClaimStatus.Pending, [FromQuery] GamertagClaimKind? kind = null,
        CancellationToken ct = default)
        => _claims.List(status, kind, ct);

    /// <summary>Records the gamertag as the Xbox account's and merges the placeholder into the account's user.</summary>
    [HttpPost("gamertag-claims/{claimID:int}/approve", Name = "ApproveGamertagClaim")]
    [AllowAccessToken]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> ApproveClaim([FromRoute] int claimID, CancellationToken ct)
    {
        await _claims.Approve(claimID, ct);
        return NoContent();
    }

    /// <summary>Rejects a gamertag claim, with an optional reason shown to the claimant.</summary>
    [HttpPost("gamertag-claims/{claimID:int}/reject", Name = "RejectGamertagClaim")]
    [AllowAccessToken]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> RejectClaim([FromRoute] int claimID, [FromBody] RejectGamertagClaimRequest? request, CancellationToken ct)
    {
        await _claims.Reject(claimID, request?.Reason, ct);
        return NoContent();
    }

    /// <summary>Takes a rejection back: the claim is pending again. 400 for a claim not rejected or whose placeholder is gone,
    /// 409 while another open claim is the same one.</summary>
    [HttpPost("gamertag-claims/{claimID:int}/reopen", Name = "ReopenGamertagClaim")]
    [AllowAccessToken]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<IActionResult> ReopenClaim([FromRoute] int claimID, CancellationToken ct)
    {
        await _claims.Reopen(claimID, ct);
        return NoContent();
    }

    /// <summary>Adds a gamertag an Xbox account is known to have had (a rename the app didn't see).</summary>
    [HttpPost("past-gamertags", Name = "AddGamertagHistory")]
    [AllowAccessToken]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> AddGamertagHistory([FromBody] AddGamertagHistoryRequest request, CancellationToken ct)
    {
        await _claims.AddHistory(request, ct);
        return NoContent();
    }
}

public class RejectGamertagClaimRequest
{
    /// <summary>Shown to the claimant.</summary>
    [System.ComponentModel.DataAnnotations.MaxLength(200)]
    public string? Reason { get; set; }
}
