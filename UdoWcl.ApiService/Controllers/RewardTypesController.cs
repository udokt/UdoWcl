using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.DTOs;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Controllers;

[ApiController]
[Route("api/companies/{companyId:int}/reward-types")]
[Authorize(Roles = "PlatformAdmin,Operator,CashierPos,Member")]
public class RewardTypesController(AppDbContext db) : ControllerBase
{
    // ── GET: all authenticated roles may read the full reward catalog ──────────
    //   ?allTiers=true           → all rewards regardless of tier (admin/management)
    //   ?tier=null (or omitted)  → only rewards with no tier restriction (MemberCategoryId IS NULL)
    //   ?tier={id}               → only rewards scoped to that specific category
    [HttpGet]
    public async Task<ActionResult<ApiResponse<IEnumerable<RewardTypeDto>>>> GetAll(
        int companyId,
        [FromQuery] int? tier = null,
        [FromQuery] bool allTiers = false)
    {
        var query = db.RewardTypes
            .Include(r => r.MemberCategory)
            .Where(r => r.CompanyId == companyId);

        if (!allTiers)
            query = query.Where(r => r.MemberCategoryId == tier);

        var list = await query.ToListAsync();
        return Ok(ApiResponse<IEnumerable<RewardTypeDto>>.Ok(list.Select(Map)));
    }

    // ── GET: categories + their active tier-scoped rewards in a single round trip.
    //   Replaces the client-side pattern of one request per category (unbounded
    //   fan-out as tiers grow) with a single batched call.
    [HttpGet("by-category")]
    public async Task<ActionResult<ApiResponse<IEnumerable<CategoryRewardsDto>>>> GetByCategory(int companyId)
    {
        var categories = await db.MemberCategories
            .Where(c => c.CompanyId == companyId)
            .OrderBy(c => c.MinLifeTimePoints)
            .ToListAsync();

        var rewards = await db.RewardTypes
            .Include(r => r.MemberCategory)
            .Where(r => r.CompanyId == companyId && r.IsActive && r.MemberCategoryId != null)
            .OrderBy(r => r.PointsCost)
            .ToListAsync();

        var rewardsByCategory = rewards.ToLookup(r => r.MemberCategoryId);

        var result = categories.Select(c => new CategoryRewardsDto(
            c.Id,
            c.Name,
            rewardsByCategory[c.Id].Select(Map).ToList()));

        return Ok(ApiResponse<IEnumerable<CategoryRewardsDto>>.Ok(result));
    }

    // ── POST: operators/admins can create any reward type;
    //         professional members may only create rewards scoped to
    //         the Professional category (pending operator approval). ──────────
    [HttpPost]
    [Authorize(Roles = "PlatformAdmin,Operator")]
    public async Task<ActionResult<ApiResponse<RewardTypeDto>>> Create(int companyId, SaveRewardTypeRequest req)
    {
        //var isMember = User.IsInRole("Member");
        //if (isMember)
        //{
        //    // Resolve the caller's category from the DB
        //    var memberIdClaim = User.FindFirstValue("memberId");
        //    if (!int.TryParse(memberIdClaim, out var memberId))
        //        return Forbid();

        //    var member = await db.Members
        //        .AsNoTracking()
        //        .FirstOrDefaultAsync(m => m.Id == memberId && m.CompanyId == companyId);
        //    if (member is null)
        //        return Forbid();

        //    // Resolve the Professional category for this company
        //    var professionalCategory = await db.MemberCategories
        //        .AsNoTracking()
        //        .FirstOrDefaultAsync(c => c.CompanyId == companyId
        //            && c.Name.ToLower() == "professional");

        //    // Member must belong to the Professional category
        //    if (professionalCategory is null || member.CategoryId != professionalCategory.Id)
        //        return Forbid();

        //    // The reward being created must be scoped to the Professional category
        //    if (req.MemberCategoryId != professionalCategory.Id)
        //        return BadRequest(ApiResponse<object>.Fail(
        //            "Members may only submit rewards scoped to their own category."));
        //}

        if (!await CategoryBelongsToCompanyAsync(companyId, req.MemberCategoryId))
            return BadRequest(ApiResponse<object>.Fail("MemberCategoryNotInCompany"));

        var rt = new RewardType
        {
            CompanyId                = companyId,
            Name                     = req.Name,
            Description              = req.Description,
            PointsCost               = req.PointsCost,
            Value                    = req.Value,
            SvgIcon                  = req.SvgIcon,
            MemberCategoryId         = req.MemberCategoryId,
            // Member-submitted coupons start inactive; an operator must approve them*******************
            IsActive                 = true,
            ValidFrom                = req.ValidFrom.ToUtc(),
            ValidTo                  = req.ValidTo.ToUtc(),
            RewardKind               = req.RewardKind,
            TermsAndConditions       = req.TermsAndConditions,
            MaxRedemptionsPerMember  = req.MaxRedemptionsPerMember,
            MaxIssuedPerMember       = req.MaxIssuedPerMember,
            ImageUrl                 = req.ImageUrl,
            ThumbnailUrl             = req.ThumbnailUrl,
            ShortDescription         = req.ShortDescription,
            BadgeLabel               = req.BadgeLabel,
            SendSmsOnRedemption      = req.SendSmsOnRedemption,
            FundedCost               = req.FundedCost,
            EstimatedCost            = req.EstimatedCost
        };
        db.RewardTypes.Add(rt);
        await db.SaveChangesAsync();
        return Ok(ApiResponse<RewardTypeDto>.Ok(Map(rt)));
    }

