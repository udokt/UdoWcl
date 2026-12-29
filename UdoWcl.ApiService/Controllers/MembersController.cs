using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Services;

namespace UdoWcl.ApiService.Controllers;

[ApiController]
[Route("api/companies/{companyId:int}/[controller]")]
[Authorize(Roles = "PlatformAdmin,Operator,CashierPos,Member")]
public class MembersController(
    IMemberService memberService,
    ICampaignService campaignService,
    IAuthService authService,
    IConsentService consentService) : ControllerBase
{
    /// <summary>
    /// Get members for a company (paged, with optional search/status/source/category/registration-store/purchase-store
    /// filters and <c>sort</c> = newest | points | name). Staff directory: PlatformAdmin, or an Operator of this company.
    /// </summary>
    [HttpGet]
    [Authorize(Roles = "PlatformAdmin,Operator")]
    public async Task<ActionResult<ApiResponse<PagedResult<MemberSummaryDto>>>> GetAll(
        int companyId,
        [FromQuery] string? search,
        [FromQuery] string? status,
        [FromQuery] string? source,
        [FromQuery] string? category,
        [FromQuery] int? storeId,
        [FromQuery] int? purchasedStoreId,
        [FromQuery] string? sort,
        [FromQuery] int page = 1,
        [FromQuery] int size = 50,
        CancellationToken ct = default)
    {
        if (!StaffUserHelpers.CanAccessCompany(User, companyId)) return Forbid();

        var result = await memberService.GetByCompanyAsync(
            companyId, search, status, source, category, page, Math.Clamp(size, 1, 200), ct, storeId, purchasedStoreId, sort);
        return Ok(ApiResponse<PagedResult<MemberSummaryDto>>.Ok(result));
    }

    /// <summary>Get member detail by physical card number. Members can only find themselves; anything else is 403, so numbers can't be probed.</summary>
    [HttpGet("by-card/{cardNumber}")]
    public async Task<ActionResult<ApiResponse<MemberDetailDto>>> GetByCard(int companyId, string cardNumber)
    {
        var member = await memberService.GetByCardAsync(companyId, cardNumber);
        if (this.IsMemberOnly() && this.ForbidIfNotOwnMember(member?.Id ?? 0) is { } forbidden) return forbidden;
        if (member is null) return NotFound(ApiResponse<MemberDetailDto>.Fail("MemberNotFound"));
        return Ok(ApiResponse<MemberDetailDto>.Ok(member));
    }

    /// <summary>Get member detail by mobile number. Members can only find themselves; anything else is 403, so numbers can't be probed.</summary>
    [HttpGet("by-mobile/{mobileNumber}")]
    public async Task<ActionResult<ApiResponse<MemberDetailDto>>> GetByMobile(int companyId, string mobileNumber)
    {
        var member = await memberService.GetByMobileAsync(companyId, mobileNumber);
        if (this.IsMemberOnly() && this.ForbidIfNotOwnMember(member?.Id ?? 0) is { } forbidden) return forbidden;
        if (member is null) return NotFound(ApiResponse<MemberDetailDto>.Fail("MemberNotFound"));
        return Ok(ApiResponse<MemberDetailDto>.Ok(member));
    }

    /// <summary>Get member detail by id.</summary>
    [HttpGet("{id:int}")]
    public async Task<ActionResult<ApiResponse<MemberDetailDto>>> GetById(int companyId, int id)
    {
        if (this.ForbidIfNotOwnMember(id) is { } forbidden) return forbidden;
        var member = await memberService.GetByIdAsync(companyId, id);
        if (member is null) return NotFound(ApiResponse<MemberDetailDto>.Fail("MemberNotFound"));
        return Ok(ApiResponse<MemberDetailDto>.Ok(member));
    }

    /// <summary>
    /// Register a new member after OTP verification and issue JWT + refresh token in one step.
    /// Clients must not call member/login again with the same OTP — MemberRegister is consumed here.
    /// </summary>
    [HttpPost]
    [AllowAnonymous]
    [EnableRateLimiting("otp-consume")]
    public async Task<ActionResult<ApiResponse<MemberAuthResponse>>> Register(int companyId, RegisterMemberRequest request)
    {
        // CRITICAL: this endpoint is anonymous by design (used before the member has a JWT),
        // so OTP proof MUST be enforced here — otherwise anyone could create member records
        // for arbitrary mobile numbers with no verification at all.
        var (otpValid, otpError) = await authService.ConsumeOtpAsync(request.MobileNumber, request.OtpCode, "MemberRegister");
        if (otpError == "TooManyRequests")
            return StatusCode(429, ApiResponse<MemberAuthResponse>.Fail(otpError));
        if (!otpValid)
            return Unauthorized(ApiResponse<MemberAuthResponse>.Fail(otpError ?? "InvalidOrExpiredOtp"));

        try
        {
            var member = await memberService.RegisterAsync(companyId, request);
            var tokens = await authService.IssueMemberTokensAsync(member.Id);
            if (tokens is null)
                return StatusCode(500, ApiResponse<MemberAuthResponse>.Fail("RegisterFailed"));

            return CreatedAtAction(nameof(GetById), new { companyId, id = member.Id },
                ApiResponse<MemberAuthResponse>.Ok(tokens));
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(ApiResponse<MemberAuthResponse>.Fail(ex.Message));
        }
        catch (Exception)
        {
            return BadRequest(ApiResponse<MemberAuthResponse>.Fail("RegisterFailed"));
        }
    }

    /// <summary>Update member profile.</summary>
    [HttpPut("{id:int}")]
    public async Task<ActionResult<ApiResponse<object>>> Update(int companyId, int id, UpdateMemberRequest request)
    {
        if (this.ForbidIfNotOwnMember(id) is { } forbidden) return forbidden;
        try
        {
            await memberService.UpdateAsync(companyId, id, request);
            return Ok(ApiResponse.OkEmpty());
        }
        catch (KeyNotFoundException)
        {
            return NotFound(ApiResponse<object>.Fail("MemberNotFound"));
        }
        catch (Exception)
        {
            return StatusCode(500, ApiResponse<object>.Fail("UpdateFailed"));
        }
    }

    /// <summary>
    /// Operator/PlatformAdmin update of the physical card and postal address.
    /// Members cannot call this — the e-card stays system-generated and read-only.
    /// </summary>
    [HttpPut("{id:int}/card-address")]
    [Authorize(Roles = "PlatformAdmin,Operator")]
    public async Task<ActionResult<ApiResponse<object>>> UpdateCardAddress(
        int companyId, int id, UpdateMemberCardAddressRequest request)
    {
        // Operators are scoped to one company; only PlatformAdmin may edit across companies.
        if (!User.IsInRole("PlatformAdmin")
            && !(int.TryParse(User.FindFirst("companyId")?.Value, out var ownCompanyId) && ownCompanyId == companyId))
            return StatusCode(StatusCodes.Status403Forbidden, ApiResponse<object>.Fail("Forbidden"));

        try
        {
            await memberService.UpdateCardAddressAsync(companyId, id, request);
            return Ok(ApiResponse.OkEmpty());
        }
        catch (KeyNotFoundException)
        {
            return NotFound(ApiResponse<object>.Fail("MemberNotFound"));
        }
        catch (InvalidOperationException ex) when (ex.Message == "CardNumberInUse")
        {
            return Conflict(ApiResponse<object>.Fail(ex.Message));
        }
        catch (ArgumentException ex) when (ex.Message is "InvalidPostCode" or "InvalidCardNumber" or "InvalidAddress" or "InvalidCity")
        {
            return BadRequest(ApiResponse<object>.Fail(ex.Message));
        }
        catch (Exception)
        {
            return StatusCode(500, ApiResponse<object>.Fail("UpdateFailed"));
        }
    }

    /// <summary>Deactivate a member.</summary>
    [HttpDelete("{id:int}")]
    public async Task<ActionResult<ApiResponse<object>>> Deactivate(int companyId, int id)
    {
        if (this.ForbidIfNotOwnMember(id) is { } forbidden) return forbidden;
        await memberService.DeactivateAsync(companyId, id);
        return Ok(ApiResponse.OkEmpty());
    }

    /// <summary>Hard-delete a member and all related data immediately (GDPR erasure, PlatformAdmin / Operator only).</summary>
    [HttpDelete("{id:int}/hard")]
    [Authorize(Roles = "PlatformAdmin,Operator")]
    public async Task<ActionResult<ApiResponse<object>>> HardDelete(int companyId, int id)
    {
        try
        {
            await memberService.HardDeleteAsync(companyId, id);
            return Ok(ApiResponse.OkEmpty());
        }
        catch (KeyNotFoundException)
        {
            return NotFound(ApiResponse<object>.Fail("MemberNotFound"));
        }
    }

    /// <summary>Toggle the per-member bypass
    [HttpPut("{id:int}/limit-override")]
    [Authorize(Roles = "PlatformAdmin,Operator")]
    public async Task<ActionResult<ApiResponse<object>>> PatchLimitOverride(
        int companyId, int id, [FromBody] PatchMemberLimitOverrideRequest req)
    {
        await memberService.PatchLimitOverrideAsync(companyId, id, req.BypassDailyReceiptLimit);
        return Ok(ApiResponse.OkEmpty());
    }

    /// <summary>Request account deletion — disables account, starts 20-day grace period, sends Greek confirmation email.</summary>
    [HttpPost("{id:int}/request-deletion")]
    public async Task<ActionResult<ApiResponse<object>>> RequestDeletion(int companyId, int id)
    {
        if (this.ForbidIfNotOwnMember(id) is { } forbidden) return forbidden;
        try
        {
            await memberService.RequestDeletionAsync(companyId, id);
            return Ok(ApiResponse.OkEmpty());
        }
        catch (KeyNotFoundException)
        {
            return NotFound(ApiResponse<object>.Fail("MemberNotFound"));
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(ApiResponse<object>.Fail(ex.Message));
        }
    }

    /// <summary>Cancel a pending deletion request
    [HttpDelete("{id:int}/request-deletion")]
    [Authorize(Roles = "PlatformAdmin,Operator")]
    public async Task<ActionResult<ApiResponse<object>>> CancelDeletion(int companyId, int id)
    {
        try
        {
            await memberService.CancelDeletionAsync(companyId, id);
            return Ok(ApiResponse.OkEmpty());
        }
        catch (KeyNotFoundException)
        {
            return NotFound(ApiResponse<object>.Fail("MemberNotFound"));
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(ApiResponse<object>.Fail(ex.Message));
        }
    }

    /// <summary>Get all campaigns a member
    [HttpGet("{memberId:int}/campaigns")]
    public async Task<ActionResult<ApiResponse<IEnumerable<MemberCampaignDto>>>> GetMemberCampaigns(
        int companyId,
        int memberId)
    {
        if (this.ForbidIfNotOwnMember(memberId) is { } forbidden) return forbidden;
        try
        {
            var campaigns = await campaignService.GetMemberCampaignsAsync(companyId, memberId);
            return Ok(ApiResponse<IEnumerable<MemberCampaignDto>>.Ok(campaigns));
        }
        catch (InvalidOperationException)
        {
            return NotFound(ApiResponse<IEnumerable<MemberCampaignDto>>.Fail("MemberNotFound"));
        }
        catch (Exception)
        {
            return BadRequest(ApiResponse<IEnumerable<MemberCampaignDto>>.Fail("LoadFailed"));
        }
    }

    /// <summary>
    /// Full marketing-consent history for a member, newest first. This is the evidence trail for
    /// GDPR enquiries: the current consent flags on the member are only the latest state.
    /// </summary>
    [HttpGet("{memberId:int}/consent-history")]
    public async Task<ActionResult<ApiResponse<IEnumerable<MemberConsentEventDto>>>> GetConsentHistory(
        int companyId,
        int memberId,
        CancellationToken ct)
    {
        if (this.ForbidIfNotOwnMember(memberId) is { } forbidden) return forbidden;

        var events = await consentService.GetHistoryAsync(companyId, memberId, ct);
        var dtos = events.Select(e => new MemberConsentEventDto(
            e.Id,
            e.Channel.ToString(),
            e.Granted,
            e.OccurredAt,
            e.Source.ToString(),
            e.ActorType.ToString(),
            e.ActorUserId,
            e.PolicyDocumentSlug,
            e.PolicyVersion,
            e.Notes));

        return Ok(ApiResponse<IEnumerable<MemberConsentEventDto>>.Ok(dtos));
    }
}
