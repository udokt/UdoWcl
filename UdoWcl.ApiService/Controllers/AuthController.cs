using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.IdentityModel.Tokens.Jwt;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Services;

namespace UdoWcl.ApiService.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AuthController(IAuthService authService) : ControllerBase
{
    // ── OTP ──────────────────────────────────────────────────────────────────

    /// <summary>Send OTP to a Greek mobile number. Purpose: MemberRegister | MemberLogin.</summary>
    [HttpPost("otp/send")]
    [EnableRateLimiting("otp")]
    public async Task<ActionResult<ApiResponse<string>>> SendOtp(SendOtpRequest request)
    {
        try
        {
            await authService.SendOtpAsync(request.MobileNumber, request.Purpose);
            return Ok(ApiResponse<string>.Ok("OtpSent"));
        }
        catch (OtpRateLimitedException)
        {
            return StatusCode(429, ApiResponse<string>.Fail("TooManyRequests"));
        }
        catch (OtpDeliveryFailedException)
        {
            return StatusCode(502, ApiResponse<string>.Fail("OtpDeliveryFailed"));
        }
    }

    /// <summary>
    /// Verify OTP.  
    /// For <c>MemberLogin</c> also pass <c>companyId</c> query param to get a JWT.
    /// </summary>
    [HttpPost("otp/verify")]
    [EnableRateLimiting("otp")]
    public async Task<ActionResult<ApiResponse<string>>> VerifyOtp(
        VerifyOtpRequest request, [FromQuery] int? companyId)
    {
        var (valid, error) = await authService.VerifyOtpAsync(
            request.MobileNumber, request.OtpCode, request.Purpose);

        if (error == "TooManyRequests")
            return StatusCode(429, ApiResponse<string>.Fail(error));
        if (!valid)
            return Unauthorized(ApiResponse<string>.Fail(error ?? "InvalidOtp"));

        return Ok(ApiResponse<string>.Ok("OtpVerified"));
    }

    // ── Member login ──────────────────────────────────────────────────────────

    // ─── Member exists ─────────────────────────────────────────────────────────────────────────

    /// <summary>Check whether an active member with the given mobile exists for a company (no auth required).</summary>
    [HttpGet("member-exists")]
    [EnableRateLimiting("member-exists")]
    public async Task<ActionResult<ApiResponse<bool>>> MemberExists([FromQuery] int companyId, [FromQuery] string mobile)
    {
        var exists = await authService.MemberExistsAsync(companyId, mobile);
        return Ok(ApiResponse<bool>.Ok(exists));
    }

    /// <summary>
    /// Exchange a verified OTP for a member JWT.  
    /// Call this immediately after a successful <c>otp/verify</c> with purpose MemberLogin.
    /// </summary>
    [HttpPost("member/login")]
    [EnableRateLimiting("otp-consume")]
    public async Task<ActionResult<ApiResponse<MemberAuthResponse>>> MemberLogin(
        [FromQuery][Required] int companyId,
        [FromBody] VerifyOtpRequest request)
    {
        // OTP is verified and atomically consumed inside MemberLoginAsync — a JWT is
        // never issued without valid, unused, non-expired OTP proof for this mobile number.
        var (data, error) = await authService.MemberLoginAsync(companyId, request.MobileNumber, request.OtpCode);
        if (error == "TooManyRequests")
            return StatusCode(429, ApiResponse<MemberAuthResponse>.Fail(error));
        if (data is null)
            return Unauthorized(ApiResponse<MemberAuthResponse>.Fail(error ?? "MemberNotFound"));

        return Ok(ApiResponse<MemberAuthResponse>.Ok(data));
    }

    /// <summary>Refresh a member access token using a refresh token.</summary>
    [HttpPost("member/refresh")]
    public async Task<ActionResult<ApiResponse<MemberAuthResponse>>> RefreshMember(
        [FromBody] RefreshTokenRequest request)
    {
        var result = await authService.RefreshMemberTokenAsync(request.RefreshToken);
        if (result is null)
            return Unauthorized(ApiResponse<MemberAuthResponse>.Fail("InvalidRefreshToken"));
        return Ok(ApiResponse<MemberAuthResponse>.Ok(result));
    }

