using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.Services;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.Tests;

public class CreditNoteServiceTests
{
    [Fact]
    public void CreditInvoiceValue_IsHalfRoundedAwayFromZero()
    {
        Assert.Equal(5.00m, CreditNotePeriod.CreditInvoiceValue(10m));
        Assert.Equal(5.01m, CreditNotePeriod.CreditInvoiceValue(10.01m));
        Assert.Equal(0.51m, CreditNotePeriod.CreditInvoiceValue(1.01m));
    }

    [Fact]
    public void PreviousMonth_UsesGreekLocalTime_AndRollsYearInJanuary()
    {
        var october = new DateTime(2026, 10, 7, 5, 0, 0, DateTimeKind.Utc);
        Assert.Equal((2026, 9), CreditNotePeriod.PreviousMonth(october));

        var newYearAthens = new DateTime(2025, 12, 31, 22, 30, 0, DateTimeKind.Utc);
        Assert.Equal((2025, 12), CreditNotePeriod.PreviousMonth(newYearAthens));
    }

    [Fact]
    public void ToUtcRange_UsesAthensOffset()
    {
        var (start, end) = CreditNotePeriod.ToUtcRange(2026, 9);
        Assert.Equal(new DateTime(2026, 8, 31, 21, 0, 0, DateTimeKind.Utc), start);
        Assert.Equal(new DateTime(2026, 9, 30, 21, 0, 0, DateTimeKind.Utc), end);
    }

    [Fact]
    public async Task Report_IncludesOnlyUsedUntieredCoupons_InGreekMonthAndGroup()
    {
        await using var db = CreateContext();
        var (company, north, south, store, otherStore, openCoupon, tiered) = await SeedAsync(db);
        var service = new CreditNoteService(db);

        db.Redemptions.AddRange(
            Used(company, store, openCoupon, "A-1", 4m, new DateTime(2026, 8, 31, 21, 0, 0, DateTimeKind.Utc)),
            Used(company, store, openCoupon, "A-2", 4m, new DateTime(2026, 9, 15, 10, 0, 0, DateTimeKind.Utc)),
            Used(company, store, openCoupon, "LATE", 9m, new DateTime(2026, 9, 30, 21, 0, 0, DateTimeKind.Utc)),
            Used(company, store, openCoupon, "EARLY", 9m, new DateTime(2026, 8, 31, 20, 59, 0, DateTimeKind.Utc)),
            Used(company, store, tiered, "TIER", 4m, new DateTime(2026, 9, 10, 10, 0, 0, DateTimeKind.Utc)),
            Used(company, otherStore, openCoupon, "SOUTH", 4m, new DateTime(2026, 9, 10, 10, 0, 0, DateTimeKind.Utc)),
            new Redemption
            {
                MemberId = 1,
                RewardTypeId = openCoupon.Id,
                Status = "Issued",
                CouponCode = "OPEN",
                Value = 4m,
                IssuedAt = new DateTime(2026, 9, 10, 10, 0, 0, DateTimeKind.Utc),
                RedeemedAtStoreId = store.Id
            });
        await db.SaveChangesAsync();

        var stores = await service.GetStoresAsync(company.Id, north.Id, 2026, 9);
        Assert.NotNull(stores);
        Assert.Equal([store.Id], stores!.Select(s => s.Id).ToArray());

        var report = await service.GetReportAsync(company.Id, north.Id, store.Id, 2026, 9);
        Assert.NotNull(report);
        Assert.Equal(store.BusinessName, report!.StoreName);
        Assert.Equal(north.Name, report.GroupName);
        Assert.Equal(2, report.TotalCount);
        Assert.Equal(8m, report.TotalValue);
        Assert.Equal(4m, report.TotalCredit);
        Assert.Equal(["A-1", "A-2"], report.Details.Select(d => d.CouponCode).ToArray());
        Assert.Equal([1, 2], report.Details.Select(d => d.Sequence).ToArray());

        Assert.Null(await service.GetReportAsync(company.Id, south.Id, store.Id, 2026, 9));
        Assert.Null(await service.GetStoresAsync(company.Id, 999, 2026, 9));
    }

