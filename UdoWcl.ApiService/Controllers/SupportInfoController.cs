using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Services;

namespace UdoWcl.ApiService.Controllers;

/// <summary>
/// Support contact info (email/phone) shown to members in the MobileApp "Contact us" /
/// delete-account screens. Backed by the same Company.Email/Phone fields used on the
/// Companies page, so PlatformAdmin and company-scoped Operators can both maintain it.
/// </summary>
[ApiController]
[Route("api/companies/{companyId:int}/support-info")]
[Authorize(Roles = "PlatformAdmin,Operator")]
public class SupportInfoController(ICompanyService companyService) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<SupportInfoDto>>> Get(int companyId)
    {
        var info = await companyService.GetSupportInfoAsync(companyId);
        if (info is null) return NotFound(ApiResponse<SupportInfoDto>.Fail("CompanyNotFound"));
        return Ok(ApiResponse<SupportInfoDto>.Ok(info));
    }

    [HttpPut]
    public async Task<ActionResult<ApiResponse<object>>> Update(int companyId, UpdateSupportInfoRequest request)
    {
        await companyService.UpdateSupportInfoAsync(companyId, request);
        return Ok(ApiResponse.OkEmpty());
    }
}
