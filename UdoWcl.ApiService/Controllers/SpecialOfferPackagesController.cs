using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Services;

namespace UdoWcl.ApiService.Controllers;

/// <summary>Choice packages: several special offers unlocked by one purchase, member picks one.</summary>
[ApiController]
[Route("api/companies/{companyId:int}/special-offer-packages")]
[Authorize(Policy = "OperatorPolicy")]
public class SpecialOfferPackagesController(
    ISpecialOfferPackageService packages, ISpecialOfferReportService reports) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<List<SpecialOfferPackageDto>>>> GetAll(
        int companyId, CancellationToken ct = default)
    {
        if (!CanAccessCompany(companyId)) return Forbid();
        return Ok(ApiResponse<List<SpecialOfferPackageDto>>.Ok(await packages.GetAllAsync(companyId, ct)));
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<ApiResponse<SpecialOfferPackageDto>>> Get(
        int companyId, int id, CancellationToken ct = default)
    {
        if (!CanAccessCompany(companyId)) return Forbid();
        var dto = await packages.GetAsync(companyId, id, ct);
        return dto is null
            ? NotFound(ApiResponse<SpecialOfferPackageDto>.Fail("Package not found."))
            : Ok(ApiResponse<SpecialOfferPackageDto>.Ok(dto));
    }

    [HttpPost]
    public async Task<ActionResult<ApiResponse<SpecialOfferPackageDto>>> Create(
        int companyId, [FromBody] SaveSpecialOfferPackageRequest request, CancellationToken ct = default)
    {
        if (!CanAccessCompany(companyId)) return Forbid();
        return ToResult(await packages.CreateAsync(companyId, request, ct));
    }

    [HttpPut("{id:int}")]
    public async Task<ActionResult<ApiResponse<SpecialOfferPackageDto>>> Update(
        int companyId, int id, [FromBody] SaveSpecialOfferPackageRequest request, CancellationToken ct = default)
    {
        if (!CanAccessCompany(companyId)) return Forbid();
        return ToResult(await packages.UpdateAsync(companyId, id, request, ct));
    }

    /// <summary>Ungroup: options stay as standalone offers. 409 once the package has history.</summary>
    [HttpDelete("{id:int}")]
    public async Task<ActionResult<ApiResponse<SpecialOfferPackageDto>>> Delete(
        int companyId, int id, CancellationToken ct = default)
    {
        if (!CanAccessCompany(companyId)) return Forbid();
        return ToResult(await packages.DeleteAsync(companyId, id, ct));
    }

    [HttpPost("{id:int}/options")]
    public async Task<ActionResult<ApiResponse<SpecialOfferPackageDto>>> AddOptions(
        int companyId, int id, [FromBody] AddSpecialOfferPackageOptionsRequest request, CancellationToken ct = default)
    {
        if (!CanAccessCompany(companyId)) return Forbid();
        return ToResult(await packages.AddOptionsAsync(companyId, id, request.OfferIds, ct));
    }

    [HttpDelete("{id:int}/options/{offerId:int}")]
    public async Task<ActionResult<ApiResponse<SpecialOfferPackageDto>>> RemoveOption(
        int companyId, int id, int offerId, CancellationToken ct = default)
    {
        if (!CanAccessCompany(companyId)) return Forbid();
        return ToResult(await packages.RemoveOptionAsync(companyId, id, offerId, ct));
    }

    [HttpPut("{id:int}/stations")]
    public async Task<ActionResult<ApiResponse<SpecialOfferPackageDto>>> UpsertStation(
        int companyId, int id, [FromBody] SaveSpecialOfferPackageStationRequest request, CancellationToken ct = default)
    {
        if (!CanAccessCompany(companyId)) return Forbid();
        return ToResult(await packages.UpsertStationAsync(companyId, id, request, ct));
    }

    [HttpDelete("{id:int}/stations/{storeId:int}")]
    public async Task<ActionResult<ApiResponse<SpecialOfferPackageDto>>> RemoveStation(
        int companyId, int id, int storeId, CancellationToken ct = default)
    {
        if (!CanAccessCompany(companyId)) return Forbid();
        return ToResult(await packages.RemoveStationAsync(companyId, id, storeId, ct));
    }

    /// <summary>Per-purchase (cycle) report: take-up, choice mix, availability and cost.</summary>
    [HttpGet("{id:int}/report")]
    public async Task<ActionResult<ApiResponse<SpecialOfferPackageReportDto>>> GetReport(
        int companyId, int id, [FromQuery] DateOnly? from = null, [FromQuery] DateOnly? to = null,
        CancellationToken ct = default)
    {
        if (!CanAccessCompany(companyId)) return Forbid();

        if (!SpecialOfferReportRange.TryResolve(from, to, DateTime.UtcNow, out var range, out var error))
            return BadRequest(ApiResponse<object>.Fail(error!));

        var report = await reports.GetPackageReportAsync(companyId, id, range, ct);
        return report is null
            ? NotFound(ApiResponse<SpecialOfferPackageReportDto>.Fail("Package not found."))
            : Ok(ApiResponse<SpecialOfferPackageReportDto>.Ok(report));
    }

    private ActionResult<ApiResponse<SpecialOfferPackageDto>> ToResult(SpecialOfferPackageResult result)
    {
        if (result.NotFound) return NotFound(ApiResponse<SpecialOfferPackageDto>.Fail(result.Error!));
        if (result.Conflict) return Conflict(ApiResponse<SpecialOfferPackageDto>.Fail(result.Error!));
        if (result.Error is not null) return BadRequest(ApiResponse<SpecialOfferPackageDto>.Fail(result.Error));
        return Ok(result.Package is null
            ? ApiResponse<SpecialOfferPackageDto>.Ok(null!)
            : ApiResponse<SpecialOfferPackageDto>.Ok(result.Package));
    }

    private bool CanAccessCompany(int companyId)
    {
        if (User.IsInRole("PlatformAdmin")) return true;
        var claim = User.FindFirstValue("companyId");
        return int.TryParse(claim, out var userCompanyId) && userCompanyId == companyId;
    }
}
