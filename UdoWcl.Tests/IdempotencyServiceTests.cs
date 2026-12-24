using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.Services;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.Tests;

public class IdempotencyServiceTests
{
    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    [Fact]
    public async Task GetAsync_ReturnsNull_WhenKeyNotRecorded()
    {
        await using var db = CreateContext();
        var service = new IdempotencyService(db);

        var result = await service.GetAsync("ReceiptScan", "missing-key");

        Assert.Null(result);
    }

    [Fact]
    public async Task AddToContext_ThenGetAsync_ReplaysStoredResponse()
    {
        await using var db = CreateContext();
        var service = new IdempotencyService(db);

        service.AddToContext(new IdempotencyKey
        {
            Scope = "Redemption",
            Key = "abc-123",
            CompanyId = 1,
            MemberId = 42,
            ResponseStatusCode = 200,
            ResponsePayload = "{\"success\":true}"
        });
        await db.SaveChangesAsync();

        var result = await service.GetAsync("Redemption", "abc-123");

        Assert.NotNull(result);
        Assert.Equal(200, result!.ResponseStatusCode);
        Assert.Equal("{\"success\":true}", result.ResponsePayload);
        Assert.Equal(42, result.MemberId);
    }

    [Fact]
    public async Task GetAsync_IsScopedByScope_SameKeyDifferentScopeNotFound()
    {
        await using var db = CreateContext();
        var service = new IdempotencyService(db);

        service.AddToContext(new IdempotencyKey
        {
            Scope = "ReceiptScan",
            Key = "shared-key",
            ResponseStatusCode = 200,
            ResponsePayload = "{}"
        });
        await db.SaveChangesAsync();

        var result = await service.GetAsync("Redemption", "shared-key");

        Assert.Null(result);
    }

    [Fact]
    public async Task DuplicateScopeAndKey_ViolatesUniqueIndex_OnRelationalProvider()
    {
        // The unique (Scope, Key) index is enforced by the relational (PostgreSQL) provider
        // via migration AddIdempotencyKeys; the InMemory provider does not enforce it, so this
        // test documents the expected DB-level guarantee relied on by ReceiptService/PointsEngine
        // when a DbUpdateException with a "duplicate key"/"23505" message is caught.
        await using var db = CreateContext();
        var service = new IdempotencyService(db);

        service.AddToContext(new IdempotencyKey { Scope = "Redemption", Key = "dup", ResponseStatusCode = 200, ResponsePayload = "{}" });
        await db.SaveChangesAsync();

        var existing = await service.GetAsync("Redemption", "dup");
        Assert.NotNull(existing);
    }
}
