using UdoWcl.ApiService.DTOs;

namespace UdoWcl.ApiService.Services;

public interface IPromotionService
{
    Task<IReadOnlyList<PromotionDto>> GetActiveAsync(int companyId, int? memberCategoryId, CancellationToken ct = default);
    Task<IReadOnlyList<PromotionDto>> GetAllAsync(int companyId, CancellationToken ct = default);
    Task<PromotionDto?> GetByIdAsync(int companyId, int id, CancellationToken ct = default);
    Task<PromotionDto> CreateAsync(int companyId, SavePromotionRequest request, CancellationToken ct = default);
    Task<PromotionDto> UpdateAsync(int companyId, int id, SavePromotionRequest request, CancellationToken ct = default);
    Task DeleteAsync(int companyId, int id, CancellationToken ct = default);
}
