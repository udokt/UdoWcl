using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Services;

namespace UdoWcl.ApiService.Controllers;

/// <summary>Product names and lines captured from receipts. Company-scoped; never available to members or cashiers.</summary>
[ApiController]
[Route("api/companies/{companyId:int}")]
[Authorize(Policy = "OperatorPolicy")]
public class ReceiptLinesController(IReceiptLineService service) : ControllerBase
{
    /// <summary>The receipt id is a query value because some providers' ids are not safe in a path.</summary>
    [HttpGet("receipt-lines")]
    public async Task<ActionResult<ApiResponse<ReceiptLinesDto>>> GetLines(
        int companyId, [FromQuery] string receiptId, CancellationToken ct = default)
    {
        if (!IsOwnCompany(companyId)) return Forbid();
        var result = await service.GetLinesAsync(companyId, receiptId, ct);
        return result is null
            ? NotFound(ApiResponse<ReceiptLinesDto>.Fail("ReceiptNotFound"))
            : Ok(ApiResponse<ReceiptLinesDto>.Ok(result));
    }

    [HttpGet("receipt-lines/coverage")]
    public async Task<ActionResult<ApiResponse<List<LineCoverageDto>>>> GetCoverage(
        int companyId, [FromQuery] int days = 30, CancellationToken ct = default)
    {
        if (!IsOwnCompany(companyId)) return Forbid();
        var result = await service.GetCoverageAsync(companyId, Math.Clamp(days, 1, 366), ct);
        return Ok(ApiResponse<List<LineCoverageDto>>.Ok(result));
    }

    [HttpGet("products")]
    public async Task<ActionResult<ApiResponse<PagedResult<CompanyProductDto>>>> GetProducts(
        int companyId, [FromQuery] string? search = null,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default)
    {
        if (!IsOwnCompany(companyId)) return Forbid();
        if (page < 1) page = 1;
        if (pageSize is < 1 or > 100) pageSize = 50;
        var result = await service.GetProductsAsync(companyId, search, page, pageSize, ct);
        return Ok(ApiResponse<PagedResult<CompanyProductDto>>.Ok(result));
    }

    /// <summary>Permanently removes a name that contains personal or sensitive data.</summary>
    [HttpDelete("products/{productId:int}/name")]
    public async Task<ActionResult<ApiResponse<object>>> RemoveProductName(
        int companyId, int productId, CancellationToken ct = default)
    {
        if (!IsOwnCompany(companyId)) return Forbid();
        var removed = await service.RemoveProductNameAsync(companyId, productId,
            User.FindFirstValue(ClaimTypes.NameIdentifier), HttpContext.Connection.RemoteIpAddress?.ToString(), ct);
        return removed ? Ok(ApiResponse.OkEmpty()) : NotFound(ApiResponse.Fail("ProductNotFound"));
    }

    private bool IsOwnCompany(int companyId) =>
        User.IsInRole("PlatformAdmin")
        || (int.TryParse(User.FindFirstValue("companyId"), out var own) && own == companyId);
}
