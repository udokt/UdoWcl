using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.DTOs;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Controllers;

[ApiController]
[Route("api/companies/{companyId:int}/member-categories")]
[Authorize(Roles = "PlatformAdmin,Operator,Member")]
public class MemberCategoriesController(AppDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<IEnumerable<MemberCategoryDto>>>> GetAll(int companyId)
    {
        var cats = await db.MemberCategories
            .Where(c => c.CompanyId == companyId)
            .OrderBy(c => c.MinLifeTimePoints)
            .ToListAsync();

        // Only show member counts to admins/operators, not to regular members
        var isAdminOrOperator = User.IsInRole("PlatformAdmin") || User.IsInRole("Operator");

        IEnumerable<MemberCategoryDto> result;

        if (isAdminOrOperator)
        {
            // Admin/Operator: include member counts for reporting
            var memberCounts = await db.Members
                .Where(m => m.CompanyId == companyId && m.CategoryId != null)
                .GroupBy(m => m.CategoryId!)
                .Select(g => new { CategoryId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.CategoryId!.Value, x => x.Count);

            result = cats.Select(c => Map(c, memberCounts.GetValueOrDefault(c.Id)));
        }
        else
        {
            // Member: show only category info, no member counts (privacy)
            result = cats.Select(c => Map(c, 0));
        }

        return Ok(ApiResponse<IEnumerable<MemberCategoryDto>>.Ok(result));
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<ApiResponse<MemberCategoryDto>>> GetById(int companyId, int id)
    {
        var cat = await db.MemberCategories
            .FirstOrDefaultAsync(c => c.Id == id && c.CompanyId == companyId);

        if (cat is null) return NotFound(ApiResponse<object>.Fail("NotFound"));

        var memberCount = await db.Members
            .CountAsync(m => m.CategoryId == id);

        return Ok(ApiResponse<MemberCategoryDto>.Ok(Map(cat, memberCount)));
    }

    [HttpPost]
    [Authorize(Roles = "PlatformAdmin,Operator")]
    public async Task<ActionResult<ApiResponse<MemberCategoryDto>>> Create(
        int companyId, SaveMemberCategoryRequest req)
    {
        var cat = new MemberCategory
        {
            CompanyId               = companyId,
            Name                    = req.Name,
            Description             = req.Description,
            BadgeIconUrl            = req.BadgeIconUrl,
            MinLifeTimePoints       = req.MinLifeTimePoints,
            ValidationWindowMonths  = req.ValidationWindowMonths,
            SendSmsOnTierUpgrade    = req.SendSmsOnTierUpgrade
        };

        db.MemberCategories.Add(cat);
        await db.SaveChangesAsync();

        return Ok(ApiResponse<MemberCategoryDto>.Ok(Map(cat, 0)));
    }

    [HttpPut("{id:int}")]
    [Authorize(Roles = "PlatformAdmin,Operator")]
    public async Task<ActionResult<ApiResponse<MemberCategoryDto>>> Update(
        int companyId, int id, SaveMemberCategoryRequest req)
    {
        var cat = await db.MemberCategories
            .FirstOrDefaultAsync(c => c.Id == id && c.CompanyId == companyId);

        if (cat is null) return NotFound(ApiResponse<object>.Fail("NotFound"));

        cat.Name                    = req.Name;
        cat.Description             = req.Description;
        cat.BadgeIconUrl            = req.BadgeIconUrl;
        cat.MinLifeTimePoints       = req.MinLifeTimePoints;
        cat.ValidationWindowMonths  = req.ValidationWindowMonths;
        cat.SendSmsOnTierUpgrade    = req.SendSmsOnTierUpgrade;

        await db.SaveChangesAsync();

        var memberCount = await db.Members.CountAsync(m => m.CategoryId == id);
        return Ok(ApiResponse<MemberCategoryDto>.Ok(Map(cat, memberCount)));
    }

    [HttpDelete("{id:int}")]
    [Authorize(Roles = "PlatformAdmin,Operator")]
    public async Task<IActionResult> Delete(int companyId, int id)
    {
        var cat = await db.MemberCategories
            .FirstOrDefaultAsync(c => c.Id == id && c.CompanyId == companyId);

        if (cat is null) return NotFound();

        var inUse = await db.Members.AnyAsync(m => m.CategoryId == id);
        if (inUse) return Conflict(ApiResponse<object>.Fail("CategoryInUse"));

        db.MemberCategories.Remove(cat);
        await db.SaveChangesAsync();
        return NoContent();
    }

    private static MemberCategoryDto Map(MemberCategory c, int memberCount) =>
        new(c.Id, c.CompanyId, c.Name, c.Description, c.BadgeIconUrl,
            c.MinLifeTimePoints, c.ValidationWindowMonths, memberCount, c.SendSmsOnTierUpgrade);
}
