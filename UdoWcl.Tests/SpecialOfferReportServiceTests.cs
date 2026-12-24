using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Services;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.Tests;

/// <summary>
/// Covers the operator monitoring figures of <see cref="SpecialOfferReportService"/> — the single
/// source of special-offer metric definitions — plus coupon search and the audited CSV export.
/// </summary>
public class SpecialOfferReportServiceTests
{
    // Summer time: Europe/Athens is UTC+3, so 21:00Z is already the next Greek day.
    private static readonly DateTime Now = new(2025, 6, 20, 9, 0, 0, DateTimeKind.Utc);

    private sealed class FixedClock(DateTime utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(utcNow);
    }

    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new AppDbContext(options);
    }

    private static SpecialOfferReportService CreateService(AppDbContext db, DateTime? now = null)
        => new(db, new FixedClock(now ?? Now));

    private static SpecialOfferReportRange Range(DateOnly from, DateOnly to)
    {
        Assert.True(SpecialOfferReportRange.TryResolve(from, to, Now, out var range, out var error), error);
        return range;
    }

    private static SpecialOfferReportRange June => Range(new DateOnly(2025, 6, 1), new DateOnly(2025, 6, 20));

    private static async Task<(Company company, Store store, Member member)> SeedAsync(AppDbContext db, string suffix = "1")
    {
        var company = new Company { Name = $"C{suffix}", VatNumber = $"V{suffix}", Email = $"e{suffix}@x", Phone = $"p{suffix}" };
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        var store = await AddStoreAsync(db, company.Id, $"Station {suffix}");
        var member = await AddMemberAsync(db, company.Id, $"691000000{suffix}", "Maria", "Papadopoulou");
        return (company, store, member);
    }

    private static async Task<Store> AddStoreAsync(AppDbContext db, int companyId, string name)
    {
        var store = new Store
        {
            CompanyId = companyId, BusinessName = name, VatNumber = name, ZipCode = "11111",
            Address = "Fuel Ave", City = "Athens", Region = "Attica", Phone = "2101111111", Email = "s@test.local"
        };
        db.Stores.Add(store);
        await db.SaveChangesAsync();
        return store;
    }

    private static async Task<Member> AddMemberAsync(
        AppDbContext db, int companyId, string mobile, string? first = null, string? last = null)
    {
        var member = new Member
        {
            CompanyId = companyId, MobileNumber = mobile, FirstName = first, LastName = last,
            ProfileCompleted = true, IsActive = true
        };
        db.Members.Add(member);
        await db.SaveChangesAsync();
        return member;
    }

    private static async Task<SpecialOffer> AddOfferAsync(
        AppDbContext db, int companyId, string name = "Coffee deal", decimal cashPrice = 1.5m,
        bool isActive = true, DateTime? validFrom = null, DateTime? validTo = null)
    {
        var offer = new SpecialOffer
        {
            CompanyId = companyId, Name = name, ProductName = "Coffee", CashPrice = cashPrice,
            TriggerType = "MinLitres", TriggerThreshold = 30m, IsActive = isActive,
            ValidFrom = validFrom, ValidTo = validTo
        };
        db.SpecialOffers.Add(offer);
        await db.SaveChangesAsync();
        return offer;
    }

    private static async Task AddParticipationAsync(
        AppDbContext db, int offerId, int storeId, int allocation, int redeemed = 0, bool isActive = true)
    {
        db.SpecialOfferStores.Add(new SpecialOfferStore
        {
            SpecialOfferId = offerId, StoreId = storeId, Allocation = allocation,
            RedeemedCount = redeemed, IsActive = isActive
        });
        await db.SaveChangesAsync();
    }

    private static int _receiptSeq;

    private static SpecialOfferCoupon Coupon(
        SpecialOffer offer, Member member, Store store, DateTime issuedAt,
        string status = "Issued", DateTime? usedAt = null, DateTime? expiresAt = null,
        string? cancelReason = null, decimal? price = null, string? receiptId = null)
        => new()
        {
            SpecialOfferId = offer.Id,
            MemberId = member.Id,
            StoreId = store.Id,
            QualifyingReceiptId = receiptId ?? $"R{Interlocked.Increment(ref _receiptSeq)}",
            CycleKey = $"{member.Id}:{store.Id}:{issuedAt.Ticks}",
            ProductNameSnapshot = offer.ProductName,
            CashPriceSnapshot = price ?? offer.CashPrice,
            Status = status,
            CancelReason = cancelReason,
            IssuedAt = issuedAt,
            UsedAt = usedAt,
            ExpiresAt = expiresAt
        };

    private static async Task AddCouponsAsync(AppDbContext db, params SpecialOfferCoupon[] coupons)
    {
        db.SpecialOfferCoupons.AddRange(coupons);
        await db.SaveChangesAsync();
    }

    private static DateTime Utc(int day, int hour = 10) => new(2025, 6, day, hour, 0, 0, DateTimeKind.Utc);

    // ── Range ────────────────────────────────────────────────────────────────────

    [Fact]
    public void TryResolve_DefaultsToLast30GreekDays_EvenJustAfterGreekMidnight()
    {
        // 21:30Z on 19 June is 00:30 on 20 June in Athens.
        var now = new DateTime(2025, 6, 19, 21, 30, 0, DateTimeKind.Utc);

        Assert.True(SpecialOfferReportRange.TryResolve(null, null, now, out var range, out _));

        Assert.Equal(new DateOnly(2025, 6, 20), range.To);
        Assert.Equal(new DateOnly(2025, 5, 22), range.From);
        Assert.Equal(30, range.Days);
        Assert.Equal(new DateTime(2025, 5, 21, 21, 0, 0, DateTimeKind.Utc), range.StartUtc);
        Assert.Equal(new DateTime(2025, 6, 20, 21, 0, 0, DateTimeKind.Utc), range.EndUtc);
    }

    [Fact]
    public void TryResolve_RejectsReversedAndOverlongRanges()
    {
        Assert.False(SpecialOfferReportRange.TryResolve(
            new DateOnly(2025, 6, 2), new DateOnly(2025, 6, 1), Now, out _, out var reversed));
        Assert.NotNull(reversed);

        Assert.True(SpecialOfferReportRange.TryResolve(
            new DateOnly(2024, 6, 20), new DateOnly(2025, 6, 20), Now, out _, out _)); // 366 days
        Assert.False(SpecialOfferReportRange.TryResolve(
            new DateOnly(2024, 6, 19), new DateOnly(2025, 6, 20), Now, out _, out var tooLong));
        Assert.NotNull(tooLong);
    }

    // ── Pure metric definitions ─────────────────────────────────────────────────

    [Theory]
    [InlineData(false, -1, 1, 0, "Inactive")]  // switched off wins over everything
    [InlineData(true, 1, 10, 50, "Scheduled")]
    [InlineData(true, -10, -1, 50, "Ended")]
    [InlineData(true, -10, 10, 0, "OutOfStock")]
    [InlineData(true, -10, 10, 50, "Live")]
    public void ComputeStatus_AppliesPrecedence(bool isActive, int fromDays, int toDays, int stock, string expected)
        => Assert.Equal(expected,
            SpecialOfferReportService.ComputeStatus(isActive, Now.AddDays(fromDays), Now.AddDays(toDays), stock, Now));

    [Fact]
    public void TakeUpPercent_IsHiddenBelowTenResolvedCoupons()
    {
        Assert.Null(SpecialOfferReportService.TakeUpPercent(5, 4));
        Assert.Equal(60m, SpecialOfferReportService.TakeUpPercent(6, 4));
    }

    [Fact]
    public void DaysOfCover_IsHiddenBelowFiveRecentUses()
    {
        Assert.Null(SpecialOfferReportService.DaysOfCover(stockLeft: 100, recentUses: 4));
        // 14 uses in 14 days = 1/day → 20 units last 20 days.
        Assert.Equal(20, SpecialOfferReportService.DaysOfCover(stockLeft: 20, recentUses: 14));
    }

    // ── Offer report ────────────────────────────────────────────────────────────

    [Fact]
    public async Task GetOfferReport_TakeUpCountsOnlyUsedAndExpired()
    {
        await using var db = CreateContext();
        var (company, store, member) = await SeedAsync(db);
        var offer = await AddOfferAsync(db, company.Id);
        await AddParticipationAsync(db, offer.Id, store.Id, allocation: 100);

        var coupons = new List<SpecialOfferCoupon>();
        for (var i = 0; i < 6; i++) coupons.Add(Coupon(offer, member, store, Utc(2), "Used", usedAt: Utc(3)));
        for (var i = 0; i < 3; i++) coupons.Add(Coupon(offer, member, store, Utc(2), "Expired"));
        // Still "Issued" but past ExpiresAt: the expiry job has not run yet — counts as expired.
        coupons.Add(Coupon(offer, member, store, Utc(2), expiresAt: Utc(5)));
        // Outcomes excluded from take-up.
        coupons.Add(Coupon(offer, member, store, Utc(2), "Cancelled", cancelReason: "SiblingUsed"));
        coupons.Add(Coupon(offer, member, store, Utc(2), "Cancelled", cancelReason: "ReceiptReversed"));
        coupons.Add(Coupon(offer, member, store, Utc(2), "Cancelled", cancelReason: "AdminCancelled"));
        coupons.Add(Coupon(offer, member, store, Utc(18), expiresAt: Utc(25)));
        await AddCouponsAsync(db, coupons.ToArray());

        var report = await CreateService(db).GetOfferReportAsync(company.Id, offer.Id, June);

        var t = report!.Totals;
        Assert.Equal(14, t.Issued);
        Assert.Equal(6, t.CohortUsed);
        Assert.Equal(4, t.Expired);
        Assert.Equal(1, t.PickedAnother);
        Assert.Equal(2, t.Voided);
        Assert.Equal(1, t.StillOpen);
        Assert.Equal(60m, t.TakeUpPercent); // 6 / (6 + 4)
    }

    [Fact]
    public async Task GetOfferReport_TreatsIssuedCouponOfEndedOfferAsExpired()
    {
        await using var db = CreateContext();
        var (company, store, member) = await SeedAsync(db);
        var offer = await AddOfferAsync(db, company.Id, validTo: Utc(10));
        await AddCouponsAsync(db, Coupon(offer, member, store, Utc(5)));

        var report = await CreateService(db).GetOfferReportAsync(company.Id, offer.Id, June);

        Assert.Equal(1, report!.Totals.Expired);
        Assert.Equal(0, report.Totals.StillOpen);
        Assert.Equal("Ended", report.Status);
    }

    [Fact]
    public async Task GetOfferReport_CountsUseByUsedDate_AndCashBySnapshotPrice()
    {
        await using var db = CreateContext();
        var (company, store, member) = await SeedAsync(db);
        var other = await AddMemberAsync(db, company.Id, "6910000002");
        var offer = await AddOfferAsync(db, company.Id, cashPrice: 2.00m);
        await AddCouponsAsync(db,
            // Issued in May, used in June: a June use, not a June issue.
            Coupon(offer, member, store, new DateTime(2025, 5, 20, 10, 0, 0, DateTimeKind.Utc), "Used",
                usedAt: Utc(2), price: 1.20m),
            Coupon(offer, member, store, Utc(3), "Used", usedAt: Utc(4), price: 1.20m),
            Coupon(offer, other, store, Utc(3), "Used", usedAt: Utc(4)));

        var report = await CreateService(db).GetOfferReportAsync(company.Id, offer.Id, June);

        Assert.Equal(2, report!.Totals.Issued);
        Assert.Equal(3, report.Totals.Used);
        Assert.Equal(2, report.Totals.UniqueMembers);
        // The price the member was promised at issue, not today's offer price.
        Assert.Equal(4.40m, report.Totals.CashCollected);
    }

    [Fact]
    public async Task GetOfferReport_DailySeriesIsZeroFilledAndBucketedByGreekDate()
    {
        await using var db = CreateContext();
        var (company, store, member) = await SeedAsync(db);
        var offer = await AddOfferAsync(db, company.Id);
        await AddCouponsAsync(db,
            Coupon(offer, member, store, Utc(2, hour: 20)),  // 23:00 Athens → 2 June
            Coupon(offer, member, store, Utc(2, hour: 21))); // 00:00 Athens → 3 June

        var range = Range(new DateOnly(2025, 6, 1), new DateOnly(2025, 6, 5));
        var report = await CreateService(db).GetOfferReportAsync(company.Id, offer.Id, range);

        Assert.Equal(5, report!.Daily.Count);
        Assert.Equal([0, 1, 1, 0, 0], report.Daily.Select(d => d.Issued));
        Assert.Equal(new DateOnly(2025, 6, 1), report.Daily[0].Date);
    }

    [Fact]
    public async Task GetOfferReport_FlagsLowStockAtFiveRemaining()
    {
        await using var db = CreateContext();
        var (company, store, _) = await SeedAsync(db);
        var second = await AddStoreAsync(db, company.Id, "Station 2");
        var offer = await AddOfferAsync(db, company.Id);
        await AddParticipationAsync(db, offer.Id, store.Id, allocation: 10, redeemed: 4);   // 6 left
        await AddParticipationAsync(db, offer.Id, second.Id, allocation: 10, redeemed: 5);  // 5 left

        var report = await CreateService(db).GetOfferReportAsync(company.Id, offer.Id, June);

        Assert.True(report!.Totals.IsLowStock);
        Assert.Equal(11, report.Totals.StockLeft);
        Assert.False(report.Stores.Single(s => s.StoreId == store.Id).IsLowStock);
        Assert.True(report.Stores.Single(s => s.StoreId == second.Id).IsLowStock);
    }

    [Fact]
    public async Task GetOfferReport_IgnoresInactiveStoresForStock()
    {
        await using var db = CreateContext();
        var (company, store, _) = await SeedAsync(db);
        var second = await AddStoreAsync(db, company.Id, "Station 2");
        var offer = await AddOfferAsync(db, company.Id);
        await AddParticipationAsync(db, offer.Id, store.Id, allocation: 50);
        await AddParticipationAsync(db, offer.Id, second.Id, allocation: 3, isActive: false);

        var report = await CreateService(db).GetOfferReportAsync(company.Id, offer.Id, June);

        Assert.Equal(50, report!.Totals.StockLeft);
        Assert.False(report.Totals.IsLowStock);
        Assert.Equal("Live", report.Status);
    }

    [Fact]
    public async Task GetOfferReport_ProjectsDaysOfCoverFromLast14Days()
    {
        await using var db = CreateContext();
        var (company, store, member) = await SeedAsync(db);
        var offer = await AddOfferAsync(db, company.Id);
        await AddParticipationAsync(db, offer.Id, store.Id, allocation: 50, redeemed: 30);
        var coupons = Enumerable.Range(0, 7)
            .Select(i => Coupon(offer, member, store, Now.AddDays(-i - 1), "Used", usedAt: Now.AddDays(-i).AddHours(-1)))
            .ToArray();
        await AddCouponsAsync(db, coupons);

        var report = await CreateService(db).GetOfferReportAsync(company.Id, offer.Id, June);

        // 7 uses / 14 days = 0.5 per day → 20 left lasts 40 days.
        Assert.Equal(40, report!.Totals.DaysOfCover);
    }

    [Fact]
    public async Task GetOfferReport_ReturnsNullForAnotherCompanysOffer()
    {
        await using var db = CreateContext();
        var (company, _, _) = await SeedAsync(db, "1");
        var (otherCompany, _, _) = await SeedAsync(db, "2");
        var offer = await AddOfferAsync(db, otherCompany.Id);

        Assert.Null(await CreateService(db).GetOfferReportAsync(company.Id, offer.Id, June));
    }

    [Fact]
    public async Task GetOfferSummaries_ReturnsEveryOfferWithItsOwnFigures()
    {
        await using var db = CreateContext();
        var (company, store, member) = await SeedAsync(db);
        var a = await AddOfferAsync(db, company.Id, "A");
        var b = await AddOfferAsync(db, company.Id, "B", isActive: false);
        await AddParticipationAsync(db, a.Id, store.Id, allocation: 20);
        await AddCouponsAsync(db,
            Coupon(a, member, store, Utc(2), "Used", usedAt: Utc(2)),
            Coupon(a, member, store, Utc(3)));

        var summaries = await CreateService(db).GetOfferSummariesAsync(company.Id, June);

        var sa = summaries.Single(s => s.OfferId == a.Id);
        Assert.Equal(2, sa.Issued);
        Assert.Equal(1, sa.Used);
        Assert.Equal("Live", sa.Status);
        Assert.Equal(1, sa.ParticipatingStores);
        var sb = summaries.Single(s => s.OfferId == b.Id);
        Assert.Equal("Inactive", sb.Status);
        Assert.Equal(0, sb.Issued);
    }

    // ── Search / export ─────────────────────────────────────────────────────────

    [Fact]
    public async Task SearchCoupons_IsScopedToCompany_AndMatchesSurnameCaseInsensitively()
    {
        await using var db = CreateContext();
        var (company, store, member) = await SeedAsync(db, "1");
        var (otherCompany, otherStore, otherMember) = await SeedAsync(db, "2");
        var offer = await AddOfferAsync(db, company.Id);
        var otherOffer = await AddOfferAsync(db, otherCompany.Id);
        await AddCouponsAsync(db,
            Coupon(offer, member, store, Utc(2), "Used", usedAt: Utc(2)),
            Coupon(otherOffer, otherMember, otherStore, Utc(2), "Used", usedAt: Utc(2)));

        var result = await CreateService(db).SearchCouponsAsync(
            company.Id, new SpecialOfferCouponSearchFilter { Search = "papadop" }, June, 1, 50);

        var row = Assert.Single(result.Items);
        Assert.Equal(member.Id, row.MemberId);
        Assert.Equal("Maria Papadopoulou", row.MemberName);
        Assert.Equal(member.MobileNumber, row.MobileNumber);
        Assert.False(row.IsDeletedMember);
    }

    [Fact]
    public async Task SearchCoupons_HidesMobileOfDeletedMember()
    {
        await using var db = CreateContext();
        var (company, store, _) = await SeedAsync(db);
        var deleted = await AddMemberAsync(db, company.Id, "DELETED-42");
        var offer = await AddOfferAsync(db, company.Id);
        await AddCouponsAsync(db, Coupon(offer, deleted, store, Utc(2), "Used", usedAt: Utc(2)));

        var result = await CreateService(db).SearchCouponsAsync(
            company.Id, new SpecialOfferCouponSearchFilter(), June, 1, 50);

        var row = Assert.Single(result.Items);
        Assert.True(row.IsDeletedMember);
        Assert.Null(row.MobileNumber);
        Assert.Null(row.MemberName);
    }

    [Fact]
    public async Task SearchCoupons_FiltersByEffectiveStatusAndUsedDate()
    {
        await using var db = CreateContext();
        var (company, store, member) = await SeedAsync(db);
        var offer = await AddOfferAsync(db, company.Id);
        await AddCouponsAsync(db,
            Coupon(offer, member, store, Utc(2), expiresAt: Utc(5)),            // overdue → Expired
            Coupon(offer, member, store, Utc(2), expiresAt: Utc(25)),           // open
            Coupon(offer, member, store, new DateTime(2025, 5, 1, 0, 0, 0, DateTimeKind.Utc), "Used", usedAt: Utc(3)));
        var service = CreateService(db);

        var expired = await service.SearchCouponsAsync(
            company.Id, new SpecialOfferCouponSearchFilter { Status = "Expired" }, June, 1, 50);
        var open = await service.SearchCouponsAsync(
            company.Id, new SpecialOfferCouponSearchFilter { Status = "Issued" }, June, 1, 50);
        var usedInJune = await service.SearchCouponsAsync(
            company.Id, new SpecialOfferCouponSearchFilter { DateField = "Used" }, June, 1, 50);

        Assert.Equal("Expired", Assert.Single(expired.Items).Status);
        Assert.Equal("Issued", Assert.Single(open.Items).Status);
        Assert.Equal("Used", Assert.Single(usedInJune.Items).Status);
    }

    [Fact]
    public async Task SearchCoupons_PagesNewestFirst_AndClampsPageSize()
    {
        await using var db = CreateContext();
        var (company, store, member) = await SeedAsync(db);
        var offer = await AddOfferAsync(db, company.Id);
        await AddCouponsAsync(db, Enumerable.Range(1, 15)
            .Select(d => Coupon(offer, member, store, Utc(d)))
            .ToArray());
        var service = CreateService(db);

        var page2 = await service.SearchCouponsAsync(company.Id, new SpecialOfferCouponSearchFilter(), June, 2, 10);
        var huge = await service.SearchCouponsAsync(company.Id, new SpecialOfferCouponSearchFilter(), June, 1, 5000);

        Assert.Equal(15, page2.TotalCount);
        Assert.Equal(5, page2.Items.Count);
        Assert.Equal(Utc(5), page2.Items[0].IssuedAt);
        Assert.Equal(SpecialOfferReportService.MaxPageSize, huge.PageSize);
    }

    [Fact]
    public void ValidateFilter_RejectsUnknownValues()
    {
        Assert.Null(SpecialOfferReportService.ValidateFilter(new SpecialOfferCouponSearchFilter
        {
            Status = "Used", CancelReason = "SiblingUsed", DateField = "Used"
        }));
        Assert.NotNull(SpecialOfferReportService.ValidateFilter(new SpecialOfferCouponSearchFilter { Status = "used" }));
        Assert.NotNull(SpecialOfferReportService.ValidateFilter(new SpecialOfferCouponSearchFilter { CancelReason = "Other" }));
        Assert.NotNull(SpecialOfferReportService.ValidateFilter(new SpecialOfferCouponSearchFilter { DateField = "Expires" }));
    }

    [Fact]
    public async Task ExportCoupons_ReturnsRowsAndWritesAuditRow()
    {
        await using var db = CreateContext();
        var (company, store, member) = await SeedAsync(db);
        var offer = await AddOfferAsync(db, company.Id);
        await AddCouponsAsync(db,
            Coupon(offer, member, store, Utc(2), "Used", usedAt: Utc(2)),
            Coupon(offer, member, store, Utc(3)));

        var result = await CreateService(db).ExportCouponsAsync(
            company.Id, new SpecialOfferCouponSearchFilter { OfferId = offer.Id }, June, "user-1", "10.0.0.1");

        Assert.Null(result.Error);
        Assert.Equal(2, result.Rows!.Count);
        var audit = Assert.Single(db.AuditLogs);
        Assert.Equal("Export", audit.Action);
        Assert.Equal(nameof(SpecialOfferCoupon), audit.EntityName);
        Assert.Equal(company.Id, audit.CompanyId);
        Assert.Equal("user-1", audit.UserId);
        Assert.Equal("10.0.0.1", audit.IpAddress);
        Assert.Contains("\"RowCount\":2", audit.NewValues);
    }

    [Fact]
    public async Task ExportCoupons_RefusesAboveCap_WithoutAuditRow()
    {
        await using var db = CreateContext();
        var (company, store, member) = await SeedAsync(db);
        var offer = await AddOfferAsync(db, company.Id);
        await AddCouponsAsync(db, Enumerable.Range(0, SpecialOfferReportService.ExportMaxRows + 1)
            .Select(_ => Coupon(offer, member, store, Utc(2)))
            .ToArray());

        var result = await CreateService(db).ExportCouponsAsync(
            company.Id, new SpecialOfferCouponSearchFilter(), June, "user-1", null);

        Assert.NotNull(result.Error);
        Assert.Null(result.Rows);
        Assert.Equal(SpecialOfferReportService.ExportMaxRows + 1, result.TotalCount);
        Assert.Empty(db.AuditLogs);
    }
}
