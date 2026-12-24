using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Services;

namespace UdoWcl.ApiService.Controllers;

/// <summary>
/// Public endpoints for the member profile-completion flow (/join/{token} page).
/// The GET and POST /complete are intentionally unauthenticated.
/// The POST /{memberId}/profile-link resend requires an operator token.
/// </summary>
[ApiController]
public class ProfileController(IProfileTokenService profileTokenService) : ControllerBase
{
    // ── Public ──────────────────────────────────────────────────────────────

    /// <summary>Return token info for the profile-completion page.</summary>
    [AllowAnonymous]
    [HttpGet("api/profile/{token:guid}")]
    public async Task<ActionResult<ApiResponse<ProfileTokenInfoDto>>> GetInfo(Guid token)
    {
        var info = await profileTokenService.GetInfoAsync(token);
        if (info is null)
            return NotFound(ApiResponse<ProfileTokenInfoDto>.Fail("TokenInvalidOrAlreadyUsed"));
        return Ok(ApiResponse<ProfileTokenInfoDto>.Ok(info));
    }

    /// <summary>Submit the completed profile form.</summary>
    [AllowAnonymous]
    [HttpPost("api/profile/{token:guid}/complete")]
    public async Task<ActionResult<ApiResponse<object>>> Complete(Guid token, CompleteProfileRequest request)
    {
        var (success, error) = await profileTokenService.CompleteAsync(token, request);
        if (!success)
            return BadRequest(ApiResponse<object>.Fail(error ?? "Unknown"));
        return Ok(ApiResponse<object>.Ok(null));
    }

    // ── Authorized (Operator / PlatformAdmin) ────────────────────────────────

    /// <summary>Create or resend a profile-completion SMS for a specific member.</summary>
    [Authorize(Roles = "PlatformAdmin,Operator,CashierPos")]
    [HttpPost("api/companies/{companyId:int}/members/{memberId:int}/profile-link")]
    public async Task<ActionResult<ApiResponse<object>>> ResendProfileLink(int companyId, int memberId)
    {
        var token = await profileTokenService.CreateAndSendAsync(memberId, companyId);
        return Ok(ApiResponse<object>.Ok(new { token }));
    }
}
