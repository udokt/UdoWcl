using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Services;

namespace UdoWcl.ApiService.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = "PlatformAdmin")]
public class CompaniesController(ICompanyService companyService) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<IEnumerable<CompanyDto>>>> GetAll()
    {
        var result = await companyService.GetAllAsync();
        return Ok(ApiResponse<IEnumerable<CompanyDto>>.Ok(result));
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<ApiResponse<CompanyDto>>> GetById(int id)
    {
        var company = await companyService.GetByIdAsync(id);
        if (company is null) return NotFound(ApiResponse<CompanyDto>.Fail("CompanyNotFound"));
        return Ok(ApiResponse<CompanyDto>.Ok(company));
    }

    [HttpPost]
    public async Task<ActionResult<ApiResponse<CompanyDto>>> Create(CreateCompanyRequest request)
    {
        var company = await companyService.CreateAsync(request);
        return CreatedAtAction(nameof(GetById), new { id = company.Id },
            ApiResponse<CompanyDto>.Ok(company));
    }

    [HttpPut("{id:int}")]
    public async Task<ActionResult<ApiResponse<object>>> Update(int id, CreateCompanyRequest request)
    {
        await companyService.UpdateAsync(id, request);
        return Ok(ApiResponse.OkEmpty());
    }

    [HttpDelete("{id:int}")]
    public async Task<ActionResult<ApiResponse<object>>> Deactivate(int id)
    {
        await companyService.DeactivateAsync(id);
        return Ok(ApiResponse.OkEmpty());
    }
}
