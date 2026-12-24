using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Services.Qivos;

namespace UdoWcl.ApiService.Controllers.Qivos;

[ApiController]
[Route("api/qivos/members")]
[Authorize(Roles = "PlatformAdmin,Operator")]
public class QivosMembersController(IQivosService qivos) : ControllerBase
{
    private const int DefaultPageSize = 50;

    /// <summary>Paged member list with optional search.</summary>
    [HttpGet]
    public async Task<ActionResult<ApiResponse<QivosPagedResult<QivosMemberSummaryDto>>>> GetAll(
        [FromQuery] string? search,
        [FromQuery] int page = 1,
        [FromQuery] int size = DefaultPageSize)
    {
        var result = await qivos.GetMembersAsync(search, page, Math.Clamp(size, 1, 200));
        return Ok(ApiResponse<QivosPagedResult<QivosMemberSummaryDto>>.Ok(result));
    }

    /// <summary>Member detail by UUID.</summary>
    [HttpGet("{memberQid:guid}")]
    public async Task<ActionResult<ApiResponse<QivosMemberDetailDto>>> GetOne(Guid memberQid)
    {
        var member = await qivos.GetMemberAsync(memberQid);
        if (member is null)
            return NotFound(ApiResponse<QivosMemberDetailDto>.Fail("QivosMemberNotFound"));
        return Ok(ApiResponse<QivosMemberDetailDto>.Ok(member));
    }

    /// <summary>Paged point logs for a member.</summary>
    [HttpGet("{memberQid:guid}/pointlogs")]
    public async Task<ActionResult<ApiResponse<QivosPagedResult<QivosPointLogDto>>>> GetPointLogs(
        Guid memberQid,
        [FromQuery] int page = 1,
        [FromQuery] int size = DefaultPageSize)
    {
        var result = await qivos.GetPointLogsAsync(memberQid, page, Math.Clamp(size, 1, 200));
        return Ok(ApiResponse<QivosPagedResult<QivosPointLogDto>>.Ok(result));
    }

    /// <summary>Paged coupons for a member.</summary>
    [HttpGet("{memberQid:guid}/coupons")]
    public async Task<ActionResult<ApiResponse<QivosPagedResult<QivosCouponDto>>>> GetCoupons(
        Guid memberQid,
        [FromQuery] int page = 1,
        [FromQuery] int size = DefaultPageSize)
    {
        var result = await qivos.GetCouponsAsync(memberQid, page, Math.Clamp(size, 1, 200));
        return Ok(ApiResponse<QivosPagedResult<QivosCouponDto>>.Ok(result));
    }

    /// <summary>Paged transactions for a member.</summary>
    [HttpGet("{memberQid:guid}/transactions")]
    public async Task<ActionResult<ApiResponse<QivosPagedResult<QivosTransactionDto>>>> GetTransactions(
        Guid memberQid,
        [FromQuery] int page = 1,
        [FromQuery] int size = DefaultPageSize)
    {
        var result = await qivos.GetTransactionsAsync(memberQid, page, Math.Clamp(size, 1, 200));
        return Ok(ApiResponse<QivosPagedResult<QivosTransactionDto>>.Ok(result));
    }
}
