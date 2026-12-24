using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.Services;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.Tests;

/// <summary>
/// Covers the member-facing special-offer cycle used by the MAUI app
/// (<c>GET .../special-offers/cycles/mine</c> → <see cref="ISpecialOfferEngine.GetMyOpenCyclesAsync"/>)
/// plus the issue path that opens that cycle from a qualifying receipt.
/// </summary>
public class SpecialOfferEngineTests
{
    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new AppDbContext(options);
    }

    private static SpecialOfferEngine CreateEngine(AppDbContext db) =>
        new(db, new IdempotencyService(db));

    private static async Task<(Company company, Member member, Store store, string taxSerial)> SeedAsync(
        AppDbContext db, string suffix = "1")
    {
        var company = new Company
        {
            Name = $"C{suffix}",
            VatNumber = $"V{suffix}",
            Email = $"e{suffix}@x",
            Phone = $"p{suffix}"
        };
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        var store = new Store
        {
            CompanyId = company.Id,
            BusinessName = $"Station {suffix}",
            VatNumber = $"S{suffix}",
            ZipCode = "11111",
            Address = $"{suffix} Fuel Ave",
            City = "Athens",
            Region = "Attica",
            Phone = "2101111111",
            Email = $"store{suffix}@test.local"
        };
        db.Stores.Add(store);
        await db.SaveChangesAsync();

        var serial = $"TM-{store.Id}";
        db.TaxMachines.Add(new TaxMachine { SerialNumber = serial, StoreId = store.Id });

        var member = new Member
        {
            CompanyId = company.Id,
            MobileNumber = $"691000000{suffix[^1]}",
            ProfileCompleted = true,
            IsActive = true
        };
        db.Members.Add(member);
        await db.SaveChangesAsync();

        return (company, member, store, serial);
    }

    private static async Task<SpecialOffer> AddOfferAsync(
        AppDbContext db, int companyId, string name, string product,
        decimal cashPrice, decimal litresThreshold = 30m, int priority = 0,
        DateTime? validTo = null)
    {
        var offer = new SpecialOffer
        {
            CompanyId = companyId,
            Name = name,
            ProductName = product,
            CashPrice = cashPrice,
            TriggerType = "MinLitres",
            TriggerThreshold = litresThreshold,
            Priority = priority,
            ValidTo = validTo,
            IsActive = true
        };
        db.SpecialOffers.Add(offer);
        await db.SaveChangesAsync();
        return offer;
    }

    private static async Task AddStoreParticipationAsync(
        AppDbContext db, int offerId, int storeId, int allocation = 10, int redeemed = 0)
    {
        db.SpecialOfferStores.Add(new SpecialOfferStore
        {
            SpecialOfferId = offerId,
            StoreId = storeId,
            Allocation = allocation,
            RedeemedCount = redeemed,
            IsActive = true
        });
        await db.SaveChangesAsync();
    }

    private static async Task AddReceiptAsync(
        AppDbContext db, string id, int memberId, int storeId, string taxSerial,
        double litres = 35, decimal totalValue = 50m)
    {
        db.Receipts.Add(new Receipt
        {
            Id = id,
            MemberId = memberId,
            StoreId = storeId,
            TaxMachineSerial = taxSerial,
            TotalValue = totalValue,
            Litres = litres,
            ReceiptDateTime = DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task GetMyOpenCyclesAsync_ReturnsEmpty_WhenMemberHasNoLiveCoupons()
    {
        await using var db = CreateContext();
        var (company, member, _, _) = await SeedAsync(db);
        var engine = CreateEngine(db);

        var cycles = await engine.GetMyOpenCyclesAsync(company.Id, member.Id);

        Assert.Empty(cycles);
    }

    [Fact]
    public async Task EvaluateForReceiptAsync_ThenGetMyOpenCyclesAsync_ReturnsStoreBackedCycle()
    {
        await using var db = CreateContext();
        var (company, member, store, serial) = await SeedAsync(db);
        var offer = await AddOfferAsync(db, company.Id, "Coffee deal", "Espresso", 1.50m, litresThreshold: 30m);
        offer.ThumbnailUrl = "https://cdn.example/espresso-thumb.jpg";
        offer.ImageUrl = "https://cdn.example/espresso.jpg";
        offer.Description = "Fuel 30L and get coffee at the shop.";
        offer.ProductDescription = "Single espresso, served at the till.";
        await db.SaveChangesAsync();
        await AddStoreParticipationAsync(db, offer.Id, store.Id, allocation: 8);
        await AddReceiptAsync(db, "r-mine-1", member.Id, store.Id, serial, litres: 32);

        var engine = CreateEngine(db);
        var issued = await engine.EvaluateForReceiptAsync(
            company.Id, member.Id, "r-mine-1", store.Id, totalValue: 55, litres: 32, memberCategoryId: null);
        await db.SaveChangesAsync();

        Assert.Equal(1, issued);

        var cycles = await engine.GetMyOpenCyclesAsync(company.Id, member.Id);

        var cycle = Assert.Single(cycles);
        Assert.Equal($"{member.Id}:{store.Id}:r-mine-1", cycle.CycleKey);
        Assert.Equal(store.Id, cycle.StoreId);
        Assert.Equal(store.BusinessName, cycle.StoreName);
        Assert.Equal($"{store.Address}, {store.City}", cycle.StoreAddress);

        var option = Assert.Single(cycle.Options);
        Assert.Equal("Espresso", option.ProductName);
        Assert.Equal(1.50m, option.CashPrice);
        Assert.Equal("Coffee deal", option.OfferName);
        Assert.Equal("Issued", option.Status);
        Assert.Equal(8, option.RemainingStock);
        Assert.True(option.IsRedeemable);
        Assert.Equal("r-mine-1", option.QualifyingReceiptId);
        Assert.Equal("https://cdn.example/espresso-thumb.jpg", option.ThumbnailUrl);
        Assert.Equal("https://cdn.example/espresso.jpg", option.ImageUrl);
        Assert.Equal("Fuel 30L and get coffee at the shop.", option.Description);
        Assert.Equal("Single espresso, served at the till.", option.ProductDescription);
    }

    [Fact]
    public async Task EvaluateForReceiptAsync_DoesNotIssue_WhenBelowLitreThreshold()
    {
        await using var db = CreateContext();
        var (company, member, store, serial) = await SeedAsync(db);
        var offer = await AddOfferAsync(db, company.Id, "Coffee deal", "Espresso", 1.50m, litresThreshold: 30m);
        await AddStoreParticipationAsync(db, offer.Id, store.Id);
        await AddReceiptAsync(db, "r-low", member.Id, store.Id, serial, litres: 29.9);

        var engine = CreateEngine(db);
        var issued = await engine.EvaluateForReceiptAsync(
            company.Id, member.Id, "r-low", store.Id, totalValue: 40, litres: 29.9, memberCategoryId: null);
        await db.SaveChangesAsync();

        Assert.Equal(0, issued);
        Assert.Empty(await engine.GetMyOpenCyclesAsync(company.Id, member.Id));
    }

    [Fact]
    public async Task EvaluateForReceiptAsync_DoesNotIssue_WhenStoreDoesNotParticipate()
    {
        await using var db = CreateContext();
        var (company, member, store, serial) = await SeedAsync(db);
        await AddOfferAsync(db, company.Id, "Coffee deal", "Espresso", 1.50m);
        await AddReceiptAsync(db, "r-nopart", member.Id, store.Id, serial, litres: 40);

        var engine = CreateEngine(db);
        var issued = await engine.EvaluateForReceiptAsync(
            company.Id, member.Id, "r-nopart", store.Id, totalValue: 60, litres: 40, memberCategoryId: null);

        Assert.Equal(0, issued);
        Assert.Empty(await engine.GetMyOpenCyclesAsync(company.Id, member.Id));
    }

    [Fact]
    public async Task EvaluateForReceiptAsync_IsIdempotent_ForSameReceipt()
    {
        await using var db = CreateContext();
        var (company, member, store, serial) = await SeedAsync(db);
        var offer = await AddOfferAsync(db, company.Id, "Coffee deal", "Espresso", 1.50m);
        await AddStoreParticipationAsync(db, offer.Id, store.Id);
        await AddReceiptAsync(db, "r-retry", member.Id, store.Id, serial, litres: 35);

        var engine = CreateEngine(db);
        var first = await engine.EvaluateForReceiptAsync(
            company.Id, member.Id, "r-retry", store.Id, 50, 35, null);
        await db.SaveChangesAsync();
        var second = await engine.EvaluateForReceiptAsync(
            company.Id, member.Id, "r-retry", store.Id, 50, 35, null);
        await db.SaveChangesAsync();

        Assert.Equal(1, first);
        Assert.Equal(0, second);
        Assert.Equal(1, await db.SpecialOfferCoupons.CountAsync());
        Assert.Single(await engine.GetMyOpenCyclesAsync(company.Id, member.Id));
    }

    [Fact]
    public async Task EvaluateForReceiptAsync_DoesNotStack_WhileLiveCycleIsOpenAtStore()
    {
        await using var db = CreateContext();
        var (company, member, store, serial) = await SeedAsync(db);
        var offer = await AddOfferAsync(db, company.Id, "Coffee deal", "Espresso", 1.50m);
        await AddStoreParticipationAsync(db, offer.Id, store.Id);
        await AddReceiptAsync(db, "r-a", member.Id, store.Id, serial, litres: 35);
        await AddReceiptAsync(db, "r-b", member.Id, store.Id, serial, litres: 40);

        var engine = CreateEngine(db);
        Assert.Equal(1, await engine.EvaluateForReceiptAsync(
            company.Id, member.Id, "r-a", store.Id, 50, 35, null));
        await db.SaveChangesAsync();

        Assert.Equal(0, await engine.EvaluateForReceiptAsync(
            company.Id, member.Id, "r-b", store.Id, 60, 40, null));
        await db.SaveChangesAsync();

        var cycles = await engine.GetMyOpenCyclesAsync(company.Id, member.Id);
        var cycle = Assert.Single(cycles);
        Assert.Equal("r-a", Assert.Single(cycle.Options).QualifyingReceiptId);
    }

    [Fact]
    public async Task GetMyOpenCyclesAsync_HidesExpiredUsedCancelledAndOtherMembers()
    {
        await using var db = CreateContext();
        var (company, member, store, serial) = await SeedAsync(db);
        var other = new Member
        {
            CompanyId = company.Id,
            MobileNumber = "6910000099",
            ProfileCompleted = true,
            IsActive = true
        };
        db.Members.Add(other);
        await db.SaveChangesAsync();

        var offer = await AddOfferAsync(db, company.Id, "Coffee deal", "Espresso", 1.50m);
        await AddStoreParticipationAsync(db, offer.Id, store.Id);
        await AddReceiptAsync(db, "r-live", member.Id, store.Id, serial);
        await AddReceiptAsync(db, "r-exp", member.Id, store.Id, serial);
        await AddReceiptAsync(db, "r-used", member.Id, store.Id, serial);
        await AddReceiptAsync(db, "r-can", member.Id, store.Id, serial);
        await AddReceiptAsync(db, "r-other", other.Id, store.Id, serial);

        var now = DateTime.UtcNow;
        db.SpecialOfferCoupons.AddRange(
            new SpecialOfferCoupon
            {
                SpecialOfferId = offer.Id,
                MemberId = member.Id,
                StoreId = store.Id,
                QualifyingReceiptId = "r-live",
                CycleKey = $"{member.Id}:{store.Id}:r-live",
                ProductNameSnapshot = "Espresso",
                CashPriceSnapshot = 1.50m,
                Status = "Issued",
                IssuedAt = now,
                ExpiresAt = now.AddHours(2)
            },
            new SpecialOfferCoupon
            {
                SpecialOfferId = offer.Id,
                MemberId = member.Id,
                StoreId = store.Id,
                QualifyingReceiptId = "r-exp",
                CycleKey = $"{member.Id}:{store.Id}:r-exp",
                ProductNameSnapshot = "Espresso",
                CashPriceSnapshot = 1.50m,
                Status = "Issued",
                IssuedAt = now.AddHours(-3),
                ExpiresAt = now.AddMinutes(-1)
            },
            new SpecialOfferCoupon
            {
                SpecialOfferId = offer.Id,
                MemberId = member.Id,
                StoreId = store.Id,
                QualifyingReceiptId = "r-used",
                CycleKey = $"{member.Id}:{store.Id}:r-used",
                ProductNameSnapshot = "Espresso",
                CashPriceSnapshot = 1.50m,
                Status = "Used",
                IssuedAt = now.AddHours(-1),
                UsedAt = now.AddMinutes(-10)
            },
            new SpecialOfferCoupon
            {
                SpecialOfferId = offer.Id,
                MemberId = member.Id,
                StoreId = store.Id,
                QualifyingReceiptId = "r-can",
                CycleKey = $"{member.Id}:{store.Id}:r-can",
                ProductNameSnapshot = "Espresso",
                CashPriceSnapshot = 1.50m,
                Status = "Cancelled",
                CancelReason = "AdminCancelled",
                IssuedAt = now.AddHours(-1)
            },
            new SpecialOfferCoupon
            {
                SpecialOfferId = offer.Id,
                MemberId = other.Id,
                StoreId = store.Id,
                QualifyingReceiptId = "r-other",
                CycleKey = $"{other.Id}:{store.Id}:r-other",
                ProductNameSnapshot = "Espresso",
                CashPriceSnapshot = 1.50m,
                Status = "Issued",
                IssuedAt = now,
                ExpiresAt = now.AddHours(2)
            });
        await db.SaveChangesAsync();

        var engine = CreateEngine(db);
        var mine = await engine.GetMyOpenCyclesAsync(company.Id, member.Id);
        var theirs = await engine.GetMyOpenCyclesAsync(company.Id, other.Id);

        var mineCycle = Assert.Single(mine);
        Assert.Equal("r-live", Assert.Single(mineCycle.Options).QualifyingReceiptId);
        Assert.Equal("r-other", Assert.Single(Assert.Single(theirs).Options).QualifyingReceiptId);
    }

    [Fact]
    public async Task GetMyOpenCyclesAsync_ReturnsOneCyclePerStore_NewestWins_SoonestExpiryFirst()
    {
        await using var db = CreateContext();
        var (company, member, storeA, serialA) = await SeedAsync(db, "A");
        var storeB = new Store
        {
            CompanyId = company.Id,
            BusinessName = "Station B",
            VatNumber = "SB",
            ZipCode = "22222",
            Address = "2 Fuel Ave",
            City = "Piraeus",
            Region = "Attica",
            Phone = "2102222222",
            Email = "storeb@test.local"
        };
        db.Stores.Add(storeB);
        await db.SaveChangesAsync();
        db.TaxMachines.Add(new TaxMachine { SerialNumber = $"TM-{storeB.Id}", StoreId = storeB.Id });
        await db.SaveChangesAsync();

        var offer = await AddOfferAsync(db, company.Id, "Coffee deal", "Espresso", 1.50m);
        await AddStoreParticipationAsync(db, offer.Id, storeA.Id);
        await AddStoreParticipationAsync(db, offer.Id, storeB.Id);
        await AddReceiptAsync(db, "r-a-old", member.Id, storeA.Id, serialA);
        await AddReceiptAsync(db, "r-a-new", member.Id, storeA.Id, serialA);
        await AddReceiptAsync(db, "r-b", member.Id, storeB.Id, $"TM-{storeB.Id}");

        var now = DateTime.UtcNow;
        db.SpecialOfferCoupons.AddRange(
            new SpecialOfferCoupon
            {
                SpecialOfferId = offer.Id,
                MemberId = member.Id,
                StoreId = storeA.Id,
                QualifyingReceiptId = "r-a-old",
                CycleKey = $"{member.Id}:{storeA.Id}:r-a-old",
                ProductNameSnapshot = "Espresso",
                CashPriceSnapshot = 1.50m,
                Status = "Issued",
                IssuedAt = now.AddHours(-2),
                ExpiresAt = now.AddHours(10)
            },
            new SpecialOfferCoupon
            {
                SpecialOfferId = offer.Id,
                MemberId = member.Id,
                StoreId = storeA.Id,
                QualifyingReceiptId = "r-a-new",
                CycleKey = $"{member.Id}:{storeA.Id}:r-a-new",
                ProductNameSnapshot = "Espresso",
                CashPriceSnapshot = 1.50m,
                Status = "Issued",
                IssuedAt = now.AddMinutes(-5),
                ExpiresAt = now.AddHours(8)
            },
            new SpecialOfferCoupon
            {
                SpecialOfferId = offer.Id,
                MemberId = member.Id,
                StoreId = storeB.Id,
                QualifyingReceiptId = "r-b",
                CycleKey = $"{member.Id}:{storeB.Id}:r-b",
                ProductNameSnapshot = "Espresso",
                CashPriceSnapshot = 1.50m,
                Status = "Issued",
                IssuedAt = now.AddMinutes(-1),
                ExpiresAt = now.AddHours(1)
            });
        await db.SaveChangesAsync();

        var engine = CreateEngine(db);
        var cycles = await engine.GetMyOpenCyclesAsync(company.Id, member.Id);

        Assert.Equal(2, cycles.Count);
        Assert.Equal(storeB.Id, cycles[0].StoreId);
        Assert.Equal("Station B", cycles[0].StoreName);
        Assert.Equal("2 Fuel Ave, Piraeus", cycles[0].StoreAddress);
        Assert.Equal("r-b", Assert.Single(cycles[0].Options).QualifyingReceiptId);

        Assert.Equal(storeA.Id, cycles[1].StoreId);
        Assert.Equal("r-a-new", Assert.Single(cycles[1].Options).QualifyingReceiptId);

        var posA = await engine.GetOpenCycleAsync(company.Id, member.Id, storeA.Id);
        Assert.NotNull(posA);
        Assert.Equal("r-a-new", posA.QualifyingReceiptId);
        Assert.Null(await engine.GetOpenCycleAsync(company.Id, member.Id, storeA.Id + 999));
    }

    [Fact]
    public async Task GetMyOpenCyclesAsync_MarksOutOfStockOptionNotRedeemable()
    {
        await using var db = CreateContext();
        var (company, member, store, serial) = await SeedAsync(db);
        var offer = await AddOfferAsync(db, company.Id, "Coffee deal", "Espresso", 1.50m);
        await AddStoreParticipationAsync(db, offer.Id, store.Id, allocation: 3, redeemed: 3);
        await AddReceiptAsync(db, "r-oos", member.Id, store.Id, serial);

        db.SpecialOfferCoupons.Add(new SpecialOfferCoupon
        {
            SpecialOfferId = offer.Id,
            MemberId = member.Id,
            StoreId = store.Id,
            QualifyingReceiptId = "r-oos",
            CycleKey = $"{member.Id}:{store.Id}:r-oos",
            ProductNameSnapshot = "Espresso",
            CashPriceSnapshot = 1.50m,
            Status = "Issued",
            IssuedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        var engine = CreateEngine(db);
        var option = Assert.Single(Assert.Single(await engine.GetMyOpenCyclesAsync(company.Id, member.Id)).Options);

        Assert.Equal(0, option.RemainingStock);
        Assert.False(option.IsRedeemable);
        Assert.Equal("Issued", option.Status);
    }

    [Fact]
    public async Task EvaluateForReceiptAsync_IssuesOneCouponPerMatchingOffer()
    {
        await using var db = CreateContext();
        var (company, member, store, serial) = await SeedAsync(db);
        var coffee = await AddOfferAsync(db, company.Id, "Coffee", "Espresso", 1.50m, priority: 20);
        var water = await AddOfferAsync(db, company.Id, "Water", "Water 500ml", 0.50m, priority: 10);
        await AddStoreParticipationAsync(db, coffee.Id, store.Id);
        await AddStoreParticipationAsync(db, water.Id, store.Id);
        await AddReceiptAsync(db, "r-multi", member.Id, store.Id, serial, litres: 40);

        var engine = CreateEngine(db);
        var issued = await engine.EvaluateForReceiptAsync(
            company.Id, member.Id, "r-multi", store.Id, 70, 40, null);
        await db.SaveChangesAsync();

        Assert.Equal(2, issued);

        var cycle = Assert.Single(await engine.GetMyOpenCyclesAsync(company.Id, member.Id));
        var names = cycle.Options.Select(o => o.ProductName).ToList();
        Assert.Equal(["Espresso", "Water 500ml"], names);
    }

    [Fact]
    public async Task CancelForReversedReceiptAsync_RemovesCycleFromMine()
    {
        await using var db = CreateContext();
        var (company, member, store, serial) = await SeedAsync(db);
        var offer = await AddOfferAsync(db, company.Id, "Coffee deal", "Espresso", 1.50m);
        await AddStoreParticipationAsync(db, offer.Id, store.Id);
        await AddReceiptAsync(db, "r-rev", member.Id, store.Id, serial, litres: 40);

        var engine = CreateEngine(db);
        await engine.EvaluateForReceiptAsync(company.Id, member.Id, "r-rev", store.Id, 70, 40, null);
        await db.SaveChangesAsync();
        Assert.Single(await engine.GetMyOpenCyclesAsync(company.Id, member.Id));

        var cancelled = await engine.CancelForReversedReceiptAsync("r-rev");
        await db.SaveChangesAsync();

        Assert.Equal(1, cancelled);
        Assert.Empty(await engine.GetMyOpenCyclesAsync(company.Id, member.Id));
        Assert.Equal("ReceiptReversed", (await db.SpecialOfferCoupons.SingleAsync()).CancelReason);
    }

    // ── Available offers (Home discovery) ────────────────────────────────────────────

    private static async Task<(Store store, string serial)> AddStoreAsync(AppDbContext db, int companyId, string suffix)
    {
        var store = new Store
        {
            CompanyId = companyId,
            BusinessName = $"Station {suffix}",
            VatNumber = $"S{suffix}",
            ZipCode = "22222",
            Address = $"{suffix} Fuel Ave",
            City = "Piraeus",
            Region = "Attica",
            Phone = "2102222222",
            Email = $"store{suffix}@test.local"
        };
        db.Stores.Add(store);
        await db.SaveChangesAsync();

        var serial = $"TM-{store.Id}";
        db.TaxMachines.Add(new TaxMachine { SerialNumber = serial, StoreId = store.Id });
        await db.SaveChangesAsync();
        return (store, serial);
    }

    [Fact]
    public async Task GetAvailableOffersAsync_Home_HidesOffer_WhenMemberHasNoReceipts()
    {
        await using var db = CreateContext();
        var (company, member, store, _) = await SeedAsync(db);
        var offer = await AddOfferAsync(db, company.Id, "Coffee deal", "Espresso", 1.50m);
        await AddStoreParticipationAsync(db, offer.Id, store.Id);

        var offers = await CreateEngine(db).GetAvailableOffersAsync(company.Id, member.Id);

        Assert.Empty(offers);
    }

    [Fact]
    public async Task GetAvailableOffersAsync_Home_ShowsOffer_WhenMemberHasReceiptAtParticipatingStoreWithStock()
    {
        await using var db = CreateContext();
        var (company, member, store, serial) = await SeedAsync(db);
        var offer = await AddOfferAsync(db, company.Id, "Coffee deal", "Espresso", 1.50m);
        await AddStoreParticipationAsync(db, offer.Id, store.Id, allocation: 5);
        await AddReceiptAsync(db, "r-visit", member.Id, store.Id, serial, litres: 5);

        var offers = await CreateEngine(db).GetAvailableOffersAsync(company.Id, member.Id);

        var summary = Assert.Single(offers);
        Assert.Equal(offer.Id, summary.Id);
        Assert.Equal(1, summary.StoreCount);
    }

    [Fact]
    public async Task GetAvailableOffersAsync_Home_HidesOffer_WhenReceiptOnlyAtNonParticipatingStore()
    {
        await using var db = CreateContext();
        var (company, member, participating, _) = await SeedAsync(db);
        var (other, otherSerial) = await AddStoreAsync(db, company.Id, "X");
        var offer = await AddOfferAsync(db, company.Id, "Coffee deal", "Espresso", 1.50m);
        await AddStoreParticipationAsync(db, offer.Id, participating.Id);
        await AddReceiptAsync(db, "r-other", member.Id, other.Id, otherSerial);

        var offers = await CreateEngine(db).GetAvailableOffersAsync(company.Id, member.Id);

        Assert.Empty(offers);
    }

    [Fact]
    public async Task GetAvailableOffersAsync_Home_HidesOffer_WhenVisitedStoreIsOutOfStock()
    {
        await using var db = CreateContext();
        var (company, member, soldOut, soldOutSerial) = await SeedAsync(db);
        var (inStock, _) = await AddStoreAsync(db, company.Id, "B");
        var offer = await AddOfferAsync(db, company.Id, "Coffee deal", "Espresso", 1.50m);
        await AddStoreParticipationAsync(db, offer.Id, soldOut.Id, allocation: 3, redeemed: 3);
        await AddStoreParticipationAsync(db, offer.Id, inStock.Id, allocation: 3);
        await AddReceiptAsync(db, "r-soldout", member.Id, soldOut.Id, soldOutSerial);

        var offers = await CreateEngine(db).GetAvailableOffersAsync(company.Id, member.Id);

        Assert.Empty(offers);
    }

    [Fact]
    public async Task GetAvailableOffersAsync_Home_HidesOffer_WhenVisitedStoreParticipationIsInactive()
    {
        await using var db = CreateContext();
        var (company, member, inactive, inactiveSerial) = await SeedAsync(db);
        var (active, _) = await AddStoreAsync(db, company.Id, "B");
        var offer = await AddOfferAsync(db, company.Id, "Coffee deal", "Espresso", 1.50m);
        await AddStoreParticipationAsync(db, offer.Id, inactive.Id);
        await AddStoreParticipationAsync(db, offer.Id, active.Id);
        (await db.SpecialOfferStores.SingleAsync(s => s.StoreId == inactive.Id)).IsActive = false;
        await db.SaveChangesAsync();
        await AddReceiptAsync(db, "r-inactive", member.Id, inactive.Id, inactiveSerial);

        var offers = await CreateEngine(db).GetAvailableOffersAsync(company.Id, member.Id);

        Assert.Empty(offers);
    }

    [Fact]
    public async Task GetAvailableOffersAsync_Home_CountsReceiptsOfAnyAge()
    {
        await using var db = CreateContext();
        var (company, member, store, serial) = await SeedAsync(db);
        var offer = await AddOfferAsync(db, company.Id, "Coffee deal", "Espresso", 1.50m);
        await AddStoreParticipationAsync(db, offer.Id, store.Id);
        await AddReceiptAsync(db, "r-ancient", member.Id, store.Id, serial);
        var receipt = await db.Receipts.SingleAsync();
        receipt.ReceiptDateTime = DateTime.UtcNow.AddYears(-5);
        receipt.CreatedAt = DateTime.UtcNow.AddYears(-5);
        await db.SaveChangesAsync();

        var offers = await CreateEngine(db).GetAvailableOffersAsync(company.Id, member.Id);

        Assert.Equal(offer.Id, Assert.Single(offers).Id);
    }

    [Fact]
    public async Task GetAvailableOffersAsync_StoreScoped_DoesNotRequireReceipts()
    {
        await using var db = CreateContext();
        var (company, member, store, _) = await SeedAsync(db);
        var offer = await AddOfferAsync(db, company.Id, "Coffee deal", "Espresso", 1.50m);
        await AddStoreParticipationAsync(db, offer.Id, store.Id);

        var offers = await CreateEngine(db).GetAvailableOffersAsync(company.Id, member.Id, store.Id);

        var summary = Assert.Single(offers);
        Assert.Equal(offer.Id, summary.Id);
        Assert.Equal(store.Id, summary.StoreId);
    }

    [Fact]
    public async Task GetAvailableOffersAsync_ReturnsOfferTermsAndConditions()
    {
        await using var db = CreateContext();
        var (company, member, store, _) = await SeedAsync(db);
        var offer = await AddOfferAsync(db, company.Id, "Coffee deal", "Espresso", 1.50m);
        offer.TermsAndConditions = "One per visit. While stocks last.";
        await db.SaveChangesAsync();
        await AddStoreParticipationAsync(db, offer.Id, store.Id);

        var offers = await CreateEngine(db).GetAvailableOffersAsync(company.Id, member.Id, store.Id);

        var summary = Assert.Single(offers);
        Assert.Equal("One per visit. While stocks last.", summary.TermsAndConditions);
    }
}
