using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Services;

namespace UdoWcl.ApiService.Controllers;

[ApiController]
[Route("api/companies/{companyId:int}/promotions")]
public class PromotionsController(IPromotionService promotionService) : ControllerBase
{
    /// <summary>Active promotions for the mobile Home carousel.</summary>
    [HttpGet("active")]
    [Authorize(Policy = "AnyAuthPolicy")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<PromotionDto>>>> GetActive(
        int companyId,
        [FromQuery] int? memberCategoryId = null,
        CancellationToken ct = default)
    {
        if (!CanAccessCompany(companyId))
            return Forbid();

        var items = await promotionService.GetActiveAsync(companyId, memberCategoryId, ct);
        return Ok(ApiResponse<IReadOnlyList<PromotionDto>>.Ok(items));
    }

    /// <summary>Full list for operators (includes inactive/expired).</summary>
    [HttpGet]
    [Authorize(Policy = "OperatorPolicy")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<PromotionDto>>>> GetAll(
        int companyId, CancellationToken ct = default)
    {
        if (!CanAccessCompany(companyId))
            return Forbid();

        var items = await promotionService.GetAllAsync(companyId, ct);
        return Ok(ApiResponse<IReadOnlyList<PromotionDto>>.Ok(items));
    }

    [HttpGet("{id:int}")]
    [Authorize(Policy = "OperatorPolicy")]
    public async Task<ActionResult<ApiResponse<PromotionDto>>> GetById(
        int companyId, int id, CancellationToken ct = default)
    {
        if (!CanAccessCompany(companyId))
            return Forbid();

        var item = await promotionService.GetByIdAsync(companyId, id, ct);
        if (item is null)
            return NotFound(ApiResponse<PromotionDto>.Fail("Promotion not found."));

        return Ok(ApiResponse<PromotionDto>.Ok(item));
    }

    [HttpPost]
    [Authorize(Policy = "OperatorPolicy")]
    public async Task<ActionResult<ApiResponse<PromotionDto>>> Create(
        int companyId, [FromBody] SavePromotionRequest request, CancellationToken ct = default)
    {
        if (!CanAccessCompany(companyId))
            return Forbid();

        try
        {
            var created = await promotionService.CreateAsync(companyId, request, ct);
            return Ok(ApiResponse<PromotionDto>.Ok(created));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(ApiResponse<PromotionDto>.Fail(ex.Message));
        }
        catch (InvalidOperationException ex)
        {
            // Typical Npgsql: Cannot write DateTime with Kind=Unspecified to PostgreSQL type 'timestamp with time zone'
            return BadRequest(ApiResponse<PromotionDto>.Fail(ex.Message));
        }
    }

    [HttpPut("{id:int}")]
    [Authorize(Policy = "OperatorPolicy")]
    public async Task<ActionResult<ApiResponse<PromotionDto>>> Update(
        int companyId, int id, [FromBody] SavePromotionRequest request, CancellationToken ct = default)
    {
        if (!CanAccessCompany(companyId))
            return Forbid();

        try
        {
            var updated = await promotionService.UpdateAsync(companyId, id, request, ct);
            return Ok(ApiResponse<PromotionDto>.Ok(updated));
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(ApiResponse<PromotionDto>.Fail(ex.Message));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(ApiResponse<PromotionDto>.Fail(ex.Message));
        }
        catch (InvalidOperationException ex)
        {
            // Typical Npgsql: Cannot write DateTime with Kind=Unspecified to PostgreSQL type 'timestamp with time zone'
            return BadRequest(ApiResponse<PromotionDto>.Fail(ex.Message));
        }
    }

    /// <summary>Soft-deletes (sets IsActive = false).</summary>
    [HttpDelete("{id:int}")]
    [Authorize(Policy = "OperatorPolicy")]
    public async Task<ActionResult<ApiResponse<object>>> Delete(
        int companyId, int id, CancellationToken ct = default)
    {
        if (!CanAccessCompany(companyId))
            return Forbid();

        try
        {
            await promotionService.DeleteAsync(companyId, id, ct);
            return Ok(ApiResponse.OkEmpty());
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(ApiResponse<object>.Fail(ex.Message));
        }
    }

    private bool CanAccessCompany(int companyId)
    {
        if (User.IsInRole("PlatformAdmin"))
            return true;

        // Members are scoped by their token company claim when present.
        var claim = User.FindFirstValue("companyId");
        if (claim is null)
            return User.IsInRole("Member"); // some member tokens may omit claim; service still filters by route companyId

        return int.TryParse(claim, out var userCompanyId) && userCompanyId == companyId;
    }
}
