using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Services;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.Tests;

/// <summary>
/// Choice packages: one qualifying purchase unlocks several options and the member picks one.
/// Covers grouping (shared rule + station alignment), the per-station switch-off, package-wide
/// member caps in the issuing engine, cost/package snapshots and the per-cycle package report.
/// </summary>
public class SpecialOfferPackageTests
{
    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new AppDbContext(options);
    }

    private static SpecialOfferEngine CreateEngine(AppDbContext db) => new(db, new IdempotencyService(db));

    private static async Task<(Company company, Store store)> SeedCompanyAsync(AppDbContext db)
    {
        var company = new Company { Name = "C", VatNumber = "V", Email = "e@x", Phone = "p" };
        db.Companies.Add(company);
        await db.SaveChangesAsync();
        var store = await AddStoreAsync(db, company.Id, "Station A");
        return (company, store);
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
        db.TaxMachines.Add(new TaxMachine { SerialNumber = $"TM-{store.Id}", StoreId = store.Id });
        await db.SaveChangesAsync();
        return store;
    }

    private static async Task<Member> AddMemberAsync(AppDbContext db, int companyId, string mobile)
    {
        var member = new Member { CompanyId = companyId, MobileNumber = mobile, ProfileCompleted = true, IsActive = true };
        db.Members.Add(member);
        await db.SaveChangesAsync();
        return member;
    }

    private static async Task<SpecialOffer> AddOfferAsync(
        AppDbContext db, int companyId, string product, decimal cashPrice, decimal? unitCost = null,
        decimal threshold = 25m, int priority = 0, params string[] fuelCodes)
    {
        var offer = new SpecialOffer
        {
            CompanyId = companyId, Name = product, ProductName = product, CashPrice = cashPrice,
            UnitCost = unitCost, TriggerType = "MinLitres", TriggerThreshold = threshold,
            Priority = priority, IsActive = true, ValidTo = DateTime.UtcNow.AddDays(30)
        };
        foreach (var code in fuelCodes)
            offer.FuelCodes.Add(new SpecialOfferFuelCode { FuelCode = code });
        db.SpecialOffers.Add(offer);
        await db.SaveChangesAsync();
        return offer;
    }

    private static async Task AddStoreRowAsync(AppDbContext db, int offerId, int storeId,
        int allocation = 10, bool isActive = true, int redeemed = 0)
    {
        db.SpecialOfferStores.Add(new SpecialOfferStore
        {
            SpecialOfferId = offerId, StoreId = storeId, Allocation = allocation,
            RedeemedCount = redeemed, IsActive = isActive
        });
        await db.SaveChangesAsync();
    }

    private static async Task AddReceiptAsync(AppDbContext db, string id, int memberId, int storeId)
    {
        db.Receipts.Add(new Receipt
        {
            Id = id, MemberId = memberId, StoreId = storeId, TaxMachineSerial = $"TM-{storeId}",
            TotalValue = 50m, Litres = 30, ReceiptDateTime = DateTime.UtcNow, CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
    }

    private static SaveSpecialOfferPackageRequest PackageRequest(
        IEnumerable<int>? offerIds = null, decimal threshold = 25m, int? maxUsesEver = null,
        int? maxIssuesEver = null, IEnumerable<string>? fuelCodes = null) =>
        new("Windscreen fluid choice", threshold,
            TriggerType: "MinLitres",
            FuelCodes: fuelCodes,
            MaxUsesEver: maxUsesEver,
            MaxIssuesEver: maxIssuesEver,
            ValidFrom: DateTime.UtcNow.AddDays(-1),
            ValidTo: DateTime.UtcNow.AddDays(20),
            OfferIds: offerIds);

    /// <summary>Large €4 and small €1 windscreen fluid, both at one station, grouped into a package.</summary>
    private static async Task<(Company company, Store store, SpecialOffer large, SpecialOffer small, int packageId)>
        SeedPackageAsync(AppDbContext db, decimal? largeCost = 6m, decimal? smallCost = 2m,
            int? maxUsesEver = null, int? maxIssuesEver = null)
    {
        var (company, store) = await SeedCompanyAsync(db);
        var large = await AddOfferAsync(db, company.Id, "Large fluid", 4m, largeCost, priority: 20);
        var small = await AddOfferAsync(db, company.Id, "Small fluid", 1m, smallCost, priority: 10);
        await AddStoreRowAsync(db, large.Id, store.Id);
        await AddStoreRowAsync(db, small.Id, store.Id);

        var result = await new SpecialOfferPackageService(db).CreateAsync(company.Id,
            PackageRequest([large.Id, small.Id], maxUsesEver: maxUsesEver, maxIssuesEver: maxIssuesEver));
        Assert.Null(result.Error);
        db.ChangeTracker.Clear();
        return (company, store, large, small, result.Package!.Id);
    }

    // ── Grouping ─────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Create_GroupsOffers_CopiesSharedRuleAndKeepsOwnProductPriceAndCost()
    {
        await using var db = CreateContext();
        var (company, store) = await SeedCompanyAsync(db);
        var large = await AddOfferAsync(db, company.Id, "Large fluid", 4m, 6m, threshold: 30m, fuelCodes: "DIESEL");
        var small = await AddOfferAsync(db, company.Id, "Small fluid", 1m, null, threshold: 20m);
        await AddStoreRowAsync(db, large.Id, store.Id);
        await AddStoreRowAsync(db, small.Id, store.Id);

        var result = await new SpecialOfferPackageService(db).CreateAsync(company.Id,
            PackageRequest([large.Id, small.Id], threshold: 25m, maxUsesEver: 2, fuelCodes: ["UNL95"]));

        Assert.Null(result.Error);
        var package = result.Package!;
        Assert.Empty(package.Drift);
        Assert.Equal(2, package.Options.Count());

        db.ChangeTracker.Clear();
        var offers = await db.SpecialOffers.Include(o => o.FuelCodes).OrderBy(o => o.Id).ToListAsync();
        Assert.All(offers, o =>
        {
            Assert.Equal(package.Id, o.PackageId);
            Assert.Equal(25m, o.TriggerThreshold);
            Assert.Equal(2, o.MaxUsesEver);
            Assert.Equal(["UNL95"], o.FuelCodes.Select(f => f.FuelCode));
        });
        Assert.Equal(4m, offers[0].CashPrice);
        Assert.Equal(6m, offers[0].UnitCost);
        Assert.Equal(1m, offers[1].CashPrice);
        Assert.Null(offers[1].UnitCost);
    }

    [Fact]
    public async Task Create_AlignsStations_MissingRowsAreSwitchedOffWithZeroStock()
    {
        await using var db = CreateContext();
        var (company, storeA) = await SeedCompanyAsync(db);
        var storeB = await AddStoreAsync(db, company.Id, "Station B");
        var large = await AddOfferAsync(db, company.Id, "Large fluid", 4m);
        var small = await AddOfferAsync(db, company.Id, "Small fluid", 1m);
        await AddStoreRowAsync(db, large.Id, storeA.Id, allocation: 7);
        await AddStoreRowAsync(db, small.Id, storeB.Id, allocation: 9);

        var result = await new SpecialOfferPackageService(db).CreateAsync(company.Id, PackageRequest([large.Id, small.Id]));

        Assert.Null(result.Error);
        db.ChangeTracker.Clear();
        var rows = await db.SpecialOfferStores.ToListAsync();
        Assert.Equal(4, rows.Count);

        // Existing rows are untouched, so grouping changes nothing live by itself.
        Assert.Contains(rows, r => r.SpecialOfferId == large.Id && r.StoreId == storeA.Id && r.IsActive && r.Allocation == 7);
        Assert.Contains(rows, r => r.SpecialOfferId == small.Id && r.StoreId == storeB.Id && r.IsActive && r.Allocation == 9);
        Assert.Contains(rows, r => r.SpecialOfferId == large.Id && r.StoreId == storeB.Id && !r.IsActive && r.Allocation == 0);
        Assert.Contains(rows, r => r.SpecialOfferId == small.Id && r.StoreId == storeA.Id && !r.IsActive && r.Allocation == 0);

        Assert.All(result.Package!.Stations, s => Assert.False(s.FullChoice));
        Assert.Empty(result.Package.Drift);
    }

    [Fact]
    public async Task Create_RejectsOfferAlreadyInAnotherPackage()
    {
        await using var db = CreateContext();
        var (company, _, large, _, _) = await SeedPackageAsync(db);
        var other = await AddOfferAsync(db, company.Id, "Coffee", 1m);

        var result = await new SpecialOfferPackageService(db).CreateAsync(company.Id, PackageRequest([large.Id, other.Id]));

        Assert.NotNull(result.Error);
        Assert.Equal(1, await db.SpecialOfferPackages.CountAsync());
    }

    [Fact]
    public async Task Update_PropagatesSharedRuleToEveryOption()
    {
        await using var db = CreateContext();
        var (company, _, _, _, packageId) = await SeedPackageAsync(db);
        var newEnd = DateTime.UtcNow.AddDays(5);

        var result = await new SpecialOfferPackageService(db).UpdateAsync(company.Id, packageId,
            PackageRequest(threshold: 40m, fuelCodes: ["DIESEL"]) with { ValidTo = newEnd, IsActive = false });

        Assert.Null(result.Error);
        db.ChangeTracker.Clear();
        var offers = await db.SpecialOffers.Include(o => o.FuelCodes).ToListAsync();
        Assert.All(offers, o =>
        {
            Assert.Equal(40m, o.TriggerThreshold);
            Assert.Equal(newEnd, o.ValidTo);
            Assert.False(o.IsActive);
            Assert.Equal(["DIESEL"], o.FuelCodes.Select(f => f.FuelCode));
        });
    }

    [Fact]
    public async Task EnforceSharedRule_OverwritesEditsToLockedFields()
    {
        await using var db = CreateContext();
        var (_, _, large, _, _) = await SeedPackageAsync(db);
        var service = new SpecialOfferPackageService(db);

        var offer = await db.SpecialOffers.Include(o => o.FuelCodes).SingleAsync(o => o.Id == large.Id);
        offer.TriggerThreshold = 99m;
        offer.MaxUsesEver = 5;
        offer.CashPrice = 3.5m;
        await service.EnforceSharedRuleAsync(offer);

        Assert.Equal(25m, offer.TriggerThreshold);
        Assert.Null(offer.MaxUsesEver);
        Assert.Equal(3.5m, offer.CashPrice);
    }

    [Fact]
    public async Task UpsertStation_AddsStationToAllOptions_WithPerOptionStockAndSwitch()
    {
        await using var db = CreateContext();
        var (company, _, large, small, packageId) = await SeedPackageAsync(db);
        var storeB = await AddStoreAsync(db, company.Id, "Station B");

        var result = await new SpecialOfferPackageService(db).UpsertStationAsync(company.Id, packageId,
            new SaveSpecialOfferPackageStationRequest(storeB.Id,
            [
                new(large.Id, Allocation: 5),
                new(small.Id, Allocation: 8, IsActive: false)
            ]));

        Assert.Null(result.Error);
        var station = result.Package!.Stations.Single(s => s.StoreId == storeB.Id);
        Assert.False(station.FullChoice);
        Assert.True(station.Options.Single(o => o.SpecialOfferId == large.Id).Available);
        Assert.False(station.Options.Single(o => o.SpecialOfferId == small.Id).Available);
        Assert.Empty(result.Package.Drift);
    }

    [Fact]
    public async Task Delete_UngroupsWithoutHistory_ButIsRefusedOnceCouponsExist()
    {
        await using var db = CreateContext();
        var (company, store, large, _, packageId) = await SeedPackageAsync(db);
        var service = new SpecialOfferPackageService(db);

        var member = await AddMemberAsync(db, company.Id, "6910000001");
        await AddReceiptAsync(db, "r-1", member.Id, store.Id);
        await CreateEngine(db).EvaluateForReceiptAsync(company.Id, member.Id, "r-1", store.Id, 50m, 30, null);
        await db.SaveChangesAsync();

        var refused = await service.DeleteAsync(company.Id, packageId);
        Assert.True(refused.Conflict);

        db.SpecialOfferCoupons.RemoveRange(db.SpecialOfferCoupons);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var deleted = await service.DeleteAsync(company.Id, packageId);
        Assert.Null(deleted.Error);
        Assert.Empty(db.SpecialOfferPackages);
        Assert.Null((await db.SpecialOffers.SingleAsync(o => o.Id == large.Id)).PackageId);
    }

    // ── Issuing engine ───────────────────────────────────────────────────────────

    [Fact]
    public async Task Evaluate_IssuesEveryOption_WithCostAndPackageSnapshots()
    {
        await using var db = CreateContext();
        var (company, store, large, small, packageId) = await SeedPackageAsync(db, smallCost: null);
        var member = await AddMemberAsync(db, company.Id, "6910000001");
        await AddReceiptAsync(db, "r-1", member.Id, store.Id);

        var issued = await CreateEngine(db).EvaluateForReceiptAsync(company.Id, member.Id, "r-1", store.Id, 50m, 30, null);
        await db.SaveChangesAsync();

        Assert.Equal(2, issued);
        var coupons = await db.SpecialOfferCoupons.ToListAsync();
        Assert.All(coupons, c => Assert.Equal(packageId, c.SpecialOfferPackageId));
        Assert.Single(coupons.Select(c => c.CycleKey).Distinct());
        Assert.Equal(6m, coupons.Single(c => c.SpecialOfferId == large.Id).UnitCostSnapshot);
        Assert.Null(coupons.Single(c => c.SpecialOfferId == small.Id).UnitCostSnapshot);
    }

    [Fact]
    public async Task Evaluate_OptionSwitchedOffAtStation_IsNotOffered_OthersAre()
    {
        await using var db = CreateContext();
        var (company, store, large, small, _) = await SeedPackageAsync(db);
        var row = await db.SpecialOfferStores.SingleAsync(s => s.SpecialOfferId == small.Id);
        row.IsActive = false;
        await db.SaveChangesAsync();

        var member = await AddMemberAsync(db, company.Id, "6910000001");
        await AddReceiptAsync(db, "r-1", member.Id, store.Id);
        await CreateEngine(db).EvaluateForReceiptAsync(company.Id, member.Id, "r-1", store.Id, 50m, 30, null);
        await db.SaveChangesAsync();

        var coupon = await db.SpecialOfferCoupons.SingleAsync();
        Assert.Equal(large.Id, coupon.SpecialOfferId);
    }

    [Fact]
    public async Task Evaluate_MaxUsesEver_CountsUsesOfAnyOption()
    {
        await using var db = CreateContext();
        var (company, store, _, small, _) = await SeedPackageAsync(db, maxUsesEver: 1);
        var member = await AddMemberAsync(db, company.Id, "6910000001");

        // An earlier purchase where the member picked the SMALL option.
        db.SpecialOfferCoupons.Add(new SpecialOfferCoupon
        {
            SpecialOfferId = small.Id, MemberId = member.Id, StoreId = store.Id,
            QualifyingReceiptId = "old", CycleKey = "old", ProductNameSnapshot = "Small fluid",
            Status = "Used", UsedAt = DateTime.UtcNow.AddDays(-1), IssuedAt = DateTime.UtcNow.AddDays(-2)
        });
        await db.SaveChangesAsync();

        await AddReceiptAsync(db, "r-2", member.Id, store.Id);
        var issued = await CreateEngine(db).EvaluateForReceiptAsync(company.Id, member.Id, "r-2", store.Id, 50m, 30, null);

        // The package's "once per member" also blocks the LARGE option.
        Assert.Equal(0, issued);
    }

    [Fact]
    public async Task Evaluate_MaxIssuesEver_CountsPurchasesNotOptionCoupons()
    {
        await using var db = CreateContext();
        var (company, store, _, _, _) = await SeedPackageAsync(db, maxIssuesEver: 2);
        var member = await AddMemberAsync(db, company.Id, "6910000001");
        var engine = CreateEngine(db);

        // First purchase: two option coupons, one cycle. Close it so a new cycle may open.
        await AddReceiptAsync(db, "r-1", member.Id, store.Id);
        Assert.Equal(2, await engine.EvaluateForReceiptAsync(company.Id, member.Id, "r-1", store.Id, 50m, 30, null));
        await db.SaveChangesAsync();
        foreach (var c in db.SpecialOfferCoupons) { c.Status = "Expired"; }
        await db.SaveChangesAsync();

        // Second purchase is still allowed: 1 cycle so far, although 2 coupons.
        await AddReceiptAsync(db, "r-2", member.Id, store.Id);
        Assert.Equal(2, await engine.EvaluateForReceiptAsync(company.Id, member.Id, "r-2", store.Id, 50m, 30, null));
        await db.SaveChangesAsync();
        foreach (var c in db.SpecialOfferCoupons) { c.Status = "Expired"; }
        await db.SaveChangesAsync();

        // Third purchase exceeds 2 cycles.
        await AddReceiptAsync(db, "r-3", member.Id, store.Id);
        Assert.Equal(0, await engine.EvaluateForReceiptAsync(company.Id, member.Id, "r-3", store.Id, 50m, 30, null));
    }

    // ── Coupon validity hours ────────────────────────────────────────────────────

    [Fact]
    public void CouponExpiry_IsEarlierOfHoursAndOfferEnd()
    {
        var issued = new DateTime(2026, 12, 14, 10, 0, 0, DateTimeKind.Utc);
        var end = issued.AddHours(5);

        Assert.Equal(end, SpecialOfferEngine.CouponExpiry(end, null, issued));
        Assert.Null(SpecialOfferEngine.CouponExpiry(null, null, issued));
        Assert.Equal(issued.AddHours(1), SpecialOfferEngine.CouponExpiry(end, 1, issued));
        Assert.Equal(end, SpecialOfferEngine.CouponExpiry(end, 24, issued));
        Assert.Equal(issued.AddHours(24), SpecialOfferEngine.CouponExpiry(null, 24, issued));
    }

    [Fact]
    public async Task CouponValidHours_CopiedToOptions_NewCouponsExpireAfterHours_IssuedCouponsKeepExpiry()
    {
        await using var db = CreateContext();
        var (company, store, _, _, packageId) = await SeedPackageAsync(db);
        var member = await AddMemberAsync(db, company.Id, "6910000001");
        var other = await AddMemberAsync(db, company.Id, "6910000002");
        var engine = CreateEngine(db);

        await AddReceiptAsync(db, "r-old", member.Id, store.Id);
        Assert.Equal(2, await engine.EvaluateForReceiptAsync(company.Id, member.Id, "r-old", store.Id, 50m, 30, null));
        await db.SaveChangesAsync();
        var oldExpiry = await db.SpecialOfferCoupons.Select(c => c.ExpiresAt).Distinct().SingleAsync();
        db.ChangeTracker.Clear();

        var update = await new SpecialOfferPackageService(db).UpdateAsync(company.Id, packageId,
            PackageRequest() with { CouponValidHours = 24 });
        Assert.Null(update.Error);
        Assert.Equal(24, update.Package!.CouponValidHours);
        Assert.Empty(update.Package.Drift);
        db.ChangeTracker.Clear();
        Assert.All(await db.SpecialOffers.ToListAsync(), o => Assert.Equal(24, o.CouponValidHours));

        var before = DateTime.UtcNow;
        await AddReceiptAsync(db, "r-new", other.Id, store.Id);
        Assert.Equal(2, await engine.EvaluateForReceiptAsync(company.Id, other.Id, "r-new", store.Id, 50m, 30, null));
        await db.SaveChangesAsync();

        var coupons = await db.SpecialOfferCoupons.AsNoTracking().ToListAsync();
        Assert.All(coupons.Where(c => c.MemberId == member.Id), c => Assert.Equal(oldExpiry, c.ExpiresAt));
        Assert.All(coupons.Where(c => c.MemberId == other.Id), c =>
        {
            Assert.InRange(c.ExpiresAt!.Value, before.AddHours(24), DateTime.UtcNow.AddHours(24));
        });
    }

    [Fact]
    public async Task CouponValidHours_ExpiredUnusedCoupon_FreesStockAndLetsNextPurchaseUnlockAgain()
    {
        await using var db = CreateContext();
        var (company, store) = await SeedCompanyAsync(db);
        var large = await AddOfferAsync(db, company.Id, "Large fluid", 4m);
        var small = await AddOfferAsync(db, company.Id, "Small fluid", 1m);
        await AddStoreRowAsync(db, large.Id, store.Id, allocation: 1);
        await AddStoreRowAsync(db, small.Id, store.Id, allocation: 1);
        var created = await new SpecialOfferPackageService(db).CreateAsync(company.Id,
            PackageRequest([large.Id, small.Id], maxUsesEver: 1) with { CouponValidHours = 1 });
        Assert.Null(created.Error);
        db.ChangeTracker.Clear();

        var member = await AddMemberAsync(db, company.Id, "6910000001");
        var other = await AddMemberAsync(db, company.Id, "6910000002");
        var engine = CreateEngine(db);

        await AddReceiptAsync(db, "r-1", member.Id, store.Id);
        Assert.Equal(2, await engine.EvaluateForReceiptAsync(company.Id, member.Id, "r-1", store.Id, 50m, 30, null));
        await db.SaveChangesAsync();

        // While the coupons are open, the only unit of each option is promised.
        await AddReceiptAsync(db, "r-2", other.Id, store.Id);
        Assert.Equal(0, await engine.EvaluateForReceiptAsync(company.Id, other.Id, "r-2", store.Id, 50m, 30, null));

        // The hour passes without a redemption. The status is still "Issued" (the hourly
        // expiry job has not run), yet the stock and the member's cycle are free again.
        foreach (var c in db.SpecialOfferCoupons) c.ExpiresAt = DateTime.UtcNow.AddMinutes(-1);
        await db.SaveChangesAsync();

        await AddReceiptAsync(db, "r-3", member.Id, store.Id);
        Assert.Equal(2, await engine.EvaluateForReceiptAsync(company.Id, member.Id, "r-3", store.Id, 50m, 30, null));
    }

    // ── Package report ───────────────────────────────────────────────────────────

    [Fact]
    public async Task PackageReport_MeasuresPerPurchase_ChoiceMixAndCost()
    {
        await using var db = CreateContext();
        var (company, store, large, small, packageId) = await SeedPackageAsync(db, largeCost: 6m, smallCost: 2m);
        var now = DateTime.UtcNow;
        var expiredCycleEnd = now.AddHours(-1);

        var members = new List<Member>();
        for (var i = 0; i < 4; i++)
            members.Add(await AddMemberAsync(db, company.Id, $"691000000{i}"));

        void Cycle(Member m, string key, string? usedOption, bool expired = false)
        {
            foreach (var offer in new[] { large, small })
            {
                var isUsed = usedOption == offer.ProductName;
                db.SpecialOfferCoupons.Add(new SpecialOfferCoupon
                {
                    SpecialOfferId = offer.Id, MemberId = m.Id, StoreId = store.Id,
                    QualifyingReceiptId = key, CycleKey = key, ProductNameSnapshot = offer.ProductName,
                    CashPriceSnapshot = offer.CashPrice, UnitCostSnapshot = offer.UnitCost,
                    SpecialOfferPackageId = packageId,
                    Status = isUsed ? "Used" : usedOption is null ? "Issued" : "Cancelled",
                    CancelReason = usedOption is not null && !isUsed ? "SiblingUsed" : null,
                    IssuedAt = now.AddHours(-3), UsedAt = isUsed ? now.AddHours(-2) : null,
                    ExpiresAt = expired ? expiredCycleEnd : null
                });
            }
        }

        Cycle(members[0], "c0", "Large fluid");
        Cycle(members[1], "c1", "Large fluid");
        Cycle(members[2], "c2", "Small fluid");
        Cycle(members[3], "c3", null, expired: true);
        await db.SaveChangesAsync();

        Assert.True(SpecialOfferReportRange.TryResolve(null, null, now, out var range, out _));
        var report = await new SpecialOfferReportService(db).GetPackageReportAsync(company.Id, packageId, range);

        Assert.NotNull(report);
        var t = report!.Totals;
        Assert.Equal(4, t.Cycles);
        Assert.Equal(3, t.UsedCycles);
        Assert.Equal(1, t.ExpiredCycles);
        Assert.Equal(0, t.LostToOtherOfferCycles);
        Assert.Equal(4, t.FullChoiceCycles);
        Assert.Null(t.TakeUpPercent); // below the 10-outcome minimum
        Assert.Equal(9m, t.CashCollected);     // 4 + 4 + 1
        Assert.Equal(14m, t.ProductCost);      // 6 + 6 + 2
        Assert.Equal(5m, t.NetCost);
        Assert.Equal(3, t.UniqueMembers);

        var largeRow = report.Options.Single(o => o.SpecialOfferId == large.Id);
        Assert.Equal(4, largeRow.Offered);
        Assert.Equal(2, largeRow.Chosen);
        Assert.Equal(66.7m, largeRow.ChoiceSharePercent);
        var smallRow = report.Options.Single(o => o.SpecialOfferId == small.Id);
        Assert.Equal(1, smallRow.Chosen);
        Assert.Equal(33.3m, smallRow.ChoiceSharePercent);
    }

    [Fact]
    public async Task PackageReport_UnknownCost_HidesNetCost_AndCountsLostToOtherOffer()
    {
        await using var db = CreateContext();
        var (company, store, large, small, packageId) = await SeedPackageAsync(db, largeCost: null, smallCost: 2m);
        var member = await AddMemberAsync(db, company.Id, "6910000001");
        var now = DateTime.UtcNow;

        SpecialOfferCoupon C(SpecialOffer o, string key, string status, string? reason = null) => new()
        {
            SpecialOfferId = o.Id, MemberId = member.Id, StoreId = store.Id, QualifyingReceiptId = key,
            CycleKey = key, ProductNameSnapshot = o.ProductName, CashPriceSnapshot = o.CashPrice,
            UnitCostSnapshot = o.UnitCost, SpecialOfferPackageId = packageId, Status = status,
            CancelReason = reason, IssuedAt = now.AddHours(-3), UsedAt = status == "Used" ? now.AddHours(-1) : null
        };

        db.SpecialOfferCoupons.AddRange(
            C(large, "k1", "Used"), C(small, "k1", "Cancelled", "SiblingUsed"),
            // A competing standalone offer was picked: both package options were cancelled.
            C(large, "k2", "Cancelled", "SiblingUsed"), C(small, "k2", "Cancelled", "SiblingUsed"));
        await db.SaveChangesAsync();

        Assert.True(SpecialOfferReportRange.TryResolve(null, null, now, out var range, out _));
        var report = await new SpecialOfferReportService(db).GetPackageReportAsync(company.Id, packageId, range);

        Assert.Equal(1, report!.Totals.LostToOtherOfferCycles);
        Assert.Equal(1, report.Totals.CostUnknownCount);
        Assert.Null(report.Totals.NetCost);
    }

    [Fact]
    public async Task OfferReport_TotalsIncludeKnownProductCost_AndUnknownCount()
    {
        await using var db = CreateContext();
        var (company, store) = await SeedCompanyAsync(db);
        var offer = await AddOfferAsync(db, company.Id, "Coffee", 1m, 0.8m);
        await AddStoreRowAsync(db, offer.Id, store.Id);
        var member = await AddMemberAsync(db, company.Id, "6910000001");
        var now = DateTime.UtcNow;

        SpecialOfferCoupon Used(string key, decimal? cost) => new()
        {
            SpecialOfferId = offer.Id, MemberId = member.Id, StoreId = store.Id, QualifyingReceiptId = key,
            CycleKey = key, ProductNameSnapshot = "Coffee", CashPriceSnapshot = 1m, UnitCostSnapshot = cost,
            Status = "Used", IssuedAt = now.AddHours(-3), UsedAt = now.AddHours(-1)
        };
        db.SpecialOfferCoupons.AddRange(Used("a", 0.8m), Used("b", 0.8m), Used("c", null));
        await db.SaveChangesAsync();

        Assert.True(SpecialOfferReportRange.TryResolve(null, null, now, out var range, out _));
        var report = await new SpecialOfferReportService(db).GetOfferReportAsync(company.Id, offer.Id, range);

        Assert.Equal(1.6m, report!.Totals.ProductCost);
        Assert.Equal(1, report.Totals.CostUnknownCount);
    }
}
