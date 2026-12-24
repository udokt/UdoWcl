using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.DTOs;
using UdoWcl.Models.Data;

namespace UdoWcl.ApiService.Controllers;

/// <summary>
/// Anonymous public endpoints used by the member website (UdoWcl.Site).
/// Returns only non-personal, publicly presentable data.
/// </summary>
[ApiController]
[Route("api/public/{companyId:int}")]
[AllowAnonymous]
public class PublicController(AppDbContext db) : ControllerBase
{
    [HttpGet("member-categories")]
    public async Task<ActionResult<ApiResponse<IEnumerable<MemberCategoryDto>>>> GetCategories(int companyId)
    {
        var cats = await db.MemberCategories
            .Where(c => c.CompanyId == companyId)
            .OrderBy(c => c.MinLifeTimePoints)
            .ToListAsync();

        var result = cats.Select(c => new MemberCategoryDto(
            c.Id, c.CompanyId, c.Name, c.Description,
            c.BadgeIconUrl, c.MinLifeTimePoints,
            c.ValidationWindowMonths, 0, c.SendSmsOnTierUpgrade));

        return Ok(ApiResponse<IEnumerable<MemberCategoryDto>>.Ok(result));
    }

    [HttpGet("reward-types")]
    public async Task<ActionResult<ApiResponse<IEnumerable<RewardTypeDto>>>> GetRewardTypes(int companyId)
    {
        // Match the mobile app's reward catalog: show every active reward regardless of
        // its ValidFrom/ValidTo window. The mobile RewardTypesController does not filter on
        // dates, so filtering here made coupons visible in the app disappear from the public site.
        var rewards = await db.RewardTypes
            .Include(r => r.MemberCategory)
            .Where(r => r.CompanyId == companyId
                        && r.IsActive)
            .OrderBy(r => r.PointsCost)
            .ToListAsync();

        var result = rewards.Select(r => new RewardTypeDto(
            r.Id, r.CompanyId, r.Name, r.Description,
            r.PointsCost, r.Value, r.SvgIcon,
            r.MemberCategoryId, r.MemberCategory?.Name,
            r.IsActive, r.ValidFrom, r.ValidTo,
            r.RewardKind, r.TermsAndConditions,
            r.MaxRedemptionsPerMember, r.MaxIssuedPerMember,
            r.ImageUrl, r.ThumbnailUrl,
            r.ShortDescription, r.BadgeLabel,
            r.SendSmsOnRedemption,
            RequiresOtpConfirmation: r.RewardKind == "Coupon" && r.MemberCategoryId != null));

        return Ok(ApiResponse<IEnumerable<RewardTypeDto>>.Ok(result));
    }

    /// <summary>Support email/phone shown on MobileApp "Contact us" / delete-account screens.</summary>
    [HttpGet("support-info")]
    public async Task<ActionResult<ApiResponse<SupportInfoDto>>> GetSupportInfo(int companyId)
    {
        var company = await db.Companies
            .Where(c => c.Id == companyId)
            .Select(c => new SupportInfoDto(c.Email, c.Phone))
            .FirstOrDefaultAsync();

        if (company is null) return NotFound(ApiResponse<SupportInfoDto>.Fail("NotFound"));
        return Ok(ApiResponse<SupportInfoDto>.Ok(company));
    }
}
