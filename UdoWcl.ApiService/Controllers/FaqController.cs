using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Services;

namespace UdoWcl.ApiService.Controllers;

[ApiController]
[Route("api/companies/{companyId:int}/faq")]
public class FaqController(IFaqService faqService) : ControllerBase
{
    /// <summary>Members and Operators can read FAQs for their company.</summary>
    [HttpGet]
    [Authorize(Policy = "AnyAuthPolicy")]
    public async Task<ActionResult<ApiResponse<IEnumerable<FaqItemDto>>>> Get(int companyId)
    {
        var items = await faqService.GetByCompanyAsync(companyId);
        return Ok(ApiResponse<IEnumerable<FaqItemDto>>.Ok(items));
    }

    /// <summary>PlatformAdmin creates FAQ items for a company.</summary>
    [HttpPost]
    [Authorize(Policy = "OperatorPolicy")]
    public async Task<ActionResult<ApiResponse<FaqItemDto>>> Create(int companyId, CreateFaqItemRequest request)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;
        var dto = await faqService.CreateAsync(companyId, request, userId);
        return Ok(ApiResponse<FaqItemDto>.Ok(dto));
    }

    [HttpPut("{id:int}")]
    [Authorize(Policy = "OperatorPolicy")]
    public async Task<ActionResult<ApiResponse<object>>> Update(int companyId, int id, UpdateFaqItemRequest request)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;
        await faqService.UpdateAsync(companyId, id, request, userId);
        return Ok(ApiResponse.OkEmpty());
    }

    [HttpDelete("{id:int}")]
    [Authorize(Policy = "OperatorPolicy")]
    public async Task<ActionResult<ApiResponse<object>>> Delete(int companyId, int id)
    {
        await faqService.DeleteAsync(companyId, id);
        return Ok(ApiResponse.OkEmpty());
    }
}