    // ── PUT / DELETE: operators and admins only ───────────────────────────────
    [HttpPut("{id:int}")]
    [Authorize(Roles = "PlatformAdmin,Operator")]
    public async Task<ActionResult<ApiResponse<RewardTypeDto>>> Update(int companyId, int id, SaveRewardTypeRequest req)
    {
        var rt = await db.RewardTypes.FirstOrDefaultAsync(r => r.Id == id && r.CompanyId == companyId);
        if (rt is null) return NotFound(ApiResponse<object>.Fail("NotFound"));
        if (!await CategoryBelongsToCompanyAsync(companyId, req.MemberCategoryId))
            return BadRequest(ApiResponse<object>.Fail("MemberCategoryNotInCompany"));

        rt.Name                    = req.Name;
        rt.Description             = req.Description;
        rt.PointsCost              = req.PointsCost;
        rt.Value                   = req.Value;
        rt.SvgIcon                 = req.SvgIcon;
        rt.MemberCategoryId        = req.MemberCategoryId;
        rt.IsActive                = req.IsActive;
        rt.ValidFrom               = req.ValidFrom.ToUtc();
        rt.ValidTo                 = req.ValidTo.ToUtc();
        rt.RewardKind              = req.RewardKind;
        rt.TermsAndConditions      = req.TermsAndConditions;
        rt.MaxRedemptionsPerMember = req.MaxRedemptionsPerMember;
        rt.MaxIssuedPerMember      = req.MaxIssuedPerMember;
        rt.ImageUrl                = req.ImageUrl;
        rt.ThumbnailUrl            = req.ThumbnailUrl;
        rt.ShortDescription        = req.ShortDescription;
        rt.BadgeLabel              = req.BadgeLabel;
        rt.SendSmsOnRedemption     = req.SendSmsOnRedemption;
        rt.FundedCost              = req.FundedCost;
        rt.EstimatedCost           = req.EstimatedCost;

        await db.SaveChangesAsync();
        return Ok(ApiResponse<RewardTypeDto>.Ok(Map(rt)));
    }

    [HttpDelete("{id:int}")]
    [Authorize(Roles = "PlatformAdmin,Operator")]
    public async Task<IActionResult> Delete(int companyId, int id)
    {
        var rt = await db.RewardTypes.FirstOrDefaultAsync(r => r.Id == id && r.CompanyId == companyId);
        if (rt is null) return NotFound();
        db.RewardTypes.Remove(rt);
        await db.SaveChangesAsync();
        return NoContent();
    }

    private async Task<bool> CategoryBelongsToCompanyAsync(int companyId, int? categoryId) =>
        categoryId is null || await db.MemberCategories.AnyAsync(c => c.Id == categoryId && c.CompanyId == companyId);

    private static RewardTypeDto Map(RewardType r) =>
        new(r.Id, r.CompanyId, r.Name, r.Description, r.PointsCost, r.Value,
            r.SvgIcon, r.MemberCategoryId, r.MemberCategory?.Name,
            r.IsActive, r.ValidFrom, r.ValidTo, r.RewardKind,
            r.TermsAndConditions, r.MaxRedemptionsPerMember, r.MaxIssuedPerMember,
            r.ImageUrl, r.ThumbnailUrl, r.ShortDescription, r.BadgeLabel,
            r.SendSmsOnRedemption, r.FundedCost, r.EstimatedCost,
            // Tiered coupons must be redeemed via the OTP challenge/confirm flow (tax-audit evidence).
            RequiresOtpConfirmation: r.RewardKind == "Coupon" && r.MemberCategoryId != null);
}
