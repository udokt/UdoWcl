using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Services;

namespace UdoWcl.ApiService.Controllers;

[ApiController]
[Route("api/companies/{companyId:int}/banned-vats")]
[Authorize(Roles = "PlatformAdmin,Operator")]
public class BannedVatsController(IBannedVatService bannedVatService) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<IEnumerable<BannedVatDto>>>> GetAll(int companyId)
    {
        var items = await bannedVatService.GetByCompanyAsync(companyId);
        return Ok(ApiResponse<IEnumerable<BannedVatDto>>.Ok(items));
    }

    [HttpPost]
    public async Task<ActionResult<ApiResponse<BannedVatDto>>> Create(
        int companyId, CreateBannedVatRequest request)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;
        try
        {
            var dto = await bannedVatService.CreateAsync(companyId, request, userId);
            return Ok(ApiResponse<BannedVatDto>.Ok(dto));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ApiResponse<BannedVatDto>.Fail(ex.Message));
        }
    }

    [HttpDelete("{id:int}")]
    public async Task<ActionResult<ApiResponse<object>>> Delete(int companyId, int id)
    {
        try
        {
            await bannedVatService.DeleteAsync(companyId, id);
            return Ok(ApiResponse.OkEmpty());
        }
        catch (KeyNotFoundException)
        {
            return NotFound(ApiResponse.Fail("BannedVatNotFound"));
        }
    }
}
