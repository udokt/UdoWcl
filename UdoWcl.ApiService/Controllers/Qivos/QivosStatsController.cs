using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Services.Qivos;

namespace UdoWcl.ApiService.Controllers.Qivos;

[ApiController]
[Route("api/qivos/stats")]
[Authorize(Roles = "PlatformAdmin,Operator")]
public class QivosStatsController(IQivosService qivos) : ControllerBase
{
    /// <summary>Aggregate analytics for the Qivos legacy dataset.</summary>
    [HttpGet]
    public async Task<ActionResult<ApiResponse<QivosStatsDto>>> GetStats()
    {
        var stats = await qivos.GetStatsAsync();
        return Ok(ApiResponse<QivosStatsDto>.Ok(stats));
    }
}
