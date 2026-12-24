using UdoWcl.ApiService.DTOs;

namespace UdoWcl.ApiService.Services;

public interface IDashboardService
{
    /// <summary>
    /// Company-scoped homepage figures. <paramref name="utcNow"/> is for tests; production passes null.
    /// </summary>
    Task<DashboardOverviewResponse> GetOverviewAsync(
        int companyId, string? period, DateTime? utcNow = null, CancellationToken ct = default);
}
