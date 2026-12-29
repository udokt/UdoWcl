using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Services;
using System.Text.Json;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Controllers;

[ApiController]
[Route("api/companies/{companyId:int}/redemptions")]
[Authorize(Roles = "PlatformAdmin,Operator,CashierPos,Member")]
public class RedemptionsController(AppDbContext db, IPointsEngine pointsEngine, IIdempotencyService idempotency) : ControllerBase
{
    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

    [HttpGet]
    [Authorize(Roles = "PlatformAdmin,Operator,CashierPos")]
    public async Task<ActionResult<ApiResponse<IEnumerable<RedemptionDto>>>> GetAll(
        int companyId, [FromQuery] int? memberId)
    {
        var query = db.Redemptions
            .Include(r => r.Member)
                .ThenInclude(m => m.RegStore)
            .Include(r => r.RewardType)
            .Include(r => r.RedeemedAtStore)
            .Include(r => r.OrderTracking)
            .Where(r => r.Member.CompanyId == companyId);

        if (memberId.HasValue)
            query = query.Where(r => r.MemberId == memberId.Value);

        var list = await query.OrderByDescending(r => r.CreatedAt).ToListAsync();

        return Ok(ApiResponse<IEnumerable<RedemptionDto>>.Ok(list.Select(MapDto)));
    }

    [HttpPost]
    public async Task<ActionResult<ApiResponse<RedemptionDto>>> Create(
        int companyId, CreateRedemptionRequest req)
    {
        bool isMember = User.IsInRole("Member") && !User.IsInRole("Operator") && !User.IsInRole("PlatformAdmin");
        string? operatorId = isMember ? null : UserId;

        // Never trust a client-supplied MemberId for Member-authenticated callers:
        // always derive it from the JWT to prevent redeeming on another member's behalf.
        if (isMember)
        {
            var ownMemberId = this.GetJwtMemberId();
            if (ownMemberId is null)
                return StatusCode(StatusCodes.Status403Forbidden, ApiResponse<object>.Fail("Forbidden"));
            req = req with { MemberId = ownMemberId.Value };
        }

        // Idempotency replay check: if a previous request with the same scope+key exists,
        // replay the stored HTTP response instead of invoking the engine again.
        var existing = await idempotency.GetAsync("Redemption", req.IdempotencyKey);
        if (existing is not null)
        {
            if (!existing.BelongsTo(companyId, req.MemberId))
                return Conflict(ApiResponse<object>.Fail("ConcurrentDuplicateKey"));
            var payload = JsonSerializer.Deserialize<ApiResponse<RedemptionDto>>(existing.ResponsePayload ?? string.Empty);
            return StatusCode(existing.ResponseStatusCode, payload);
        }

        // Hard server-side bypass guard: tiered coupons (RewardKind == "Coupon" &&
        // MemberCategoryId != null) must go through the OTP challenge/confirm flow below —
        // never allow this direct endpoint to redeem one, or the tax-audit evidence trail
        // (RedemptionConfirmation) can be silently skipped.
        var reward = await db.RewardTypes
            .FirstOrDefaultAsync(r => r.Id == req.RewardTypeId && r.CompanyId == companyId);
        if (reward is { RewardKind: "Coupon" } && reward.MemberCategoryId != null)
            return BadRequest(ApiResponse<object>.Fail("OtpConfirmationRequired"));

        var (success, error, dto) = await pointsEngine.RedeemAsync(companyId, req, operatorId);
        if (!success) return BadRequest(ApiResponse<object>.Fail(error!));
        return Ok(ApiResponse<RedemptionDto>.Ok(dto!));
    }

    // ── OTP-confirmed redemption (tiered coupons; MobileApp only) ──────────────────────

    [HttpPost("challenge")]
    public async Task<ActionResult<ApiResponse<ChallengeRedemptionResponse>>> Challenge(
        int companyId, ChallengeRedemptionRequest req)
    {
        bool isMember = User.IsInRole("Member") && !User.IsInRole("Operator") && !User.IsInRole("PlatformAdmin");
        if (isMember)
        {
            var ownMemberId = this.GetJwtMemberId();
            if (ownMemberId is null)
                return StatusCode(StatusCodes.Status403Forbidden, ApiResponse<object>.Fail("Forbidden"));
            req = req with { MemberId = ownMemberId.Value };
        }

        var (success, error, data) = await pointsEngine.ChallengeRedemptionAsync(companyId, req);
        if (!success) return BadRequest(ApiResponse<object>.Fail(error!));
        return Ok(ApiResponse<ChallengeRedemptionResponse>.Ok(data!));
    }

