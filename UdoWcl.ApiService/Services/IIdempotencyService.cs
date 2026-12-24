using System.Threading.Tasks;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Services;

public interface IIdempotencyService
{
    Task<IdempotencyKey?> GetAsync(string scope, string key);
    // Add entity to the current DbContext/transaction without calling SaveChanges.
    void AddToContext(IdempotencyKey entity);
}
