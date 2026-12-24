using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Services;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.Tests;

public class ContentInteractionServiceTests
{
    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private static async Task<Member> SeedMemberAsync(AppDbContext db)
    {
        var company = new Company { Name = "Co", VatNumber = "VT", Email = "c@x", Phone = "p" };
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        var member = new Member { CompanyId = company.Id, MobileNumber = "6900000001" };
        db.Members.Add(member);
        await db.SaveChangesAsync();
        return member;
    }

    [Fact]
    public async Task RecordBatchAsync_PersistsValidEvents_WithCorrectFields()
    {
        await using var db = CreateContext();
        var member = await SeedMemberAsync(db);
        var service = new ContentInteractionService(db);

        var recorded = await service.RecordBatchAsync(member.CompanyId, member.Id,
        [
            new RecordInteractionRequest("Promotion", 10, "Impression"),
            new RecordInteractionRequest("SpecialOffer", 20, "Click", StoreId: 3)
        ]);

        Assert.Equal(2, recorded);

        var rows = await db.ContentInteractions.OrderBy(r => r.ContentId).ToListAsync();
        Assert.Equal(2, rows.Count);

        Assert.Equal(ContentInteractionType.Promotion, rows[0].ContentType);
        Assert.Equal(10, rows[0].ContentId);
        Assert.Equal(ContentInteractionEventType.Impression, rows[0].EventType);
        Assert.Null(rows[0].StoreId);
        Assert.Equal(member.Id, rows[0].MemberId);
        Assert.Equal(member.CompanyId, rows[0].CompanyId);

        Assert.Equal(ContentInteractionType.SpecialOffer, rows[1].ContentType);
        Assert.Equal(20, rows[1].ContentId);
        Assert.Equal(ContentInteractionEventType.Click, rows[1].EventType);
        Assert.Equal(3, rows[1].StoreId);
    }

    [Fact]
    public async Task RecordBatchAsync_SkipsInvalidEntries_ButPersistsTheRest()
    {
        await using var db = CreateContext();
        var member = await SeedMemberAsync(db);
        var service = new ContentInteractionService(db);

        var recorded = await service.RecordBatchAsync(member.CompanyId, member.Id,
        [
            new RecordInteractionRequest("NotAContentType", 1, "Impression"),   // bad ContentType
            new RecordInteractionRequest("Promotion", 2, "Conversion"),         // no such EventType
            new RecordInteractionRequest("Promotion", 0, "Impression"),         // non-positive ContentId
            new RecordInteractionRequest("Promotion", 99, "Dismiss")            // valid
        ]);

        Assert.Equal(1, recorded);

        var row = await db.ContentInteractions.SingleAsync();
        Assert.Equal(99, row.ContentId);
        Assert.Equal(ContentInteractionEventType.Dismiss, row.EventType);
    }

    [Fact]
    public async Task RecordBatchAsync_ReturnsZero_AndWritesNothing_WhenAllEntriesInvalid()
    {
        await using var db = CreateContext();
        var member = await SeedMemberAsync(db);
        var service = new ContentInteractionService(db);

        var recorded = await service.RecordBatchAsync(member.CompanyId, member.Id,
        [
            new RecordInteractionRequest("Bogus", 1, "Impression"),
            new RecordInteractionRequest("Promotion", -1, "Click")
        ]);

        Assert.Equal(0, recorded);
        Assert.Empty(await db.ContentInteractions.ToListAsync());
    }

    [Fact]
    public async Task RecordBatchAsync_ReturnsZero_ForEmptyInput()
    {
        await using var db = CreateContext();
        var member = await SeedMemberAsync(db);
        var service = new ContentInteractionService(db);

        var recorded = await service.RecordBatchAsync(member.CompanyId, member.Id, []);

        Assert.Equal(0, recorded);
    }

    [Fact]
    public async Task RecordBatchAsync_ClampsFutureOccurredAt_ToNow()
    {
        await using var db = CreateContext();
        var member = await SeedMemberAsync(db);
        var service = new ContentInteractionService(db);

        var future = DateTime.UtcNow.AddDays(5);
        await service.RecordBatchAsync(member.CompanyId, member.Id,
        [
            new RecordInteractionRequest("Promotion", 1, "Impression", OccurredAt: future)
        ]);

        var row = await db.ContentInteractions.SingleAsync();
        Assert.True(row.OccurredAt <= DateTime.UtcNow);
        Assert.True(row.OccurredAt > DateTime.UtcNow.AddSeconds(-5));
    }

    [Fact]
    public async Task RecordBatchAsync_ClampsOldOccurredAt_ToMaxBackdateWindow()
    {
        await using var db = CreateContext();
        var member = await SeedMemberAsync(db);
        var service = new ContentInteractionService(db);

        var veryOld = DateTime.UtcNow.AddDays(-365);
        await service.RecordBatchAsync(member.CompanyId, member.Id,
        [
            new RecordInteractionRequest("Promotion", 1, "Impression", OccurredAt: veryOld)
        ]);

        var row = await db.ContentInteractions.SingleAsync();
        var expectedFloor = DateTime.UtcNow.AddDays(-30);
        // Clamped to "now - 30 days", not left at the raw client-supplied value.
        Assert.True(row.OccurredAt > expectedFloor.AddMinutes(-1));
    }
}
