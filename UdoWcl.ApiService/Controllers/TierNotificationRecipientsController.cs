using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.DTOs;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Controllers;

/// <summary>
/// Staff/partner email recipients notified when a tiered coupon redemption is confirmed via OTP.
/// </summary>
[ApiController]
[Route("api/companies/{companyId:int}/member-categories/{categoryId:int}/notification-recipients")]
[Authorize(Roles = "PlatformAdmin,Operator")]
public class TierNotificationRecipientsController(AppDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<IEnumerable<TierNotificationRecipientDto>>>> GetAll(
        int companyId, int categoryId)
    {
        if (!CanAccessCompany(companyId)) return Forbid();

        var list = await db.TierNotificationRecipients
            .Where(r => r.CompanyId == companyId && r.MemberCategoryId == categoryId)
            .OrderBy(r => r.Email)
            .Select(r => new TierNotificationRecipientDto(r.Id, r.MemberCategoryId, r.Email, r.Name))
            .ToListAsync();

        return Ok(ApiResponse<IEnumerable<TierNotificationRecipientDto>>.Ok(list));
    }

    [HttpPost]
    public async Task<ActionResult<ApiResponse<TierNotificationRecipientDto>>> Create(
        int companyId, int categoryId, SaveTierNotificationRecipientRequest req)
    {
        if (!CanAccessCompany(companyId)) return Forbid();

        var categoryExists = await db.MemberCategories
            .AnyAsync(c => c.Id == categoryId && c.CompanyId == companyId);
        if (!categoryExists) return NotFound(ApiResponse<object>.Fail("NotFound"));

        var email = req.Email.Trim();
        if (await db.TierNotificationRecipients.AnyAsync(r => r.MemberCategoryId == categoryId && r.Email == email))
            return Conflict(ApiResponse<object>.Fail("DuplicateEmail"));

        var entity = new TierNotificationRecipient
        {
            CompanyId        = companyId,
            MemberCategoryId = categoryId,
            Email            = email,
            Name             = string.IsNullOrWhiteSpace(req.Name) ? null : req.Name.Trim()
        };
        db.TierNotificationRecipients.Add(entity);
        await db.SaveChangesAsync();

        return Ok(ApiResponse<TierNotificationRecipientDto>.Ok(Map(entity)));
    }

    [HttpPut("{id:int}")]
    public async Task<ActionResult<ApiResponse<TierNotificationRecipientDto>>> Update(
        int companyId, int categoryId, int id, SaveTierNotificationRecipientRequest req)
    {
        if (!CanAccessCompany(companyId)) return Forbid();

        var entity = await db.TierNotificationRecipients.FirstOrDefaultAsync(r =>
            r.Id == id && r.CompanyId == companyId && r.MemberCategoryId == categoryId);
        if (entity is null) return NotFound(ApiResponse<object>.Fail("NotFound"));

        var email = req.Email.Trim();
        if (await db.TierNotificationRecipients.AnyAsync(r =>
                r.MemberCategoryId == categoryId && r.Email == email && r.Id != id))
            return Conflict(ApiResponse<object>.Fail("DuplicateEmail"));

        entity.Email     = email;
        entity.Name      = string.IsNullOrWhiteSpace(req.Name) ? null : req.Name.Trim();
        entity.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();

        return Ok(ApiResponse<TierNotificationRecipientDto>.Ok(Map(entity)));
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int companyId, int categoryId, int id)
    {
        if (!CanAccessCompany(companyId)) return Forbid();

        var entity = await db.TierNotificationRecipients.FirstOrDefaultAsync(r =>
            r.Id == id && r.CompanyId == companyId && r.MemberCategoryId == categoryId);
        if (entity is null) return NotFound();

        db.TierNotificationRecipients.Remove(entity);
        await db.SaveChangesAsync();
        return NoContent();
    }

    private static TierNotificationRecipientDto Map(TierNotificationRecipient r) =>
        new(r.Id, r.MemberCategoryId, r.Email, r.Name);

    private bool CanAccessCompany(int companyId)
    {
        if (User.IsInRole("PlatformAdmin")) return true;
        var claim = User.FindFirstValue("companyId");
        return int.TryParse(claim, out var userCompanyId) && userCompanyId == companyId;
    }
}
