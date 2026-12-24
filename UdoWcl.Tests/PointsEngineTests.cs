using System;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using UdoWcl.ApiService.Services;
using UdoWcl.ApiService.DTOs;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;
using UdoWcl.Tests.Fakes;

namespace UdoWcl.Tests;

public class PointsEngineTests
{
    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new AppDbContext(options);
    }

    [Fact]
    public async Task CheckTierAsync_WritesTierHistoryRow_WhenCategoryChanges()
    {
        await using var db = CreateContext();
        var sms = new FakeSmsSender();
        var idemp = new IdempotencyService(db);
        var engine = new PointsEngine(db, NullLogger<PointsEngine>.Instance, sms, idemp, new FakeAuthService());

        var company = new Company { Name = "TierCo", VatNumber = "VT", Email = "t@x", Phone = "pt" };
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        var scheme = new RewardScheme { CompanyId = company.Id, AutoUpgradeTier = true, IsActive = true };
        db.RewardSchemes.Add(scheme);

        var gold = new MemberCategory { CompanyId = company.Id, Name = "Gold", MinLifeTimePoints = 100 };
        db.MemberCategories.Add(gold);

        var member = new Member
        {
            CompanyId = company.Id,
            MobileNumber = "6900000099",
            ProfileCompleted = true,
            LifeTimePoints = 150
        };
        db.Members.Add(member);
        await db.SaveChangesAsync();

        await engine.CheckTierAsync(member, scheme, reason: "PointsEarned");
        await db.SaveChangesAsync();

        Assert.Equal(gold.Id, member.CategoryId);

        var history = await db.MemberTierHistories.SingleAsync(h => h.MemberId == member.Id);
        Assert.Null(history.PreviousCategoryId);
        Assert.Equal(gold.Id, history.NewCategoryId);
        Assert.Equal("PointsEarned", history.Reason);
        Assert.Equal(company.Id, history.CompanyId);
    }

    [Fact]
    public async Task CheckTierAsync_DoesNotWriteHistoryRow_WhenCategoryUnchanged()
    {
        await using var db = CreateContext();
        var sms = new FakeSmsSender();
        var idemp = new IdempotencyService(db);
        var engine = new PointsEngine(db, NullLogger<PointsEngine>.Instance, sms, idemp, new FakeAuthService());

        var company = new Company { Name = "TierCo2", VatNumber = "VT2", Email = "t2@x", Phone = "pt2" };
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        var scheme = new RewardScheme { CompanyId = company.Id, AutoUpgradeTier = true, IsActive = true };
        db.RewardSchemes.Add(scheme);

        var member = new Member
        {
            CompanyId = company.Id,
            MobileNumber = "6900000098",
            ProfileCompleted = true,
            LifeTimePoints = 10
        };
        db.Members.Add(member);
        await db.SaveChangesAsync();

        await engine.CheckTierAsync(member, scheme, reason: "PointsEarned");
        await db.SaveChangesAsync();

        Assert.Null(member.CategoryId);
        Assert.False(await db.MemberTierHistories.AnyAsync(h => h.MemberId == member.Id));
    }

    [Fact]
    public async Task EarnAsync_ReturnsZero_WhenBelowMinReceiptValue()
    {
        await using var db = CreateContext();
        var sms = new FakeSmsSender();
        var idemp = new IdempotencyService(db);
        var engine = new PointsEngine(db, NullLogger<PointsEngine>.Instance, sms, idemp, new FakeAuthService());

        var company = new Company { Name = "C", VatNumber = "V", Email = "e@x", Phone = "p" };
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        var scheme = new RewardScheme { CompanyId = company.Id, MinReceiptValueEuro = 5m, IsActive = true };
        db.RewardSchemes.Add(scheme);

        var rule = new PointsRule
        {
            CompanyId = company.Id,
            Name = "per euro",
            TriggerType = "PerEuro",
            BasePointsPerUnit = 1,
            Multiplier = 1m,
            IsActive = true
        };
        db.PointsRules.Add(rule);

        var member = new Member { CompanyId = company.Id, MobileNumber = "6900000000", ProfileCompleted = true };
        db.Members.Add(member);
        await db.SaveChangesAsync();

        var pts = await engine.EarnAsync(company.Id, member.Id, "r1", totalValue: 4.99m, litres: 0, productCategoryId: null, memberCategoryId: null, fuelCode: null);

        Assert.Equal(0, pts);
    }

    [Fact]
    public async Task EarnAsync_RoundsUp_WhenSchemeModeUp()
    {
        await using var db = CreateContext();
        var sms = new FakeSmsSender();
        var idemp = new IdempotencyService(db);
        var engine = new PointsEngine(db, NullLogger<PointsEngine>.Instance, sms, idemp, new FakeAuthService());

        var company = new Company { Name = "C2", VatNumber = "V2", Email = "e2@x", Phone = "p2" };
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        var scheme = new RewardScheme { CompanyId = company.Id, PointsRoundingMode = "Up", IsActive = true };
        db.RewardSchemes.Add(scheme);

        var rule = new PointsRule
        {
            CompanyId = company.Id,
            Name = "per euro",
            TriggerType = "PerEuro",
            BasePointsPerUnit = 1,
            Multiplier = 1m,
            IsActive = true
        };
        db.PointsRules.Add(rule);

        var member = new Member { CompanyId = company.Id, MobileNumber = "6900000001", ProfileCompleted = true };
        db.Members.Add(member);
        await db.SaveChangesAsync();

        var pts = await engine.EarnAsync(company.Id, member.Id, "r2", totalValue: 1.5m, litres: 0, productCategoryId: null, memberCategoryId: null, fuelCode: null);
        // Persist the transaction that EarnAsync created
        await db.SaveChangesAsync();

        Assert.Equal(2, pts);
        var updated = await db.Members.FindAsync(member.Id);
        Assert.Equal(2, updated!.TotalUsablePoints);
    }

    [Fact]
    public async Task EarnAsync_ReturnsZero_WhenOnlyBirthdayRuleExists()
    {
        await using var db = CreateContext();
        var sms = new FakeSmsSender();
        var idemp = new IdempotencyService(db);
        var engine = new PointsEngine(db, NullLogger<PointsEngine>.Instance, sms, idemp, new FakeAuthService());

        var company = new Company { Name = "CB", VatNumber = "VB", Email = "eb@x", Phone = "pb" };
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        db.RewardSchemes.Add(new RewardScheme { CompanyId = company.Id, IsActive = true });
        db.PointsRules.Add(new PointsRule
        {
            CompanyId = company.Id,
            Name = "birthday",
            TriggerType = "Birthday",
            BonusPoints = 50,
            Multiplier = 1m,
            Priority = 100,
            IsActive = true
        });

        var member = new Member { CompanyId = company.Id, MobileNumber = "6900000077", ProfileCompleted = true };
        db.Members.Add(member);
        await db.SaveChangesAsync();

        var pts = await engine.EarnAsync(company.Id, member.Id, "rb", totalValue: 20m, litres: 10, productCategoryId: null, memberCategoryId: null, fuelCode: "XYZ");
        await db.SaveChangesAsync();

        Assert.Equal(0, pts);
        Assert.Equal(0, (await db.Members.FindAsync(member.Id))!.TotalUsablePoints);
        Assert.False(await db.MemberTransactions.AnyAsync(t => t.MemberId == member.Id));
    }

    [Fact]
    public async Task EarnAsync_FuelRouting_UsesPerLitre_WhenCompanyRegistryPresent()
    {
        await using var db = CreateContext();
        var sms = new FakeSmsSender();
        var idemp = new IdempotencyService(db);
        var engine = new PointsEngine(db, NullLogger<PointsEngine>.Instance, sms, idemp, new FakeAuthService());

        var company = new Company { Name = "C3", VatNumber = "V3", Email = "e3@x", Phone = "p3" };
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        db.CompanyFuelCodes.Add(new CompanyFuelCode { CompanyId = company.Id, FuelCode = "DIESEL" });

        var perLitre = new PointsRule
        {
            CompanyId = company.Id,
            Name = "per litre",
            TriggerType = "PerLitre",
            BasePointsPerUnit = 2,
            Multiplier = 1m,
            Priority = 10,
            IsActive = true
        };
        var perEuro = new PointsRule
        {
            CompanyId = company.Id,
            Name = "per euro",
            TriggerType = "PerEuro",
            BasePointsPerUnit = 100,
            Multiplier = 1m,
            Priority = 1,
            IsActive = true
        };
        db.PointsRules.Add(perLitre);
        db.PointsRules.Add(perEuro);

        var member = new Member { CompanyId = company.Id, MobileNumber = "6900000002", ProfileCompleted = true };
        db.Members.Add(member);
        await db.SaveChangesAsync();

        var pts = await engine.EarnAsync(company.Id, member.Id, "r3", totalValue: 0, litres: 10, productCategoryId: null, memberCategoryId: null, fuelCode: "DIESEL");

        Assert.Equal(20, pts);
    }

    [Fact]
    public async Task EarnAsync_FuelRouting_StoreSpecificCode_TripsCompanyWideFuelGate()
    {
        await using var db = CreateContext();
        var sms = new FakeSmsSender();
        var idemp = new IdempotencyService(db);
        var engine = new PointsEngine(db, NullLogger<PointsEngine>.Instance, sms, idemp, new FakeAuthService());

        var company = new Company { Name = "C3b", VatNumber = "V3b", Email = "e3b@x", Phone = "p3b" };
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        var store = new Store
        {
            CompanyId = company.Id,
            BusinessName = "Store A",
            VatNumber = "123456789",
            ZipCode = "12345",
            Address = "Addr",
            City = "City",
            Region = "Region",
            Phone = "2100000000",
            Email = "store@x"
        };
        db.Stores.Add(store);
        await db.SaveChangesAsync();

        // Store-specific custom code for the same physical fuel (a second provider's name).
        db.CompanyFuelCodes.Add(new CompanyFuelCode { CompanyId = company.Id, StoreId = store.Id, FuelCode = "PETRELAIO_B" });

        var perLitre = new PointsRule
        {
            CompanyId = company.Id,
            Name = "per litre",
            TriggerType = "PerLitre",
            BasePointsPerUnit = 2,
            Multiplier = 1m,
            Priority = 10,
            IsActive = true
        };
        var perEuro = new PointsRule
        {
            CompanyId = company.Id,
            Name = "per euro",
            TriggerType = "PerEuro",
            BasePointsPerUnit = 100,
            Multiplier = 1m,
            Priority = 1,
            IsActive = true
        };
        db.PointsRules.Add(perLitre);
        db.PointsRules.Add(perEuro);

        var member = new Member { CompanyId = company.Id, MobileNumber = "6900000003", ProfileCompleted = true };
        db.Members.Add(member);
        await db.SaveChangesAsync();

        // A receipt carrying the store-specific code must still be recognised as fuel company-wide.
        var pts = await engine.EarnAsync(company.Id, member.Id, "r3b", totalValue: 0, litres: 10, productCategoryId: null, memberCategoryId: null, fuelCode: "PETRELAIO_B");

        Assert.Equal(20, pts);
    }

    [Fact]
    public async Task RedeemAsync_ReturnsInsufficientPoints_WhenMemberHasNotEnough()
    {
        await using var db = CreateContext();
        var sms = new FakeSmsSender();
        var idemp = new IdempotencyService(db);
        var engine = new PointsEngine(db, NullLogger<PointsEngine>.Instance, sms, idemp, new FakeAuthService());

        var company = new Company { Name = "C4", VatNumber = "V4", Email = "e4@x", Phone = "p4" };
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        var scheme = new RewardScheme { CompanyId = company.Id, IsActive = true };
        db.RewardSchemes.Add(scheme);

        var member = new Member { CompanyId = company.Id, MobileNumber = "6900000003", ProfileCompleted = true, TotalUsablePoints = 50 };
        db.Members.Add(member);

        var reward = new RewardType { CompanyId = company.Id, Name = "R1", PointsCost = 100, IsActive = true };
        db.RewardTypes.Add(reward);
        await db.SaveChangesAsync();

        var req = new CreateRedemptionRequest(member.Id, reward.Id, IdempotencyKey: Guid.NewGuid().ToString());
        var (success, error, dto) = await engine.RedeemAsync(company.Id, req, operatorUserId: null);

        Assert.False(success);
        Assert.Equal("InsufficientPoints", error);
    }

    [Fact]
    public async Task RedeemAsync_Success_DeductsPointsAndCreatesRedemption()
    {
        await using var db = CreateContext();
        var sms = new FakeSmsSender();
        var idemp = new IdempotencyService(db);
        var engine = new PointsEngine(db, NullLogger<PointsEngine>.Instance, sms, idemp, new FakeAuthService());

        var company = new Company { Name = "C5", VatNumber = "V5", Email = "e5@x", Phone = "p5" };
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        var scheme = new RewardScheme { CompanyId = company.Id, IsActive = true };
        db.RewardSchemes.Add(scheme);

        var member = new Member { CompanyId = company.Id, MobileNumber = "6900000004", ProfileCompleted = true, TotalUsablePoints = 500, LifeTimePoints = 500 };
        db.Members.Add(member);

        var reward = new RewardType { CompanyId = company.Id, Name = "R2", PointsCost = 200, Value = 5m, IsActive = true, RewardKind = "Coupon" };
        db.RewardTypes.Add(reward);
        await db.SaveChangesAsync();

        var idKey = Guid.NewGuid().ToString();
        var req = new CreateRedemptionRequest(member.Id, reward.Id, IdempotencyKey: idKey);
        var (success, error, dto) = await engine.RedeemAsync(company.Id, req, operatorUserId: null);

        Assert.True(success);
        Assert.Null(error);
        Assert.NotNull(dto);

        // Verify DB state: points deducted and redemption exists
        var refreshed = await db.Members.FindAsync(member.Id);
        Assert.Equal(300, refreshed!.TotalUsablePoints);

        var red = await db.Redemptions.FirstOrDefaultAsync(r => r.MemberId == member.Id && r.RewardTypeId == reward.Id);
        Assert.NotNull(red);
    }

    [Fact]
    public async Task EarnAsync_ExcludedStore_FallsThroughToLowerPriorityRule()
    {
        await using var db = CreateContext();
        var engine = CreateEngine(db);
        var (company, excluded, _, member) = await SeedFuelCompanyAsync(db);

        var zero = ZeroFuelRule(company.Id, priority: 10);
        zero.ExcludedStores = [new PointsRuleExcludedStore { StoreId = excluded.Id }];
        var earn = EarnFuelRule(company.Id, priority: 1);
        db.PointsRules.AddRange(zero, earn);
        await db.SaveChangesAsync();

        var pts = await engine.EarnAsync(company.Id, member.Id, "rx1", 0, 10, null, null, "DIESEL", excluded.Id);
        await db.SaveChangesAsync();

        Assert.Equal(20, pts);
        var tx = await db.MemberTransactions.SingleAsync();
        Assert.Equal(earn.Id, tx.PointsRuleId);
    }

    [Fact]
    public async Task EarnAsync_StoreNotExcluded_ZeroRuleStopsAndWritesNoLedger()
    {
        await using var db = CreateContext();
        var engine = CreateEngine(db);
        var (company, excluded, other, member) = await SeedFuelCompanyAsync(db);

        var zero = ZeroFuelRule(company.Id, priority: 10);
        zero.ExcludedStores = [new PointsRuleExcludedStore { StoreId = excluded.Id }];
        db.PointsRules.Add(zero);
        db.PointsRules.Add(EarnFuelRule(company.Id, priority: 1));
        await db.SaveChangesAsync();

        var pts = await engine.EarnAsync(company.Id, member.Id, "rx2", 0, 10, null, null, "DIESEL", other.Id);
        await db.SaveChangesAsync();

        Assert.Equal(0, pts);
        Assert.False(await db.MemberTransactions.AnyAsync());
    }

    [Fact]
    public async Task EarnAsync_EmptyExclusionList_StillUsesZeroRule()
    {
        await using var db = CreateContext();
        var engine = CreateEngine(db);
        var (company, store, _, member) = await SeedFuelCompanyAsync(db);

        db.PointsRules.Add(ZeroFuelRule(company.Id, priority: 10));
        db.PointsRules.Add(EarnFuelRule(company.Id, priority: 1));
        await db.SaveChangesAsync();

        var pts = await engine.EarnAsync(company.Id, member.Id, "rx3", 0, 10, null, null, "DIESEL", store.Id);

        Assert.Equal(0, pts);
        Assert.False(await db.MemberTransactions.AnyAsync());
    }

    [Fact]
    public async Task EarnAsync_NullStoreId_IgnoresExclusions()
    {
        await using var db = CreateContext();
        var engine = CreateEngine(db);
        var (company, excluded, _, member) = await SeedFuelCompanyAsync(db);

        var zero = ZeroFuelRule(company.Id, priority: 10);
        zero.ExcludedStores = [new PointsRuleExcludedStore { StoreId = excluded.Id }];
        db.PointsRules.Add(zero);
        db.PointsRules.Add(EarnFuelRule(company.Id, priority: 1));
        await db.SaveChangesAsync();

        var pts = await engine.EarnAsync(company.Id, member.Id, "rx4", 0, 10, null, null, "DIESEL", storeId: null);

        Assert.Equal(0, pts);
    }

    [Fact]
    public async Task EarnAsync_ExcludedStore_DoesNotUseLowerRuleWithDifferentFuelCode()
    {
        await using var db = CreateContext();
        var engine = CreateEngine(db);
        var (company, excluded, _, member) = await SeedFuelCompanyAsync(db);

        var zero = ZeroFuelRule(company.Id, priority: 10);
        zero.ExcludedStores = [new PointsRuleExcludedStore { StoreId = excluded.Id }];
        var otherFuel = EarnFuelRule(company.Id, priority: 1);
        otherFuel.FuelCodes = [new PointsRuleFuelCode { FuelCode = "PETROL" }];
        db.PointsRules.AddRange(zero, otherFuel);
        await db.SaveChangesAsync();

        var pts = await engine.EarnAsync(company.Id, member.Id, "rx5", 0, 10, null, null, "DIESEL", excluded.Id);

        Assert.Equal(0, pts);
        Assert.False(await db.MemberTransactions.AnyAsync());
    }

    [Fact]
    public async Task EarnAsync_ExcludedStore_DoesNotFallThroughToPerEuroOnFuelReceipt()
    {
        await using var db = CreateContext();
        var engine = CreateEngine(db);
        var (company, excluded, _, member) = await SeedFuelCompanyAsync(db);

        var zero = ZeroFuelRule(company.Id, priority: 10);
        zero.ExcludedStores = [new PointsRuleExcludedStore { StoreId = excluded.Id }];
        db.PointsRules.Add(zero);
        db.PointsRules.Add(new PointsRule
        {
            CompanyId = company.Id,
            Name = "per euro",
            TriggerType = "PerEuro",
            BasePointsPerUnit = 100,
            Multiplier = 1m,
            Priority = 1,
            IsActive = true
        });
        await db.SaveChangesAsync();

        var pts = await engine.EarnAsync(company.Id, member.Id, "rx6", 50m, 10, null, null, "DIESEL", excluded.Id);

        Assert.Equal(0, pts);
        Assert.False(await db.MemberTransactions.AnyAsync());
    }

    private static PointsEngine CreateEngine(AppDbContext db) =>
        new(db, NullLogger<PointsEngine>.Instance, new FakeSmsSender(), new IdempotencyService(db), new FakeAuthService());

    // ── Scheme fallback in ApplyDeltaAsync (birthday / manual awards must expire and move tier) ──

    private static async Task<(Company company, Member member, MemberCategory gold)> SeedExpiringSchemeAsync(
        AppDbContext db, string expiryPolicy = "Rolling")
    {
        var company = new Company { Name = "ExpCo", VatNumber = "VE", Email = "e@x", Phone = "pe" };
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        db.RewardSchemes.Add(new RewardScheme
        {
            CompanyId = company.Id, IsActive = true, AutoUpgradeTier = true,
            ExpiryPolicy = expiryPolicy, ExpiryMonths = 12
        });
        var gold = new MemberCategory { CompanyId = company.Id, Name = "Gold", MinLifeTimePoints = 80 };
        db.MemberCategories.Add(gold);
        var member = new Member
        {
            CompanyId = company.Id, MobileNumber = "6900000066", ProfileCompleted = true,
            BirthDate = DateTime.UtcNow.Date.AddYears(-30)
        };
        db.Members.Add(member);
        await db.SaveChangesAsync();
        return (company, member, gold);
    }

    [Theory]
    [InlineData("BirthdayBonus")]
    [InlineData("ManualAdjustment")]
    public async Task ApplyDeltaAsync_NullScheme_LoadsActiveScheme_AndSchedulesExpiryLot(string kind)
    {
        await using var db = CreateContext();
        var (_, member, _) = await SeedExpiringSchemeAsync(db);
        var engine = CreateEngine(db);

        await engine.ApplyDeltaAsync(member, 80, kind, scheduleExpiry: true, scheme: null);
        await db.SaveChangesAsync();

        var lot = await db.PointsExpiries.SingleAsync();
        Assert.Equal(80, lot.Points);
        Assert.Equal(80, lot.RemainingPoints);
        Assert.InRange(lot.ExpiresAt, DateTime.UtcNow.AddMonths(12).AddMinutes(-5), DateTime.UtcNow.AddMonths(12).AddMinutes(5));
    }

    [Fact]
    public async Task ApplyDeltaAsync_NullScheme_EvaluatesTier_WhenAwardCrossesThreshold()
    {
        await using var db = CreateContext();
        var (_, member, gold) = await SeedExpiringSchemeAsync(db);
        var engine = CreateEngine(db);

        await engine.ApplyDeltaAsync(member, 80, "BirthdayBonus", scheduleExpiry: true, scheme: null);
        await db.SaveChangesAsync();

        Assert.Equal(gold.Id, member.CategoryId);
    }

    [Fact]
    public async Task ApplyDeltaAsync_NoneExpiryPolicy_CreatesNoLot()
    {
        await using var db = CreateContext();
        var (_, member, _) = await SeedExpiringSchemeAsync(db, expiryPolicy: "None");

        await CreateEngine(db).ApplyDeltaAsync(member, 80, "BirthdayBonus", scheduleExpiry: true);
        await db.SaveChangesAsync();

        Assert.Empty(db.PointsExpiries);
    }

    [Fact]
    public async Task ApplyDeltaAsync_WelcomeBonus_StillNeverExpires()
    {
        await using var db = CreateContext();
        var (_, member, _) = await SeedExpiringSchemeAsync(db);

        await CreateEngine(db).ApplyDeltaAsync(member, 50, "WelcomeBonus", forceTierEvaluate: true);
        await db.SaveChangesAsync();

        Assert.Empty(db.PointsExpiries);
    }

    [Fact]
    public async Task BirthdayPointsJob_AwardGetsExpiryLot_AndMovesTier()
    {
        await using var db = CreateContext();
        var (company, member, gold) = await SeedExpiringSchemeAsync(db);
        db.PointsRules.Add(new PointsRule
        {
            CompanyId = company.Id, Name = "Birthday", TriggerType = "Birthday",
            BonusPoints = 80, IsActive = true
        });
        await db.SaveChangesAsync();

        var job = new UdoWcl.ApiService.Jobs.BirthdayPointsJob(
            db, NullLogger<UdoWcl.ApiService.Jobs.BirthdayPointsJob>.Instance, new FakeSmsSender(), CreateEngine(db));
        await job.RunAsync();

        var lot = await db.PointsExpiries.SingleAsync();
        Assert.Equal(80, lot.RemainingPoints);
        Assert.Equal(80, member.TotalUsablePoints);
        Assert.Equal(gold.Id, member.CategoryId);
    }

    [Fact]
    public async Task ManualAdjustmentAsync_PositiveAward_GetsExpiryLot()
    {
        await using var db = CreateContext();
        var (company, member, _) = await SeedExpiringSchemeAsync(db);
        var idemp = new IdempotencyService(db);
        var receipts = new ReceiptService(db, new UdoWcl.ApiService.EngineNo9.QrSelector(new NullHttpClientFactory()),
            CreateEngine(db), idemp, new SpecialOfferEngine(db, idemp));

        await receipts.ManualAdjustmentAsync(company.Id, new ManualAdjustmentRequest(member.Id, 40, "goodwill"), "op-1");

        var lot = await db.PointsExpiries.SingleAsync();
        Assert.Equal(40, lot.RemainingPoints);
    }

    private sealed class NullHttpClientFactory : System.Net.Http.IHttpClientFactory
    {
        public System.Net.Http.HttpClient CreateClient(string name) => new();
    }

    private static async Task<(Company company, Store excluded, Store other, Member member)> SeedFuelCompanyAsync(AppDbContext db)
    {
        var company = new Company { Name = "ExCo", VatNumber = "VX", Email = "ex@x", Phone = "px" };
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        var excluded = NewStore(company.Id, "Excluded");
        var other = NewStore(company.Id, "Other");
        db.Stores.AddRange(excluded, other);
        db.CompanyFuelCodes.Add(new CompanyFuelCode { CompanyId = company.Id, FuelCode = "DIESEL" });
        var member = new Member { CompanyId = company.Id, MobileNumber = "6900000077", ProfileCompleted = true };
        db.Members.Add(member);
        await db.SaveChangesAsync();
        return (company, excluded, other, member);
    }

    private static Store NewStore(int companyId, string name) => new()
    {
        CompanyId = companyId,
        BusinessName = name,
        VatNumber = name,
        ZipCode = "12345",
        Address = "Addr",
        City = "City",
        Region = "Region",
        Phone = "2100000000",
        Email = name + "@x"
    };

    private static PointsRule ZeroFuelRule(int companyId, int priority) => new()
    {
        CompanyId = companyId,
        Name = "zero diesel",
        TriggerType = "PerLitre",
        BasePointsPerUnit = 1,
        Multiplier = 0m,
        BonusPoints = 0,
        Priority = priority,
        IsActive = true,
        FuelCodes = [new PointsRuleFuelCode { FuelCode = "DIESEL" }]
    };

    private static PointsRule EarnFuelRule(int companyId, int priority) => new()
    {
        CompanyId = companyId,
        Name = "earn diesel",
        TriggerType = "PerLitre",
        BasePointsPerUnit = 2,
        Multiplier = 1m,
        Priority = priority,
        IsActive = true,
        FuelCodes = [new PointsRuleFuelCode { FuelCode = "DIESEL" }]
    };
}
