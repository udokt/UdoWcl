using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.DTOs;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Controllers;

[ApiController]
[Route("api/companies/{companyId:int}/fuel-codes")]
[Authorize(Roles = "PlatformAdmin,Operator")]
public class FuelCodesController(AppDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<IEnumerable<CompanyFuelCodeDto>>>> GetAll(int companyId, [FromQuery] int? storeId = null)
    {
        var query = db.CompanyFuelCodes.Where(c => c.CompanyId == companyId);

        if (storeId is not null)
            query = query.Where(c => c.StoreId == storeId);

        var codes = await query
            .OrderBy(c => c.FuelCode)
            .Select(c => new CompanyFuelCodeDto(
                c.Id, c.CompanyId, c.FuelCode, c.Description,
                c.StoreId, c.Store != null ? c.Store.BusinessName : null))
            .ToListAsync();

        return Ok(ApiResponse<IEnumerable<CompanyFuelCodeDto>>.Ok(codes));
    }

    [HttpPost]
    [Authorize(Roles = "PlatformAdmin,Operator")]
    public async Task<ActionResult<ApiResponse<CompanyFuelCodeDto>>> Create(int companyId, SaveCompanyFuelCodeRequest req)
    {
        if (!await db.Companies.AnyAsync(c => c.Id == companyId))
            return NotFound(ApiResponse<object>.Fail("CompanyNotFound"));

        if (req.StoreId is not null &&
            !await db.Stores.AnyAsync(s => s.Id == req.StoreId && s.CompanyId == companyId))
            return NotFound(ApiResponse<object>.Fail("StoreNotFound"));

        var normalized = req.FuelCode.Trim();

        if (await db.CompanyFuelCodes.AnyAsync(c =>
                c.CompanyId == companyId && c.FuelCode == normalized && c.StoreId == req.StoreId))
            return Conflict(ApiResponse<object>.Fail("FuelCodeAlreadyExists"));

        var entry = new CompanyFuelCode
        {
            CompanyId   = companyId,
            StoreId     = req.StoreId,
            FuelCode    = normalized,
            Description = req.Description?.Trim()
        };
        db.CompanyFuelCodes.Add(entry);
        await db.SaveChangesAsync();

        return Ok(ApiResponse<CompanyFuelCodeDto>.Ok(await MapAsync(entry)));
    }

    [HttpPut("{id:int}")]
    [Authorize(Roles = "PlatformAdmin,Operator")]
    public async Task<ActionResult<ApiResponse<CompanyFuelCodeDto>>> Update(int companyId, int id, SaveCompanyFuelCodeRequest req)
    {
        var entry = await db.CompanyFuelCodes.FirstOrDefaultAsync(c => c.Id == id && c.CompanyId == companyId);
        if (entry is null) return NotFound(ApiResponse<object>.Fail("NotFound"));

        var normalized = req.FuelCode.Trim();

        // StoreId is immutable on edit; uniqueness is scoped to the existing scope.
        if (await db.CompanyFuelCodes.AnyAsync(c =>
                c.CompanyId == companyId && c.FuelCode == normalized && c.StoreId == entry.StoreId && c.Id != id))
            return Conflict(ApiResponse<object>.Fail("FuelCodeAlreadyExists"));

        entry.FuelCode    = normalized;
        entry.Description = req.Description?.Trim();
        await db.SaveChangesAsync();

        return Ok(ApiResponse<CompanyFuelCodeDto>.Ok(await MapAsync(entry)));
    }

    [HttpDelete("{id:int}")]
    [Authorize(Roles = "PlatformAdmin,Operator")]
    public async Task<IActionResult> Delete(int companyId, int id)
    {
        var entry = await db.CompanyFuelCodes.FirstOrDefaultAsync(c => c.Id == id && c.CompanyId == companyId);
        if (entry is null) return NotFound();
        db.CompanyFuelCodes.Remove(entry);
        await db.SaveChangesAsync();
        return NoContent();
    }

    private async Task<CompanyFuelCodeDto> MapAsync(CompanyFuelCode c)
    {
        string? storeName = c.StoreId is null
            ? null
            : await db.Stores.Where(s => s.Id == c.StoreId).Select(s => s.BusinessName).FirstOrDefaultAsync();
        return new(c.Id, c.CompanyId, c.FuelCode, c.Description, c.StoreId, storeName);
    }
}