    [Fact]
    public async Task SummaryCredit_IsSumOfPerTypeHalves()
    {
        await using var db = CreateContext();
        var (company, north, _, store, _, openCoupon, _) = await SeedAsync(db);
        var odd = new RewardType
        {
            CompanyId = company.Id,
            Name = "Odd",
            RewardKind = "Coupon",
            PointsCost = 10,
            Value = 1.01m
        };
        db.RewardTypes.Add(odd);
        await db.SaveChangesAsync();

        db.Redemptions.AddRange(
            Used(company, store, openCoupon, "A", 10.01m, new DateTime(2026, 9, 2, 8, 0, 0, DateTimeKind.Utc)),
            Used(company, store, odd, "B", 1.01m, new DateTime(2026, 9, 3, 8, 0, 0, DateTimeKind.Utc)));
        await db.SaveChangesAsync();

        var report = await new CreditNoteService(db).GetReportAsync(company.Id, north.Id, store.Id, 2026, 9);
        Assert.NotNull(report);
        Assert.Equal(5.01m, report!.Summary.Single(s => s.CouponName == openCoupon.Name).CreditValue);
        Assert.Equal(0.51m, report.Summary.Single(s => s.CouponName == "Odd").CreditValue);
        Assert.Equal(5.52m, report.TotalCredit);
    }

    private static async Task<(Company Company, StoreGroup North, StoreGroup South, Store Store, Store Other, RewardType Open, RewardType Tiered)> SeedAsync(AppDbContext db)
    {
        var company = new Company { Name = "Demo", VatNumber = "V", Email = "a@a", Phone = "1" };
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        var north = new StoreGroup { CompanyId = company.Id, Name = CreditNotePeriod.North, IsActive = true };
        var south = new StoreGroup { CompanyId = company.Id, Name = CreditNotePeriod.South, IsActive = true };
        var otherGroup = new StoreGroup { CompanyId = company.Id, Name = "ΑΛΛΟ", IsActive = true };
        db.StoreGroups.AddRange(north, south, otherGroup);

        var store = Store(company.Id, "Πρατήριο Βορρά");
        var other = Store(company.Id, "Πρατήριο Νότου");
        db.Stores.AddRange(store, other);

        var member = new Member { CompanyId = company.Id, MobileNumber = "6900000001" };
        db.Members.Add(member);

        var tier = new MemberCategory { CompanyId = company.Id, Name = "Gold", MinLifeTimePoints = 1 };
        db.MemberCategories.Add(tier);
        await db.SaveChangesAsync();

        db.StoreStoreGroups.AddRange(
            new StoreStoreGroup { StoreId = store.Id, StoreGroupId = north.Id },
            new StoreStoreGroup { StoreId = other.Id, StoreGroupId = south.Id });

        var open = new RewardType
        {
            CompanyId = company.Id,
            Name = "Έκπτωση καυσίμου",
            RewardKind = "Coupon",
            PointsCost = 100,
            Value = 4m
        };
        var tiered = new RewardType
        {
            CompanyId = company.Id,
            Name = "Δώρο",
            RewardKind = "Coupon",
            MemberCategoryId = tier.Id,
            PointsCost = 50,
            Value = 4m
        };
        db.RewardTypes.AddRange(open, tiered);
        await db.SaveChangesAsync();

        return (company, north, south, store, other, open, tiered);
    }

    private static Redemption Used(Company company, Store store, RewardType reward, string code, decimal value, DateTime usedAt) =>
        new()
        {
            MemberId = 1,
            RewardTypeId = reward.Id,
            Status = "Used",
            CouponCode = code,
            Value = value,
            UsedAt = usedAt,
            RedeemedAtStoreId = store.Id
        };

    private static Store Store(int companyId, string name) => new()
    {
        CompanyId = companyId,
        BusinessName = name,
        VatNumber = "V",
        ZipCode = "1",
        Address = "A",
        City = "C",
        Region = "R",
        Phone = "P",
        Email = "e@e"
    };

    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }
}
