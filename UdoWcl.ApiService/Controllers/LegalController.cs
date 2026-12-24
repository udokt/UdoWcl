using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Services;

namespace UdoWcl.ApiService.Controllers;

[ApiController]
[Route("api/legal")]
public class LegalController(ILegalDocumentService legalService) : ControllerBase
{
    /// <summary>Public endpoint — consumed by the member website (UdoWcl.Site) and MAUI (mobile).</summary>
    [HttpGet("{slug}")]
    [AllowAnonymous]
    public async Task<ActionResult<ApiResponse<LegalDocumentDto>>> Get(string slug)
    {
        var doc = await legalService.GetBySlugAsync(slug);
        if (doc is null) return NotFound(ApiResponse<LegalDocumentDto>.Fail("NotFound"));
        return Ok(ApiResponse<LegalDocumentDto>.Ok(doc));
    }

    /// <summary>Editor endpoint — PlatformAdmin or Operator.</summary>
    [HttpPut("{slug}")]
    [Authorize(Roles = "PlatformAdmin,Operator")]
    public async Task<ActionResult<ApiResponse<LegalDocumentDto>>> Upsert(
        string slug,
        UpsertLegalDocumentRequest request)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;
        var doc = await legalService.UpsertAsync(slug, request, userId);
        return Ok(ApiResponse<LegalDocumentDto>.Ok(doc));
    }
}