    [HttpPost("confirm")]
    [EnableRateLimiting("otp-consume")]
    public async Task<ActionResult<ApiResponse<RedemptionDto>>> Confirm(
        int companyId, ConfirmRedemptionRequest req)
    {
        bool isMember = User.IsInRole("Member") && !User.IsInRole("Operator") && !User.IsInRole("PlatformAdmin");
        string? operatorId = isMember ? null : UserId;

        // A member may only confirm a challenge issued for themselves — otherwise they could
        // guess the OTP of another member's pending confirmation and receive that coupon.
        // Answers like an unknown id so confirmation ids can't be probed.
        if (isMember)
        {
            var ownMemberId = this.GetJwtMemberId();
            if (ownMemberId is null)
                return StatusCode(StatusCodes.Status403Forbidden, ApiResponse<object>.Fail("Forbidden"));
            var ownsConfirmation = await db.RedemptionConfirmations.AnyAsync(c =>
                c.Id == req.ConfirmationId && c.CompanyId == companyId && c.MemberId == ownMemberId.Value);
            if (!ownsConfirmation)
                return BadRequest(ApiResponse<object>.Fail("NotFound"));
        }

        var existing = await idempotency.GetAsync("Redemption", req.IdempotencyKey);
        if (existing is not null)
        {
            if (!existing.BelongsTo(companyId, isMember ? this.GetJwtMemberId() : null))
                return Conflict(ApiResponse<object>.Fail("ConcurrentDuplicateKey"));
            var payload = JsonSerializer.Deserialize<ApiResponse<RedemptionDto>>(existing.ResponsePayload ?? string.Empty);
            return StatusCode(existing.ResponseStatusCode, payload);
        }

        var (success, error, dto) = await pointsEngine.ConfirmRedemptionAsync(companyId, req, operatorId);
        if (error == "TooManyRequests") return StatusCode(429, ApiResponse<object>.Fail(error));
        if (!success) return BadRequest(ApiResponse<object>.Fail(error!));
        return Ok(ApiResponse<RedemptionDto>.Ok(dto!));
    }

    [HttpPost("{id:int}/use")]
    [Authorize(Roles = "PlatformAdmin,Operator,CashierPos")]
    public async Task<IActionResult> Use(int companyId, int id, UseRedemptionRequest req)
    {
        var (success, error) = await pointsEngine.UseRedemptionAsync(companyId, id, req.StoreId, UserId);
        if (!success) return BadRequest(ApiResponse<object>.Fail(error!));
        return NoContent();
    }

    [HttpDelete("{id:int}")]
    [Authorize(Roles = "PlatformAdmin,Operator")]
    public async Task<IActionResult> Cancel(int companyId, int id)
    {
        var r = await db.Redemptions
            .Include(r => r.Member)
            .Include(r => r.RewardType)
            .FirstOrDefaultAsync(r => r.Id == id && r.Member.CompanyId == companyId);

        if (r is null) return NotFound();
        if (r.RewardType.MemberCategoryId is null)
            return BadRequest(ApiResponse<object>.Fail("NotTiered"));
        if (r.Status == "Used") return BadRequest(ApiResponse<object>.Fail("AlreadyUsed"));

        r.Status = "Cancelled";
        await db.SaveChangesAsync();
        return NoContent();
    }

    // ── Coupon order tracking ────────────────────────────────────────────────

    [HttpGet("{id:int}/tracking")]
    [Authorize(Roles = "PlatformAdmin,Operator")]
    public async Task<ActionResult<ApiResponse<CouponTrackingDto?>>> GetTracking(int companyId, int id)
    {
        var redemption = await db.Redemptions
            .Include(r => r.Member)
            .Include(r => r.OrderTracking)
            .FirstOrDefaultAsync(r => r.Id == id && r.Member.CompanyId == companyId);

        if (redemption is null) return NotFound();

        var t = redemption.OrderTracking;
        var dto = t is null ? null
            : new CouponTrackingDto(t.CouponCode, t.ShopName, t.ShippingDate, t.Price);

        return Ok(ApiResponse<CouponTrackingDto?>.Ok(dto));
    }

