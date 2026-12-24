using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Services;

namespace UdoWcl.ApiService.Controllers;

[ApiController]
[Route("api/companies/{companyId:int}/dashboard")]
[Authorize(Roles = "PlatformAdmin,Operator")]
public class DashboardController(IDashboardService dashboard) : ControllerBase
{
    /// <summary>
    /// Homepage figures for the company. Period is last-month (default), this-month, last-7-days or last-30-days.
    /// </summary>
    [HttpGet("overview")]
    public async Task<ActionResult<ApiResponse<DashboardOverviewResponse>>> Overview(
        int companyId, [FromQuery] string? period, CancellationToken ct)
    {
        if (!CanAccessCompany(companyId))
            return Forbid();

        var overview = await dashboard.GetOverviewAsync(companyId, period, utcNow: null, ct);
        return Ok(ApiResponse<DashboardOverviewResponse>.Ok(overview));
    }

    private bool CanAccessCompany(int companyId)
    {
        if (User.IsInRole("PlatformAdmin"))
            return true;

        var claim = User.FindFirstValue("companyId");
        return int.TryParse(claim, out var userCompanyId) && userCompanyId == companyId;
    }
}
