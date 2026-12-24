using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Services;

namespace UdoWcl.ApiService.Controllers;

[ApiController]
[Route("api/companies/{companyId:int}/credit-notes")]
[Authorize(Roles = "Accounts,PlatformAdmin")]
public class CreditNotesController(ICreditNoteService creditNotes) : ControllerBase
{
    [HttpGet("groups")]
    public async Task<ActionResult<ApiResponse<CreditNoteGroupsDto>>> Groups(int companyId, CancellationToken ct)
    {
        var denied = ForbidWrongCompany(companyId);
        if (denied is not null) return denied;

        return Ok(ApiResponse<CreditNoteGroupsDto>.Ok(await creditNotes.GetGroupsAsync(companyId, ct)));
    }

    [HttpGet("stores")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<CreditNoteStoreOptionDto>>>> Stores(
        int companyId, [FromQuery] int groupId, [FromQuery] int year, [FromQuery] int month, CancellationToken ct)
    {
        var denied = ForbidWrongCompany(companyId);
        if (denied is not null) return denied;
        if (!CreditNotePeriod.IsValidMonth(year, month))
            return BadRequest(ApiResponse<object>.Fail("InvalidPeriod"));

        var stores = await creditNotes.GetStoresAsync(companyId, groupId, year, month, ct);
        if (stores is null)
            return NotFound(ApiResponse<object>.Fail("GroupNotFound"));

        return Ok(ApiResponse<IReadOnlyList<CreditNoteStoreOptionDto>>.Ok(stores));
    }

    [HttpGet("report")]
    public async Task<ActionResult<ApiResponse<CreditNoteReportDto>>> Report(
        int companyId, [FromQuery] int groupId, [FromQuery] int storeId,
        [FromQuery] int year, [FromQuery] int month, CancellationToken ct)
    {
        var denied = ForbidWrongCompany(companyId);
        if (denied is not null) return denied;
        if (!CreditNotePeriod.IsValidMonth(year, month))
            return BadRequest(ApiResponse<object>.Fail("InvalidPeriod"));

        var report = await creditNotes.GetReportAsync(companyId, groupId, storeId, year, month, ct);
        if (report is null)
            return NotFound(ApiResponse<object>.Fail("ReportNotFound"));

        return Ok(ApiResponse<CreditNoteReportDto>.Ok(report));
    }

    private ActionResult? ForbidWrongCompany(int companyId)
    {
        if (User.IsInRole("PlatformAdmin"))
            return null;

        var claim = User.FindFirstValue("companyId");
        if (int.TryParse(claim, out var own) && own == companyId)
            return null;

        return StatusCode(StatusCodes.Status403Forbidden, ApiResponse<object>.Fail("Forbidden"));
    }
}
