using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.DTOs;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Controllers;

[ApiController]
[Route("api/companies/{companyId:int}/points-rules")]
[Authorize(Roles = "PlatformAdmin,Operator")]
public class PointsRulesController(AppDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<IEnumerable<PointsRuleDto>>>> GetAll(int companyId)
    {
        var rules = await db.PointsRules
            .Include(r => r.ProductCategory)
            .Include(r => r.MemberCategory)
            .Include(r => r.FuelCodes)
            .Include(r => r.ExcludedStores)
            .Where(r => r.CompanyId == companyId)
            .OrderByDescending(r => r.Priority)
            .ToListAsync();

        return Ok(ApiResponse<IEnumerable<PointsRuleDto>>.Ok(rules.Select(Map)));
    }

    [HttpPost]
    [Authorize(Roles = "PlatformAdmin,Operator")]
    public async Task<ActionResult<ApiResponse<PointsRuleDto>>> Create(int companyId, SavePointsRuleRequest req)
    {
        if (companyId <= 0) return BadRequest(ApiResponse<object>.Fail("InvalidCompanyId"));
        if (!await db.Companies.AnyAsync(c => c.Id == companyId))
            return NotFound(ApiResponse<object>.Fail("CompanyNotFound"));
        var excludedIds = NormalizeStoreIds(req.ExcludedStoreIds);
        if (excludedIds is not null && !await StoresBelongToCompanyAsync(companyId, excludedIds))
            return BadRequest(ApiResponse<object>.Fail("StoreNotInCompany"));
        if (await FindForeignReferenceAsync(companyId, req) is { } createError)
            return BadRequest(ApiResponse<object>.Fail(createError));

        var rule = new PointsRule
        {
            CompanyId           = companyId,
            Name                = req.Name,
            Description         = req.Description,
            TriggerType         = req.TriggerType,
            ProductCategoryId   = req.ProductCategoryId,
            MemberCategoryId    = req.MemberCategoryId,
            BasePointsPerUnit   = req.BasePointsPerUnit,
            Multiplier          = req.Multiplier,
            Unit                = req.Unit,
            BonusPoints         = req.BonusPoints,
            Priority            = req.Priority,
            ValidFrom           = req.ValidFrom.ToUtc(),
            ValidTo             = req.ValidTo.ToUtc(),
            IsActive            = req.IsActive,
            SchemeId            = req.SchemeId
        };
        db.PointsRules.Add(rule);
        await db.SaveChangesAsync();

        if (req.FuelCodes is { Count: > 0 })
        {
            foreach (var code in req.FuelCodes.Select(c => c.Trim()).Where(c => c.Length > 0).Distinct(StringComparer.Ordinal))
                db.PointsRuleFuelCodes.Add(new PointsRuleFuelCode { PointsRuleId = rule.Id, FuelCode = code });
        }

        if (excludedIds is { Count: > 0 })
        {
            foreach (var storeId in excludedIds)
                db.PointsRuleExcludedStores.Add(new PointsRuleExcludedStore { PointsRuleId = rule.Id, StoreId = storeId });
            AddExclusionAudit(companyId, rule.Id, [], excludedIds, "Create");
        }

        if (req.FuelCodes is { Count: > 0 } || excludedIds is { Count: > 0 })
            await db.SaveChangesAsync();

        await db.Entry(rule).Collection(r => r.FuelCodes).LoadAsync();
        await db.Entry(rule).Collection(r => r.ExcludedStores).LoadAsync();
        return Ok(ApiResponse<PointsRuleDto>.Ok(Map(rule)));
    }

    [HttpPut("{id:int}")]
    [Authorize(Roles = "PlatformAdmin,Operator")]
    public async Task<ActionResult<ApiResponse<PointsRuleDto>>> Update(int companyId, int id, SavePointsRuleRequest req)
    {
        var rule = await db.PointsRules.FirstOrDefaultAsync(r => r.Id == id && r.CompanyId == companyId);
        if (rule is null) return NotFound(ApiResponse<object>.Fail("NotFound"));

        // Null leaves the exclusion list unchanged. Validate before mutating the rule.
        var excludedIds = NormalizeStoreIds(req.ExcludedStoreIds);
        if (excludedIds is not null && !await StoresBelongToCompanyAsync(companyId, excludedIds))
            return BadRequest(ApiResponse<object>.Fail("StoreNotInCompany"));
        if (await FindForeignReferenceAsync(companyId, req) is { } updateError)
            return BadRequest(ApiResponse<object>.Fail(updateError));

        rule.Name = req.Name;
        rule.Description        = req.Description;
        rule.TriggerType        = req.TriggerType;
        rule.ProductCategoryId  = req.ProductCategoryId;
        rule.MemberCategoryId   = req.MemberCategoryId;
        rule.BasePointsPerUnit  = req.BasePointsPerUnit;
        rule.Multiplier         = req.Multiplier;
        rule.Unit               = req.Unit;
        rule.BonusPoints        = req.BonusPoints;
        rule.Priority           = req.Priority;
        rule.ValidFrom          = req.ValidFrom.ToUtc();
        rule.ValidTo            = req.ValidTo.ToUtc();
        rule.IsActive           = req.IsActive;
        rule.SchemeId           = req.SchemeId;

        // Sync fuel codes: remove all then re-add
        await db.PointsRuleFuelCodes
            .Where(f => f.PointsRuleId == rule.Id)
            .ExecuteDeleteAsync();
        if (req.FuelCodes is { Count: > 0 })
        {
            foreach (var code in req.FuelCodes.Select(c => c.Trim()).Where(c => c.Length > 0).Distinct(StringComparer.Ordinal))
                db.PointsRuleFuelCodes.Add(new PointsRuleFuelCode { PointsRuleId = rule.Id, FuelCode = code });
        }

        if (excludedIds is not null)
            await SyncExcludedStoresAsync(companyId, rule.Id, excludedIds);

        await db.SaveChangesAsync();
        await db.Entry(rule).Collection(r => r.FuelCodes).LoadAsync();
        await db.Entry(rule).Collection(r => r.ExcludedStores).LoadAsync();
        return Ok(ApiResponse<PointsRuleDto>.Ok(Map(rule)));
    }

    [HttpDelete("{id:int}")]
    [Authorize(Roles = "PlatformAdmin,Operator")]
    public async Task<IActionResult> Delete(int companyId, int id)
    {
        var rule = await db.PointsRules.FirstOrDefaultAsync(r => r.Id == id && r.CompanyId == companyId);
        if (rule is null) return NotFound();
        db.PointsRules.Remove(rule);
        await db.SaveChangesAsync();
        return NoContent();
    }

    private async Task SyncExcludedStoresAsync(int companyId, int ruleId, List<int> requested)
    {
        var existing = await db.PointsRuleExcludedStores
            .Where(e => e.PointsRuleId == ruleId)
            .ToListAsync();
        var oldIds = existing.Select(e => e.StoreId).OrderBy(id => id).ToArray();
        var newIds = requested.OrderBy(id => id).ToArray();
        if (oldIds.SequenceEqual(newIds))
            return;

        foreach (var row in existing.Where(e => !newIds.Contains(e.StoreId)))
            db.PointsRuleExcludedStores.Remove(row);
        foreach (var storeId in newIds.Except(oldIds))
            db.PointsRuleExcludedStores.Add(new PointsRuleExcludedStore { PointsRuleId = ruleId, StoreId = storeId });

        AddExclusionAudit(companyId, ruleId, oldIds, newIds, "Update");
    }

    private void AddExclusionAudit(int companyId, int ruleId, IEnumerable<int> oldIds, IEnumerable<int> newIds, string action)
    {
        db.AuditLogs.Add(new AuditLog
        {
            CompanyId  = companyId,
            UserId     = CurrentUserId(),
            Action     = action,
            EntityName = nameof(PointsRule),
            EntityId   = ruleId.ToString(),
            OldValues  = ExclusionJson(oldIds),
            NewValues  = ExclusionJson(newIds),
            IpAddress  = HttpContext?.Connection.RemoteIpAddress?.ToString(),
            CreatedAt  = DateTime.UtcNow
        });
    }

    private string? CurrentUserId()
    {
        if (User?.Identity?.IsAuthenticated != true)
            return null;
        return User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
    }

    private static string ExclusionJson(IEnumerable<int> ids) =>
        JsonSerializer.Serialize(new { ExcludedStoreIds = ids.OrderBy(id => id).ToArray() });

    private static List<int>? NormalizeStoreIds(List<int>? ids) =>
        ids?.Distinct().ToList();

    /// <summary>Error code when the rule points at another company's tier, product category or scheme; otherwise null.</summary>
    private async Task<string?> FindForeignReferenceAsync(int companyId, SavePointsRuleRequest req)
    {
        if (req.MemberCategoryId is { } tierId
            && !await db.MemberCategories.AnyAsync(c => c.Id == tierId && c.CompanyId == companyId))
            return "MemberCategoryNotInCompany";
        if (req.ProductCategoryId is { } productCategoryId
            && !await db.ProductCategories.AnyAsync(c => c.Id == productCategoryId && c.CompanyId == companyId))
            return "ProductCategoryNotInCompany";
        if (req.SchemeId is { } schemeId
            && !await db.RewardSchemes.AnyAsync(s => s.Id == schemeId && s.CompanyId == companyId))
            return "SchemeNotInCompany";
        return null;
    }

    private async Task<bool> StoresBelongToCompanyAsync(int companyId, List<int> storeIds)
    {
        if (storeIds.Count == 0)
            return true;
        var found = await db.Stores.CountAsync(s => s.CompanyId == companyId && storeIds.Contains(s.Id));
        return found == storeIds.Count;
    }

    private static PointsRuleDto Map(PointsRule r) =>
        new(r.Id, r.CompanyId, r.Name, r.Description, r.TriggerType,
            r.ProductCategoryId, r.ProductCategory?.Name,
            r.MemberCategoryId, r.MemberCategory?.Name,
            r.BasePointsPerUnit, r.Multiplier, r.Unit, r.BonusPoints,
            r.Priority, r.ValidFrom, r.ValidTo, r.IsActive, r.SchemeId,
            r.FuelCodes.Select(f => f.FuelCode).ToList(),
            r.ExcludedStores.Select(e => e.StoreId).ToList());
}