    [HttpPut("{id:int}/tracking")]
    [Authorize(Roles = "PlatformAdmin,Operator")]
    public async Task<ActionResult<ApiResponse<CouponTrackingDto>>> UpsertTracking(
        int companyId, int id, [FromBody] UpsertCouponTrackingRequest req)
    {
        var redemption = await db.Redemptions
            .Include(r => r.Member)
            .Include(r => r.OrderTracking)
            .FirstOrDefaultAsync(r => r.Id == id && r.Member.CompanyId == companyId);

        if (redemption is null) return NotFound();
        if (redemption.CouponCode is null)
            return BadRequest(ApiResponse<object>.Fail("NoCouponCode"));

        if (req.StoreId is { } storeId && !await db.Stores.AnyAsync(s => s.Id == storeId && s.CompanyId == companyId))
            return BadRequest(ApiResponse<object>.Fail("StoreNotInCompany"));

        // Update StoreId if supplied
        if (req.StoreId.HasValue)
            redemption.RedeemedAtStoreId = req.StoreId;

        if (redemption.OrderTracking is null)
        {
            redemption.OrderTracking = new CouponOrderTracking
            {
                ShopName     = req.ShopName,
                ShippingDate = req.ShippingDate.HasValue ? DateTime.SpecifyKind(req.ShippingDate.Value, DateTimeKind.Utc) : null,
                Price        = req.Price
            };
        }
        else
        {
            redemption.OrderTracking.ShopName     = req.ShopName;
            redemption.OrderTracking.ShippingDate = req.ShippingDate.HasValue ? DateTime.SpecifyKind(req.ShippingDate.Value, DateTimeKind.Utc) : null;
            redemption.OrderTracking.Price        = req.Price;
            redemption.OrderTracking.UpdatedAt    = DateTime.UtcNow;
        }

        await db.SaveChangesAsync();

        var t = redemption.OrderTracking;
        return Ok(ApiResponse<CouponTrackingDto>.Ok(
            new CouponTrackingDto(t.CouponCode, t.ShopName, t.ShippingDate, t.Price)));
    }

    [HttpGet("{id:int}/audit-report")]
    [Authorize(Roles = "PlatformAdmin,Operator")]
    public async Task<ActionResult<ApiResponse<RedemptionAuditReportDto>>> GetAuditReport(int companyId, int id)
    {
        var confirmation = await db.RedemptionConfirmations
            .Include(c => c.Member)
            .Include(c => c.RewardType).ThenInclude(rt => rt.MemberCategory)
            .Include(c => c.Redemption).ThenInclude(r => r!.RedeemedAtStore)
            .FirstOrDefaultAsync(c => c.CompanyId == companyId && c.RedemptionId == id);

        if (confirmation is null) return NotFound(ApiResponse<object>.Fail("NotFound"));

        var company = await db.Companies.FirstOrDefaultAsync(c => c.Id == companyId);
        if (company is null) return NotFound(ApiResponse<object>.Fail("CompanyNotFound"));

        var redemption = confirmation.Redemption;

        var dto = new RedemptionAuditReportDto(
            confirmation.Id,
            confirmation.CompanyId,
            company.Name,
            company.VatNumber,
            confirmation.MemberId,
            confirmation.MobileNumber,
            confirmation.MemberFirstName,
            confirmation.MemberLastName,
            confirmation.RewardTypeId,
            confirmation.RewardType.Name,
            confirmation.RewardType.MemberCategory?.Name,
            confirmation.PointsBefore,
            confirmation.PointsAfter,
            redemption?.PointsSpent ?? confirmation.RewardType.PointsCost,
            confirmation.SmsSentAt,
            confirmation.ConfirmedAt,
            confirmation.Status,
            confirmation.ProviderMessageId,
            confirmation.RedemptionId,
            redemption?.CouponCode,
            redemption?.IssuedAt,
            redemption?.UsedAt,
            redemption?.ExpiresAt,
            redemption?.RedeemedAtStore?.BusinessName,
            confirmation.CreatedAt);

        return Ok(ApiResponse<RedemptionAuditReportDto>.Ok(dto));
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private static RedemptionDto MapDto(Redemption r)
    {
        var fullName = string.Join(" ",
            new[] { r.Member.FirstName, r.Member.LastName }
            .Where(s => !string.IsNullOrWhiteSpace(s))).NullIfEmpty();

        CouponTrackingDto? tracking = r.OrderTracking is null ? null
            : new CouponTrackingDto(
                r.OrderTracking.CouponCode,
                r.OrderTracking.ShopName,
                r.OrderTracking.ShippingDate,
                r.OrderTracking.Price);

        return new RedemptionDto(
            r.Id, r.MemberId, r.Member.MobileNumber, fullName,
            r.RewardTypeId, r.RewardType.Name,
            r.PointsSpent, r.Value, r.Status, r.CouponCode,
            r.IssuedAt, r.UsedAt, r.ExpiresAt,
            r.RedeemedAtStore?.BusinessName, r.RedeemedAtStoreId,
            r.CreatedAt, tracking, r.FundedCost, r.EstimatedCost,
            r.Member.RegStore?.BusinessName);
    }
}

file static class StringExtensions
{
    public static string? NullIfEmpty(this string s) =>
        string.IsNullOrWhiteSpace(s) ? null : s;
}
