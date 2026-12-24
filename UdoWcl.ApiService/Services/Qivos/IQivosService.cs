using UdoWcl.ApiService.DTOs;

namespace UdoWcl.ApiService.Services.Qivos;

public interface IQivosService
{
    Task<QivosPagedResult<QivosMemberSummaryDto>> GetMembersAsync(string? search, int page, int pageSize);
    Task<QivosMemberDetailDto?> GetMemberAsync(Guid memberQid);
    Task<QivosPagedResult<QivosPointLogDto>> GetPointLogsAsync(Guid memberQid, int page, int pageSize);
    Task<QivosPagedResult<QivosCouponDto>> GetCouponsAsync(Guid memberQid, int page, int pageSize);
    Task<QivosPagedResult<QivosTransactionDto>> GetTransactionsAsync(Guid memberQid, int page, int pageSize);
    Task<QivosStatsDto> GetStatsAsync();
}
