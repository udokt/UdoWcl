using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.EngineNo9;
using UdoWcl.ApiService.Services;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;
using UdoWcl.Models.Enums;
using UdoWcl.Tests.Fakes;
using Xunit;

namespace UdoWcl.Tests;

public class ReceiptServiceTests
{
    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new AppDbContext(options);
    }

    private static ReceiptService CreateService(AppDbContext db, QrSelector? qr = null) =>
        new(db, qr ?? new QrSelector(new NullHttpClientFactory()), new PointsEngine(db, NullLogger<PointsEngine>.Instance, new FakeSmsSender(), new IdempotencyService(db), new FakeAuthService()), new IdempotencyService(db), new SpecialOfferEngine(db, new IdempotencyService(db)));

    private static async Task<(Company company, Member member)> SeedAsync(AppDbContext db, int startingPoints = 100)
    {
        var company = new Company { Name = "C", VatNumber = "V", Email = "e@x", Phone = "p" };
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        db.RewardSchemes.Add(new RewardScheme { CompanyId = company.Id, IsActive = true });

        var member = new Member
        {
            CompanyId = company.Id,
            MobileNumber = "6911111111",
            ProfileCompleted = true,
            TotalUsablePoints = startingPoints,
            LifeTimePoints = startingPoints
        };
        db.Members.Add(member);
        await db.SaveChangesAsync();
        return (company, member);
    }

    [Fact]
    public async Task ManualAdjustmentAsync_AddsPoints_AndCreatesTransaction()
    {
        await using var db = CreateContext();
        var (company, member) = await SeedAsync(db);
        var service = CreateService(db);

        var request = new ManualAdjustmentRequest(member.Id, 25, "bonus");
        await service.ManualAdjustmentAsync(company.Id, request, "operator-1");

        var updated = await db.Members.FindAsync(member.Id);
        Assert.Equal(125, updated!.TotalUsablePoints);

        var txn = await db.MemberTransactions.SingleAsync(t => t.MemberId == member.Id);
        Assert.Equal("ManualAdjustment", txn.TransactionKind);
        Assert.Equal(25, txn.Points);
        Assert.Equal("bonus", txn.Notes);
        Assert.Equal("operator-1", txn.CreatedByUserId);
    }

    [Fact]
    public async Task ManualAdjustmentAsync_DeductsPoints()
    {
        await using var db = CreateContext();
        var (company, member) = await SeedAsync(db);
        var service = CreateService(db);

        await service.ManualAdjustmentAsync(company.Id, new ManualAdjustmentRequest(member.Id, -30, "correction"), "operator-1");

        var updated = await db.Members.FindAsync(member.Id);
        Assert.Equal(70, updated!.TotalUsablePoints);
    }

    [Fact]
    public async Task ManualAdjustmentAsync_Throws_WhenPointsZero()
    {
        await using var db = CreateContext();
        var (company, member) = await SeedAsync(db);
        var service = CreateService(db);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ManualAdjustmentAsync(company.Id, new ManualAdjustmentRequest(member.Id, 0, "n"), "op"));
    }

    [Fact]
    public async Task ManualAdjustmentAsync_Throws_WhenResultingBalanceNegative()
    {
        await using var db = CreateContext();
        var (company, member) = await SeedAsync(db, startingPoints: 10);
        var service = CreateService(db);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ManualAdjustmentAsync(company.Id, new ManualAdjustmentRequest(member.Id, -50, "n"), "op"));
    }

    [Fact]
    public async Task ManualAdjustmentAsync_Throws_WhenMemberBelongsToDifferentCompany()
    {
        await using var db = CreateContext();
        var (_, member) = await SeedAsync(db);
        var otherCompany = new Company { Name = "C2", VatNumber = "V2", Email = "e2@x", Phone = "p2" };
        db.Companies.Add(otherCompany);
        await db.SaveChangesAsync();
        var service = CreateService(db);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ManualAdjustmentAsync(otherCompany.Id, new ManualAdjustmentRequest(member.Id, 10, "n"), "op"));
    }

    [Fact]
    public async Task GetBalanceAsync_ReturnsCurrentPoints()
    {
        await using var db = CreateContext();
        var (_, member) = await SeedAsync(db, startingPoints: 42);
        var service = CreateService(db);

        var balance = await service.GetBalanceAsync(member.CompanyId, member.Id);

        Assert.Equal(42, balance);
    }

    [Fact]
    public async Task GetTransactionsAsync_ReturnsPagedResultsNewestFirst()
    {
        await using var db = CreateContext();
        var (company, member) = await SeedAsync(db);
        var service = CreateService(db);

        await service.ManualAdjustmentAsync(company.Id, new ManualAdjustmentRequest(member.Id, 5, "first"), "op");
        await service.ManualAdjustmentAsync(company.Id, new ManualAdjustmentRequest(member.Id, 7, "second"), "op");

        var result = await service.GetTransactionsAsync(member.Id, company.Id, page: 1, pageSize: 10);

        Assert.Equal(2, result.TotalCount);
        Assert.Equal("second", result.Items[0].Notes);
        Assert.Equal("first", result.Items[1].Notes);
    }

    [Fact]
    public async Task GetTransactionsAsync_FiltersByKind()
    {
        await using var db = CreateContext();
        var (company, member) = await SeedAsync(db);
        var service = CreateService(db);

        await service.ManualAdjustmentAsync(company.Id, new ManualAdjustmentRequest(member.Id, 5, "adj"), "op");
        db.MemberTransactions.Add(new MemberTransaction
        {
            MemberId = member.Id, TransactionKind = "WelcomeBonus", Points = 10, CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        var result = await service.GetTransactionsAsync(member.Id, company.Id, page: 1, pageSize: 10, kind: "WelcomeBonus");

        Assert.Equal(1, result.TotalCount);
        Assert.Equal("WelcomeBonus", result.Items[0].TransactionKind);
    }

    [Fact]
    public async Task GetTransactionsAsync_FiltersBySearchInNotes_CaseInsensitive()
    {
        await using var db = CreateContext();
        var (company, member) = await SeedAsync(db);
        var service = CreateService(db);

        await service.ManualAdjustmentAsync(company.Id, new ManualAdjustmentRequest(member.Id, 5, "Birthday Gift"), "op");
        await service.ManualAdjustmentAsync(company.Id, new ManualAdjustmentRequest(member.Id, 7, "correction"), "op");

        var result = await service.GetTransactionsAsync(member.Id, company.Id, page: 1, pageSize: 10, search: "birthday");

        Assert.Equal(1, result.TotalCount);
        Assert.Equal("Birthday Gift", result.Items[0].Notes);
    }

    [Fact]
    public async Task GetTransactionsAsync_NoFilters_BaselineUnchanged()
    {
        await using var db = CreateContext();
        var (company, member) = await SeedAsync(db);
        var service = CreateService(db);

        for (var i = 1; i <= 3; i++)
            await service.ManualAdjustmentAsync(company.Id, new ManualAdjustmentRequest(member.Id, i, $"note{i}"), "op");

        var result = await service.GetTransactionsAsync(member.Id, company.Id, page: 1, pageSize: 2);

        Assert.Equal(3, result.TotalCount);
        Assert.Equal(2, result.Items.Count);
        Assert.Equal(1, result.Page);
        Assert.Equal(2, result.PageSize);
        Assert.Equal("note3", result.Items[0].Notes);
    }

    [Fact]
    public async Task ExportTransactionsAsync_ReturnsAllFilteredRows_NewestFirst()
    {
        await using var db = CreateContext();
        var (company, member) = await SeedAsync(db);
        var service = CreateService(db);

        for (var i = 1; i <= 5; i++)
            await service.ManualAdjustmentAsync(company.Id, new ManualAdjustmentRequest(member.Id, i, $"note{i}"), "op");

        var all = await service.ExportTransactionsAsync(member.Id, company.Id);
        Assert.Equal(5, all.Count);

        var filtered = await service.ExportTransactionsAsync(member.Id, company.Id, search: "note3");
        Assert.Single(filtered);
        Assert.Equal("note3", filtered[0].Notes);
    }

    [Fact]
    public async Task GetByMemberAsync_ReturnsEmptyList_WhenNoReceipts()
    {
        await using var db = CreateContext();
        var (_, member) = await SeedAsync(db);
        var service = CreateService(db);

        var receipts = await service.GetByMemberAsync(member.CompanyId, member.Id);

        Assert.Empty(receipts);
    }

    [Fact]
    public async Task ScanAsync_LogsRejectedReceiptScanAttempt_WhenProviderIsUnsupported()
    {
        await using var db = CreateContext();
        var (company, member) = await SeedAsync(db);
        var service = CreateService(db);

        var request = new ScanReceiptRequest("not-a-valid-qr-url", member.MobileNumber, ScanSource.WebOperator, Guid.NewGuid().ToString());

        var (success, error, receipt) = await service.ScanAsync(company.Id, request, "Operator");

        Assert.False(success);
        Assert.Equal("ProviderNotSupported", error);
        Assert.Null(receipt);

        var attempt = await db.ReceiptScanAttempts.AsNoTracking().SingleAsync(a => a.CompanyId == company.Id);
        Assert.Equal(ScanAttemptOutcome.Rejected, attempt.Outcome);
        Assert.Equal("ProviderNotSupported", attempt.ReasonCode);
        Assert.Null(attempt.MemberId);
        Assert.Equal(request.QrUrl, attempt.RawQrPayload);
        Assert.Equal(member.MobileNumber, attempt.RawMemberIdentifier);
    }

    [Fact]
    public async Task ScanAsync_RejectsBannedCustomerVat_OnlyAtThatStore()
    {
        await using var db = CreateContext();
        var (company, member, storeA, storeB) = await SeedTwoStoresAsync(db);
        db.BannedVats.Add(new BannedVat
        {
            CompanyId = company.Id,
            StoreId = storeA.Id,
            VatNumber = "099000002"
        });
        await db.SaveChangesAsync();

        var banned = await ScanAtAsync(db, company.Id, member.MobileNumber, storeA, "099000002", "tx-banned");
        Assert.False(banned.success);
        Assert.Equal("BannedVat", banned.error);
        Assert.Empty(db.Receipts);

        var allowed = await ScanAtAsync(db, company.Id, member.MobileNumber, storeB, "099000002", "tx-allowed");
        Assert.True(allowed.success);
        Assert.Null(allowed.error);
        Assert.Equal(storeB.Id, (await db.Receipts.SingleAsync()).StoreId);
    }

    [Fact]
    public async Task ScanAsync_AllowsReceipt_WhenCustomerVatIsMissing()
    {
        await using var db = CreateContext();
        var (company, member, storeA, _) = await SeedTwoStoresAsync(db);
        db.BannedVats.Add(new BannedVat
        {
            CompanyId = company.Id,
            StoreId = storeA.Id,
            VatNumber = "099000002"
        });
        await db.SaveChangesAsync();

        var result = await ScanAtAsync(db, company.Id, member.MobileNumber, storeA, memberVat: null, "tx-retail");

        Assert.True(result.success);
        Assert.Null(result.error);
    }

    [Fact]
    public async Task ScanAsync_AadeUnreachable_ReturnsAadeUnavailable_AndLogsAttempt()
    {
        await using var db = CreateContext();
        var (company, member) = await SeedAsync(db);
        const string qrUrl = "https://www1.aade.gr/tameiakes/myweb/q1.php?SIG=x";
        var service = CreateService(db, new ThrowingQrSelector(
            new ReceiptProviderUnavailableException(new Uri(qrUrl), new HttpRequestException("connect failed"))));

        var result = await service.ScanAsync(company.Id,
            new ScanReceiptRequest(qrUrl, member.MobileNumber, ScanSource.WebOperator, "key-aade-down"));

        Assert.False(result.success);
        Assert.Equal("AadeUnavailable", result.error);
        var attempt = await db.ReceiptScanAttempts.SingleAsync();
        Assert.Equal("AadeUnavailable", attempt.ReasonCode);
        Assert.Equal(ScanAttemptOutcome.Rejected, attempt.Outcome);
        Assert.Empty(db.Receipts);
    }

    [Fact]
    public async Task ScanAsync_NonAadeProviderUnreachable_StillReturnsQrParseError()
    {
        await using var db = CreateContext();
        var (company, member) = await SeedAsync(db);
        const string qrUrl = "https://einvoice.s1ecos.gr/v/abc";
        var service = CreateService(db, new ThrowingQrSelector(
            new ReceiptProviderUnavailableException(new Uri(qrUrl), new HttpRequestException("connect failed"))));

        var result = await service.ScanAsync(company.Id,
            new ScanReceiptRequest(qrUrl, member.MobileNumber, ScanSource.WebOperator, "key-s1-down"));

        Assert.False(result.success);
        Assert.Equal("QrParseError", result.error);
    }

    [Fact]
    public async Task ScanAsync_UnexpectedSelectorFailure_ReturnsQrParseError()
    {
        await using var db = CreateContext();
        var (company, member) = await SeedAsync(db);
        var service = CreateService(db, new ThrowingQrSelector(new InvalidOperationException("boom")));

        var result = await service.ScanAsync(company.Id,
            new ScanReceiptRequest("https://www1.aade.gr/q", member.MobileNumber, ScanSource.WebOperator, "key-boom"));

        Assert.False(result.success);
        Assert.Equal("QrParseError", result.error);
    }

    [Fact]
    public async Task ScanAsync_ShopItemBeforeFuel_EarnsPerLitreOnFuelOnly_AndStoresFuelLitres()
    {
        await using var db = CreateContext();
        var (company, member, storeA, _) = await SeedTwoStoresAsync(db);
        SeedFuelProgramme(db, company.Id, withRegistry: true);
        await db.SaveChangesAsync();

        var result = await ScanLinesAsync(db, company.Id, member.MobileNumber, storeA, "s1ecos",
            new ScanLine("COFFEE", 2), new ScanLine("DIESEL", 30));

        Assert.True(result.success, result.error);
        var receipt = await db.Receipts.SingleAsync();
        Assert.Equal("DIESEL", receipt.FuelCode);
        Assert.Equal(30, receipt.Litres);
        Assert.Equal(30, receipt.PointsAwarded);
        Assert.Equal(30, (await db.MemberTransactions.SingleAsync()).Points);
    }

    [Fact]
    public async Task ScanAsync_ShopOnlyReceipt_EarnsPerEuro_AndDoesNotTriggerLitreOffers()
    {
        await using var db = CreateContext();
        var (company, member, storeA, _) = await SeedTwoStoresAsync(db);
        SeedFuelProgramme(db, company.Id, withRegistry: true);
        AddLitreOffer(db, company.Id, storeA.Id, minLitres: 25);
        await db.SaveChangesAsync();

        var result = await ScanLinesAsync(db, company.Id, member.MobileNumber, storeA, "s1ecos", new ScanLine("BOTTLED WATER", 40));

        Assert.True(result.success, result.error);
        var receipt = await db.Receipts.SingleAsync();
        Assert.Equal(0, receipt.Litres);
        Assert.Equal(80, receipt.PointsAwarded); // 40 EUR x 2
        Assert.Empty(db.SpecialOfferCoupons);
    }

    [Fact]
    public async Task ScanAsync_FuelReceipt_StillTriggersLitreOffers()
    {
        await using var db = CreateContext();
        var (company, member, storeA, _) = await SeedTwoStoresAsync(db);
        SeedFuelProgramme(db, company.Id, withRegistry: true);
        AddLitreOffer(db, company.Id, storeA.Id, minLitres: 25);
        await db.SaveChangesAsync();

        await ScanLinesAsync(db, company.Id, member.MobileNumber, storeA, "epsilonnet", new ScanLine("DIESEL", 30));

        Assert.Single(db.SpecialOfferCoupons);
    }

    [Fact]
    public async Task ScanAsync_NoFuelRegistry_KeepsParserValues()
    {
        await using var db = CreateContext();
        var (company, member, storeA, _) = await SeedTwoStoresAsync(db);
        SeedFuelProgramme(db, company.Id, withRegistry: false);
        await db.SaveChangesAsync();

        await ScanLinesAsync(db, company.Id, member.MobileNumber, storeA, "s1ecos",
            new ScanLine("DIESEL", 30), new ScanLine("DIESEL", 5));

        var receipt = await db.Receipts.SingleAsync();
        Assert.Equal(35, receipt.Litres);
        Assert.Equal(35, receipt.PointsAwarded);
    }

    [Theory]
    [InlineData("COFFEE", null)]
    [InlineData("UNLEADED 95", "MixedFuelCodes")]
    public async Task ScanAsync_Eskap_RejectsTwoFuels_ButAcceptsFuelWithShopItems(string secondLine, string? expectedError)
    {
        await using var db = CreateContext();
        var (company, member, storeA, _) = await SeedTwoStoresAsync(db);
        SeedFuelProgramme(db, company.Id, withRegistry: true);
        await db.SaveChangesAsync();

        var result = await ScanLinesAsync(db, company.Id, member.MobileNumber, storeA, "eskap",
            new ScanLine("DIESEL", 30), new ScanLine(secondLine, 2));

        Assert.Equal(expectedError, result.error);
        Assert.Equal(expectedError ?? "Accepted", (await db.ReceiptScanAttempts.SingleAsync()).ReasonCode);
        Assert.Equal(expectedError is null ? 1 : 0, await db.Receipts.CountAsync());
    }

    /// <summary>1 point per litre (higher priority) and 2 points per euro.</summary>
    private static void SeedFuelProgramme(AppDbContext db, int companyId, bool withRegistry)
    {
        db.PointsRules.AddRange(
            new PointsRule { CompanyId = companyId, Name = "Fuel", TriggerType = "PerLitre", BasePointsPerUnit = 1, Multiplier = 1, Priority = 10, IsActive = true },
            new PointsRule { CompanyId = companyId, Name = "Shop", TriggerType = "PerEuro", BasePointsPerUnit = 2, Multiplier = 1, Priority = 1, IsActive = true });
        if (withRegistry)
            db.CompanyFuelCodes.AddRange(
                new CompanyFuelCode { CompanyId = companyId, FuelCode = "DIESEL" },
                new CompanyFuelCode { CompanyId = companyId, FuelCode = "UNLEADED 95" });
    }

    private static void AddLitreOffer(AppDbContext db, int companyId, int storeId, decimal minLitres) =>
        db.SpecialOffers.Add(new SpecialOffer
        {
            CompanyId = companyId, Name = "Offer", ProductName = "Gift", TriggerType = "MinLitres",
            TriggerThreshold = minLitres, IsActive = true,
            Stores = [new SpecialOfferStore { StoreId = storeId, IsActive = true, Allocation = 100 }]
        });

    private static Task<(bool success, string? error, ReceiptDto? receipt)> ScanLinesAsync(
        AppDbContext db, int companyId, string mobile, Store store, string provider, params ScanLine[] lines)
    {
        var scan = new ScanResult
        {
            Provider = provider, IsProviderSupported = true, TransactionId = "tx-lines", SerialNumber = "TM-A",
            VatNumber = store.VatNumber, TotalValue = 40m, ReceiptDateTime = DateTime.UtcNow,
            QrUrl = "https://example.test/tx-lines", Lines = lines,
            FuelCode = lines[0].Description, Litres = lines.Sum(l => l.Quantity)
        };
        return CreateService(db, new FixedQrSelector(scan)).ScanAsync(
            companyId, new ScanReceiptRequest(scan.QrUrl, mobile, ScanSource.WebOperator, "key-lines"), "Operator");
    }

    private static async Task<(Company company, Member member, Store storeA, Store storeB)> SeedTwoStoresAsync(AppDbContext db)
    {
        var (company, member) = await SeedAsync(db);
        var storeA = StoreFor(company.Id, "Store A", "111111111");
        var storeB = StoreFor(company.Id, "Store B", "222222222");
        db.Stores.AddRange(storeA, storeB);
        await db.SaveChangesAsync();
        db.TaxMachines.AddRange(
            new TaxMachine { SerialNumber = "TM-A", StoreId = storeA.Id },
            new TaxMachine { SerialNumber = "TM-B", StoreId = storeB.Id });
        await db.SaveChangesAsync();
        return (company, member, storeA, storeB);
    }

    private static Store StoreFor(int companyId, string name, string vat) => new()
    {
        CompanyId = companyId,
        BusinessName = name,
        VatNumber = vat,
        ZipCode = "10000",
        Address = "Addr",
        City = "Athens",
        Region = "Attica",
        Phone = "2100000000",
        Email = "s@x.test"
    };

    private static Task<(bool success, string? error, ReceiptDto? receipt)> ScanAtAsync(
        AppDbContext db, int companyId, string mobile, Store store, string? memberVat, string transactionId)
    {
        var scan = new ScanResult
        {
            Provider = "s1ecos",
            IsProviderSupported = true,
            TransactionId = transactionId,
            SerialNumber = store.BusinessName == "Store A" ? "TM-A" : "TM-B",
            VatNumber = store.VatNumber,
            MemberVatNumber = memberVat,
            TotalValue = 40m,
            ReceiptDateTime = DateTime.UtcNow,
            QrUrl = "https://example.test/" + transactionId
        };
        var service = CreateService(db, new FixedQrSelector(scan));
        return service.ScanAsync(
            companyId,
            new ScanReceiptRequest(scan.QrUrl, mobile, ScanSource.WebOperator, transactionId),
            "Operator");
    }

    private sealed class FixedQrSelector : QrSelector
    {
        private readonly ScanResult _result;
        public FixedQrSelector(ScanResult result) : base(new NullHttpClientFactory()) => _result = result;
        public override Task<ScanResult> SelectAsync(string qrUrl, CancellationToken ct = default)
            => Task.FromResult(_result);
    }

    private sealed class ThrowingQrSelector(Exception exception) : QrSelector(new NullHttpClientFactory())
    {
        public override Task<ScanResult> SelectAsync(string qrUrl, CancellationToken ct = default)
            => Task.FromException<ScanResult>(exception);
    }

    private sealed class NullHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }
}
