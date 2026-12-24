using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Services;

public class IdempotencyService : IIdempotencyService
{
    private readonly AppDbContext db;
    public IdempotencyService(AppDbContext db) => this.db = db;

    public Task<IdempotencyKey?> GetAsync(string scope, string key)
        => db.IdempotencyKeys
            .FirstOrDefaultAsync(k => k.Scope == scope && k.Key == key);

    public void AddToContext(IdempotencyKey entity)
    {
        db.IdempotencyKeys.Add(entity);
    }
}