    // ── Operator login ────────────────────────────────────────────────────────

    /// <summary>Email + password login for Operators and PlatformAdmins.</summary>
    [HttpPost("operator/login")]
    public async Task<ActionResult<ApiResponse<AuthTokenResponse>>> OperatorLogin(
        OperatorLoginRequest request)
    {
        var result = await authService.OperatorLoginAsync(request);
        if (result is null)
            return Unauthorized(ApiResponse<AuthTokenResponse>.Fail("InvalidCredentials"));
        return Ok(ApiResponse<AuthTokenResponse>.Ok(result));
    }

    /// <summary>Refresh an operator access token using a refresh token.</summary>
    [HttpPost("operator/refresh")]
    public async Task<ActionResult<ApiResponse<AuthTokenResponse>>> RefreshOperator(
        [FromBody] RefreshTokenRequest request)
    {
        var result = await authService.RefreshOperatorTokenAsync(request.RefreshToken);
        if (result is null)
            return Unauthorized(ApiResponse<AuthTokenResponse>.Fail("InvalidRefreshToken"));
        return Ok(ApiResponse<AuthTokenResponse>.Ok(result));
    }

    // ── Password management ───────────────────────────────────────────────────

    /// <summary>Request a password-reset link (forgot password).</summary>
    [HttpPost("operator/forgot-password")]
    public async Task<ActionResult<ApiResponse<string>>> ForgotPassword(ForgotPasswordRequest request)
    {
        await authService.ForgotPasswordAsync(request.Email);
        // Always return success to avoid email enumeration
        return Ok(ApiResponse<string>.Ok("IfAccountExistsResetEmailWillBeSent"));
    }

    /// <summary>Set a new password using a reset/invite token.</summary>
    [HttpPost("operator/set-password")]
    public async Task<ActionResult<ApiResponse<string>>> SetPassword(SetPasswordRequest request)
    {
        var (success, error) = await authService.SetPasswordAsync(request);
        if (!success)
            return BadRequest(ApiResponse<string>.Fail(error ?? "SetPasswordFailed"));
        return Ok(ApiResponse<string>.Ok("PasswordSet"));
    }

    /// <summary>Authenticated operator changes their own password.</summary>
    [Authorize(Policy = "OperatorPolicy")]
    [HttpPost("operator/change-password")]
    public async Task<ActionResult<ApiResponse<string>>> ChangePassword(ChangePasswordRequest request)
    {
        var userId = User.FindFirstValue(JwtRegisteredClaimNames.Sub) ?? User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var (success, error) = await authService.ChangePasswordAsync(userId, request);
        if (!success)
            return BadRequest(ApiResponse<string>.Fail(error ?? "ChangePasswordFailed"));
        return Ok(ApiResponse<string>.Ok("PasswordChanged"));
    }

    /// <summary>Logout operator and revoke all refresh tokens for the current user.</summary>
    [Authorize(Policy = "OperatorPolicy")]
    [HttpPost("operator/logout")]
    public async Task<ActionResult<ApiResponse<string>>> OperatorLogout()
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        await authService.LogoutOperatorAsync(userId);
        return Ok(ApiResponse<string>.Ok("LoggedOut"));
    }

    /// <summary>Logout member. Revokes only the caller-supplied refresh token if provided, otherwise all sessions for the member.</summary>
    [Authorize(Policy = "MemberPolicy")]
    [HttpPost("member/logout")]
    public async Task<ActionResult<ApiResponse<string>>> MemberLogout([FromBody] MemberLogoutRequest? request = null)
    {
        var memberIdClaim = User.FindFirstValue(JwtRegisteredClaimNames.Sub) ?? User.FindFirstValue("memberId");
        if (!int.TryParse(memberIdClaim, out var memberId))
            return BadRequest(ApiResponse<string>.Fail("InvalidMemberClaim"));
        await authService.LogoutMemberAsync(memberId, request?.RefreshToken);
        return Ok(ApiResponse<string>.Ok("LoggedOut"));
    }
}

