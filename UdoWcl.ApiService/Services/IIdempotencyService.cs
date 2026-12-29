using System.Threading.Tasks;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Services;

public interface IIdempotencyService
{
    Task<IdempotencyKey?> GetAsync(string scope, string key);
    // Add entity to the current DbContext/transaction without calling SaveChanges.
    void AddToContext(IdempotencyKey entity);
}

public static class IdempotencyKeyExtensions
{
    /// <summary>
    /// Keys are unique across companies, so a stored response must only be replayed to the company
    /// (and, when given, the member) it was created for.
    /// </summary>
    public static bool BelongsTo(this IdempotencyKey key, int companyId, int? memberId = null) =>
        key.CompanyId == companyId && (memberId is null || key.MemberId == memberId);
}
