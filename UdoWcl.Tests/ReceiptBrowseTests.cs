using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using UdoWcl.ApiService.EngineNo9;
using UdoWcl.ApiService.Services;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;
using UdoWcl.Models.Enums;
using UdoWcl.Tests.Fakes;
using Xunit;

namespace UdoWcl.Tests;

public class ReceiptBrowseTests
{
    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new AppDbContext(options);
    }

    private static ReceiptService CreateService(AppDbContext db) =>
        new(db, new QrSelector(new TestHttpClientFactory()),
            new PointsEngine(db, NullLogger<PointsEngine>.Instance, new FakeSmsSender(), new IdempotencyService(db), new FakeAuthService()),
            new IdempotencyService(db), new SpecialOfferEngine(db, new IdempotencyService(db)));

    private sealed class TestHttpClientFactory : System.Net.Http.IHttpClientFactory
    {
        public System.Net.Http.HttpClient CreateClient(string name) => new();
    }

    private static Store NewStore(int companyId, string name) =>
        new() { CompanyId = companyId, BusinessName = name, VatNumber = "V" + name, ZipCode = "10000", Address = "A", City = "C", Region = "R", Phone = "p", Email = "e@x" };

    private static Member NewMember(int companyId, string mobile, string? first = null, string? last = null) =>
        new() { CompanyId = companyId, MobileNumber = mobile, FirstName = first, LastName = last, ProfileCompleted = true };

    private static Receipt NewReceipt(string id, int memberId, int storeId, DateTime when, decimal value = 10m, int points = 5) =>
        new()
        {
            Id = id,
            MemberId = memberId,
            StoreId = storeId,
            TaxMachineSerial = "TM-" + storeId,
            TotalValue = value,
            PointsAwarded = points,
            ReceiptDateTime = DateTime.SpecifyKind(when, DateTimeKind.Utc)
        };

    private static async Task<(int companyId, int storeA, int storeB, int memberId)> SeedAsync(AppDbContext db)
    {
        var company = new Company { Name = "C", VatNumber = "V", Email = "e@x", Phone = "p" };
        var other = new Company { Name = "Other", VatNumber = "V2", Email = "e2@x", Phone = "p2" };
        db.Companies.AddRange(company, other);
        await db.SaveChangesAsync();

        var storeA = NewStore(company.Id, "Alpha");
        var storeB = NewStore(company.Id, "Beta");
        var storeOther = NewStore(other.Id, "Gamma");
        db.Stores.AddRange(storeA, storeB, storeOther);

        var member = NewMember(company.Id, "6911111111", "John", "Doe");
        var member2 = NewMember(company.Id, "6922222222", "Jane", "Smith");
        var memberOther = NewMember(other.Id, "6933333333");
        db.Members.AddRange(member, member2, memberOther);
        await db.SaveChangesAsync();

        db.Receipts.AddRange(
            NewReceipt("r1", member.Id, storeA.Id, new DateTime(2025, 1, 10)),
            NewReceipt("r2", member2.Id, storeB.Id, new DateTime(2025, 1, 15)),
            NewReceipt("r3", member.Id, storeA.Id, new DateTime(2025, 2, 1)),
            NewReceipt("rOther", memberOther.Id, storeOther.Id, new DateTime(2025, 1, 12)));
        await db.SaveChangesAsync();

        return (company.Id, storeA.Id, storeB.Id, member.Id);
    }

    [Fact]
    public async Task ReturnsOnlyReceiptsForTheCompany()
    {
        await using var db = CreateContext();
        var (companyId, _, _, _) = await SeedAsync(db);
        var service = CreateService(db);

        var result = await service.GetCompanyReceiptsAsync(companyId, null, null, null, null, null, 1, 25, true);

        Assert.Equal(3, result.Page.TotalCount);
        Assert.DoesNotContain(result.Page.Items, r => r.Id == "rOther");
        Assert.Equal(3, result.Summary!.Count);
    }

    [Fact]
    public async Task FiltersByStore()
    {
        await using var db = CreateContext();
        var (companyId, storeA, _, _) = await SeedAsync(db);
        var service = CreateService(db);

        var result = await service.GetCompanyReceiptsAsync(companyId, null, null, storeA, null, null, 1, 25, false);

        Assert.Equal(2, result.Page.TotalCount);
        Assert.All(result.Page.Items, r => Assert.Equal(storeA, r.StoreId));
    }

    [Fact]
    public async Task FiltersByMemberSearch_OnMobile()
    {
        await using var db = CreateContext();
        var (companyId, _, _, _) = await SeedAsync(db);
        var service = CreateService(db);

        var result = await service.GetCompanyReceiptsAsync(companyId, null, null, null, null, "6922", 1, 25, false);

        Assert.Single(result.Page.Items);
        Assert.Equal("r2", result.Page.Items[0].Id);
    }

    [Fact]
    public async Task FiltersByMemberSearch_OnName()
    {
        await using var db = CreateContext();
        var (companyId, _, _, _) = await SeedAsync(db);
        var service = CreateService(db);

        var result = await service.GetCompanyReceiptsAsync(companyId, null, null, null, null, "doe", 1, 25, false);

        Assert.Equal(2, result.Page.TotalCount);
        Assert.All(result.Page.Items, r => Assert.Equal("John Doe", r.MemberName));
    }

    [Fact]
    public async Task DateRange_IsFromInclusive_ToExclusive()
    {
        await using var db = CreateContext();
        var (companyId, _, _, _) = await SeedAsync(db);
        var service = CreateService(db);

        // from = 2025-01-10 (inclusive) to = 2025-02-01 (exclusive) → includes r1 and r2 only.
        var from = new DateTime(2025, 1, 10, 0, 0, 0, DateTimeKind.Utc);
        var to = new DateTime(2025, 2, 1, 0, 0, 0, DateTimeKind.Utc);
        var result = await service.GetCompanyReceiptsAsync(companyId, from, to, null, null, null, 1, 25, false);

        Assert.Equal(2, result.Page.TotalCount);
        Assert.Contains(result.Page.Items, r => r.Id == "r1");
        Assert.DoesNotContain(result.Page.Items, r => r.Id == "r3");
    }

    [Fact]
    public async Task Paging_SplitsResultsAndReportsTotal()
    {
        await using var db = CreateContext();
        var (companyId, _, _, _) = await SeedAsync(db);
        var service = CreateService(db);

        var page1 = await service.GetCompanyReceiptsAsync(companyId, null, null, null, null, null, 1, 2, false);
        var page2 = await service.GetCompanyReceiptsAsync(companyId, null, null, null, null, null, 2, 2, false);

        Assert.Equal(3, page1.Page.TotalCount);
        Assert.Equal(2, page1.Page.Items.Count);
        Assert.Single(page2.Page.Items);
        // Newest first: r3 (Feb 1) should be first.
        Assert.Equal("r3", page1.Page.Items[0].Id);
    }

    [Fact]
    public async Task Summary_AggregatesAcrossFilterNotJustPage()
    {
        await using var db = CreateContext();
        var (companyId, _, _, _) = await SeedAsync(db);
        var service = CreateService(db);

        var result = await service.GetCompanyReceiptsAsync(companyId, null, null, null, null, null, 1, 1, true);

        Assert.Single(result.Page.Items);
        Assert.Equal(3, result.Summary!.Count);
        Assert.Equal(30m, result.Summary.TotalValue);
        Assert.Equal(15, result.Summary.TotalPoints);
    }

    [Fact]
    public async Task PointsRuleName_ComesFromEarnLedger_AndFallsBackToNotes()
    {
        await using var db = CreateContext();
        var (companyId, storeA, _, memberId) = await SeedAsync(db);

        var rule = new PointsRule { CompanyId = companyId, Name = "Diesel 2x", TriggerType = "PerEuro" };
        db.PointsRules.Add(rule);
        await db.SaveChangesAsync();

        db.MemberTransactions.AddRange(
            new MemberTransaction
            {
                MemberId = memberId,
                TransactionKind = "PointsEarned",
                Points = 5,
                ReceiptId = "r1",
                PointsRuleId = rule.Id,
                Notes = "Old name"
            },
            new MemberTransaction
            {
                MemberId = memberId,
                TransactionKind = "PointsEarned",
                Points = 5,
                ReceiptId = "r3",
                PointsRuleId = null,
                Notes = "Deleted rule"
            });
        await db.SaveChangesAsync();

        var result = await CreateService(db).GetCompanyReceiptsAsync(companyId, null, null, null, null, null, 1, 25, false);
        var byId = result.Page.Items.ToDictionary(r => r.Id);

        Assert.Equal("Diesel 2x", byId["r1"].PointsRuleName);
        Assert.Equal("Deleted rule", byId["r3"].PointsRuleName);
        Assert.Null(byId["r2"].PointsRuleName);
        Assert.Equal(storeA, byId["r1"].StoreId);
    }
}
