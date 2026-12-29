using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using UdoWcl.ApiService.Controllers;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.EngineNo9;
using UdoWcl.ApiService.Jobs;
using UdoWcl.ApiService.Services;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;
using UdoWcl.Models.Enums;
using UdoWcl.Tests.Fakes;

namespace UdoWcl.Tests;

public class ReceiptLineCaptureTests
{
    private static ScanLine Line(string name, decimal? gross, double quantity = 1) =>
        new(name, quantity) { Unit = "1", NetAmount = gross, VatPercent = 0m, VatAmount = 0m, GrossAmount = gross };

    // ── Names ────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("Καφές  ελληνικός ", "ΚΑΦΕΣ ΕΛΛΗΝΙΚΟΣ")]
    [InlineData("KAΦEΣ", "ΚΑΦΕΣ")]          // Latin K, A, E
    [InlineData("cafe\u0301", "CAF\u00C9")] // combining and precomposed accents
    [InlineData("MILK\u0007 1L", "milk 1l")]
    public void Normalize_TreatsVariantsOfAPrintedNameAsTheSameProduct(string a, string b) =>
        Assert.Equal(ProductNameNormalizer.Normalize(a), ProductNameNormalizer.Normalize(b));

    [Fact]
    public void Normalize_KeepsDifferentProductsApart()
    {
        Assert.NotEqual(ProductNameNormalizer.Normalize("MILK 1L"), ProductNameNormalizer.Normalize("MILK 2L"));
        Assert.Equal(string.Empty, ProductNameNormalizer.Normalize(" \t\u0001 "));
    }

    [Fact]
    public void Clean_DropsBrokenUnicodeAndLimitsTheLength()
    {
        Assert.Equal("AB", ProductNameNormalizer.Clean("A\uD83DB\0"));

        var clean = ProductNameNormalizer.Clean(new string('x', 255) + "\U0001F600");
        Assert.Equal(new string('x', 255), clean); // a surrogate pair is never cut in half
    }

    // ── Reconciliation ───────────────────────────────────────────────────────

    [Theory]
    [InlineData(10.02, "Reconciled")]
    [InlineData(10.03, "Unreconciled")]
    [InlineData(9.98, "Reconciled")]
    public void Reconcile_AllowsTwoCentsOnShortReceipts(decimal total, string expected) =>
        Assert.Equal(expected, ReceiptLineCapture.Reconcile([Line("A", 4m), Line("B", 6m)], total).ToString());

    [Fact]
    public void Reconcile_AllowsOneCentPerLine_AndNeedsEveryGrossAmount()
    {
        var five = Enumerable.Range(0, 5).Select(_ => Line("A", 1m)).ToList();

        Assert.Equal(ReceiptLinesStatus.Reconciled, ReceiptLineCapture.Reconcile(five, 5.05m));
        Assert.Equal(ReceiptLinesStatus.Unreconciled, ReceiptLineCapture.Reconcile(five, 5.06m));
        Assert.Equal(ReceiptLinesStatus.Unreconciled, ReceiptLineCapture.Reconcile([Line("A", 5m), Line("B", null)], 5m));
        Assert.Equal(ReceiptLinesStatus.None, ReceiptLineCapture.Reconcile([], 5m));
    }

    // ── Scanning ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task Scan_CaptureOff_StoresOnlyTheDocumentType()
    {
        await using var db = CreateContext();
        var seed = await SeedAsync(db, LineCaptureMode.Off);

        await ScanAsync(db, seed, "tx-1", 10m, Line("MILK", 10m));

        var receipt = await db.Receipts.Include(r => r.Lines).SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal("11.1", receipt.DocumentType);
        Assert.Null(receipt.LineCount);
        Assert.Equal(ReceiptLinesStatus.None, receipt.LinesStatus);
        Assert.Empty(receipt.Lines);
        Assert.Empty(db.CompanyProducts);
    }

    [Fact]
    public async Task Scan_WithoutDescriptions_StoresAmountsButNoNames()
    {
        await using var db = CreateContext();
        var seed = await SeedAsync(db, LineCaptureMode.WithoutDescriptions);

        await ScanAsync(db, seed, "tx-1", 10m, Line("MILK", 10m, 2.5));

        var line = await db.ReceiptLines.SingleAsync(TestContext.Current.CancellationToken);
        Assert.Null(line.ProductId);
        Assert.Equal(2.5m, line.Quantity);
        Assert.Equal(10m, line.GrossAmount);
        Assert.Empty(db.CompanyProducts);
    }

    [Fact]
    public async Task Scan_Full_ReusesAKnownProductName()
    {
        await using var db = CreateContext();
        var seed = await SeedAsync(db, LineCaptureMode.Full);

        await ScanAsync(db, seed, "tx-1", 10m, Line("Γάλα 1L", 4m), Line("ΓΑΛΑ 1L", 6m));
        await ScanAsync(db, seed, "tx-2", 7m, Line("ΓΑΛΑ  1L", 3m), Line("BREAD", 4m), Line(" ", 0m));

        Assert.Equal(["Γάλα 1L", "BREAD"],
            await db.CompanyProducts.OrderBy(p => p.Id).Select(p => p.Name).ToListAsync(TestContext.Current.CancellationToken));
        var milk = await db.CompanyProducts.OrderBy(p => p.Id).FirstAsync(TestContext.Current.CancellationToken);
        Assert.Equal(3, await db.ReceiptLines.CountAsync(l => l.ProductId == milk.Id, TestContext.Current.CancellationToken));

        var second = await db.Receipts.Include(r => r.Lines).SingleAsync(r => r.Id == "tx-2", TestContext.Current.CancellationToken);
        Assert.Equal(3, second.LineCount);
        Assert.Equal(ReceiptLinesStatus.Reconciled, second.LinesStatus);
        Assert.Null(second.Lines.Single(l => l.LineNumber == 3).ProductId);
    }

    [Fact]
    public async Task Scan_ProviderWithoutLines_RecordsZeroLines()
    {
        await using var db = CreateContext();
        var seed = await SeedAsync(db, LineCaptureMode.Full);

        await ScanAsync(db, seed, "tx-1", 10m);

        var receipt = await db.Receipts.SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, receipt.LineCount);
        Assert.Equal(ReceiptLinesStatus.None, receipt.LinesStatus);
    }

    [Fact]
    public async Task Scan_WhenNamesCannotBeSaved_StillAcceptsTheReceiptAndKeepsTheAmounts()
    {
        await using var db = CreateContext();
        var seed = await SeedAsync(db, LineCaptureMode.Full);
        await db.Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER fail_products BEFORE INSERT ON companyproducts BEGIN SELECT RAISE(ABORT, 'no'); END",
            TestContext.Current.CancellationToken);

        await ScanAsync(db, seed, "tx-1", 10m, Line("MILK", 10m));

        var line = await db.ReceiptLines.SingleAsync(TestContext.Current.CancellationToken);
        Assert.Null(line.ProductId);
        Assert.Equal(10m, line.GrossAmount);
    }

    [Fact]
    public async Task Scan_DamagedLineValues_DoNotRejectTheReceipt()
    {
        await using var db = CreateContext();
        var seed = await SeedAsync(db, LineCaptureMode.Full);

        await ScanAsync(db, seed, "tx-1", 10m,
            new ScanLine("MILK\0", double.PositiveInfinity) { Unit = new string('u', 40), GrossAmount = decimal.MaxValue, VatPercent = 900m });

        var line = await db.ReceiptLines.SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0m, line.Quantity);
        Assert.Equal(16, line.UnitCode!.Length);
        Assert.Null(line.GrossAmount);
        Assert.Null(line.VatPercent);
    }

    [Theory]
    [InlineData(LineCaptureMode.Off)]
    [InlineData(LineCaptureMode.Full)]
    public async Task Scan_CaptureNeverChangesThePoints(LineCaptureMode mode)
    {
        await using var db = CreateContext();
        var seed = await SeedAsync(db, mode);
        db.PointsRules.Add(new PointsRule
        {
            CompanyId = seed.CompanyId, Name = "Shop", TriggerType = "PerEuro",
            BasePointsPerUnit = 2, Multiplier = 1, Priority = 1, IsActive = true
        });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        await ScanAsync(db, seed, "tx-1", 10m, Line("MILK", 4m), Line("BREAD", 6m));

        Assert.Equal(20, (await db.Members.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken)).TotalUsablePoints);
    }

    // ── Deletion and retention ───────────────────────────────────────────────

    [Fact]
    public async Task DeletionPurge_DeletesOnlyThatMembersLines_AndKeepsTheReceipt()
    {
        await using var db = CreateContext();
        var seed = await SeedAsync(db, LineCaptureMode.Full);
        await ScanAsync(db, seed, "tx-1", 10m, Line("MILK", 10m));
        await AddReceiptAsync(db, seed, "tx-other", DateTime.UtcNow, "6900000002");
        await db.Members.Where(m => m.MobileNumber == Mobile).ExecuteUpdateAsync(s => s
            .SetProperty(m => m.IsPendingDeletion, true)
            .SetProperty(m => m.DeletionScheduledFor, DateTime.UtcNow.AddDays(-1)), TestContext.Current.CancellationToken);
        db.ChangeTracker.Clear();

        await new DeletionPurgeJob(db, NullLogger<DeletionPurgeJob>.Instance).RunAsync();

        Assert.Equal("tx-other", (await db.ReceiptLines.SingleAsync(TestContext.Current.CancellationToken)).ReceiptId);
        Assert.Equal(1, (await db.Receipts.AsNoTracking().SingleAsync(r => r.Id == "tx-1", TestContext.Current.CancellationToken)).LineCount);
    }

    [Fact]
    public async Task Retention_DeletesOldLinesEvenWhenCaptureIsOff_AndOnlyForThatCompany()
    {
        await using var db = CreateContext();
        var seed = await SeedAsync(db, LineCaptureMode.Off, retentionMonths: 6);
        var other = await SeedAsync(db, LineCaptureMode.Full, retentionMonths: 24, suffix: "B");
        await AddReceiptAsync(db, seed, "old", DateTime.UtcNow.AddMonths(-7), "6900000002");
        await AddReceiptAsync(db, seed, "recent", DateTime.UtcNow.AddMonths(-5), "6900000003");
        await AddReceiptAsync(db, other, "other-old", DateTime.UtcNow.AddMonths(-7), "6900000004");

        await new ReceiptLineRetentionJob(db, NullLogger<ReceiptLineRetentionJob>.Instance).RunAsync();

        Assert.Equal(["other-old", "recent"],
            await db.ReceiptLines.Select(l => l.ReceiptId).OrderBy(id => id).ToListAsync(TestContext.Current.CancellationToken));
        Assert.Equal(3, await db.Receipts.CountAsync(TestContext.Current.CancellationToken));
    }

    // ── Reward scheme settings ───────────────────────────────────────────────

    [Fact]
    public async Task RewardScheme_NeedsARetentionPeriodBeforeCaptureCanStart()
    {
        await using var db = CreateContext();
        var seed = await SeedAsync(db, LineCaptureMode.Off, retentionMonths: null);
        var controller = new RewardSchemeController(db);

        Assert.Equal("LineRetentionRequired", ErrorOf(await controller.Upsert(seed.CompanyId, Scheme("Full", null))));
        Assert.Equal("InvalidLineRetention", ErrorOf(await controller.Upsert(seed.CompanyId, Scheme("Full", 0))));
        Assert.Equal("InvalidLineRetention", ErrorOf(await controller.Upsert(seed.CompanyId, Scheme("Full", 61))));
        Assert.Equal("InvalidLineCaptureMode", ErrorOf(await controller.Upsert(seed.CompanyId, Scheme("7", 12))));

        Assert.IsType<OkObjectResult>((await controller.Upsert(seed.CompanyId, Scheme("Full", 12))).Result);
    }

    [Fact]
    public async Task RewardScheme_MissingValuesLeaveTheCaptureSettingsUnchanged()
    {
        await using var db = CreateContext();
        var seed = await SeedAsync(db, LineCaptureMode.Full, retentionMonths: 12);

        await new RewardSchemeController(db).Upsert(seed.CompanyId, Scheme(null, null));

        var scheme = await db.RewardSchemes.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal(LineCaptureMode.Full, scheme.LineCaptureMode);
        Assert.Equal(12, scheme.ReceiptLineRetentionMonths);
    }

    // ── Reading lines and products ───────────────────────────────────────────

    [Fact]
    public async Task GetLines_ReturnsNames_ButNotToAnotherCompany()
    {
        await using var db = CreateContext();
        var seed = await SeedAsync(db, LineCaptureMode.Full);
        var other = await SeedAsync(db, LineCaptureMode.Full, suffix: "B");
        await ScanAsync(db, seed, "tx-1", 10m, Line("MILK", 4m), Line(" ", 6m));
        var service = new ReceiptLineService(db);

        var result = await service.GetLinesAsync(seed.CompanyId, "tx-1", TestContext.Current.CancellationToken);

        Assert.Equal("Reconciled", result!.LinesStatus);
        Assert.Equal(["MILK", null], result.Lines.Select(l => l.ProductName));
        Assert.Null(await service.GetLinesAsync(other.CompanyId, "tx-1", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Coverage_CountsOnlyReceiptsScannedWhileCaptureWasOn()
    {
        await using var db = CreateContext();
        var seed = await SeedAsync(db, LineCaptureMode.Off);
        await ScanAsync(db, seed, "tx-off", 10m, Line("MILK", 10m));
        await db.RewardSchemes.ExecuteUpdateAsync(
            s => s.SetProperty(r => r.LineCaptureMode, LineCaptureMode.Full), TestContext.Current.CancellationToken);
        await ScanAsync(db, seed, "tx-1", 10m, Line("MILK", 10m));
        await ScanAsync(db, seed, "tx-2", 10m, Line("MILK", 3m));
        await ScanAsync(db, seed, "tx-3", 10m);

        var coverage = Assert.Single(await new ReceiptLineService(db).GetCoverageAsync(seed.CompanyId, 30, TestContext.Current.CancellationToken));

        Assert.Equal(new LineCoverageDto("s1ecos", 3, 2, 1), coverage);
    }

    [Fact]
    public async Task RemovedProductName_StaysRemoved_AndTheAuditRowDoesNotRepeatIt()
    {
        await using var db = CreateContext();
        var seed = await SeedAsync(db, LineCaptureMode.Full);
        await ScanAsync(db, seed, "tx-1", 10m, Line("SECRET ITEM", 10m));
        var service = new ReceiptLineService(db);
        var product = Assert.Single((await service.GetProductsAsync(seed.CompanyId, "secret", 1, 50, TestContext.Current.CancellationToken)).Items);
        Assert.Equal(1, product.LineCount);

        Assert.False(await service.RemoveProductNameAsync(seed.CompanyId + 1, product.Id, "op-1", null, TestContext.Current.CancellationToken));
        Assert.True(await service.RemoveProductNameAsync(seed.CompanyId, product.Id, "op-1", null, TestContext.Current.CancellationToken));
        await ScanAsync(db, seed, "tx-2", 10m, Line("Secret item", 10m));

        Assert.Empty((await service.GetProductsAsync(seed.CompanyId, null, 1, 50, TestContext.Current.CancellationToken)).Items);
        Assert.Null((await db.CompanyProducts.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken)).Name);
        var audit = await db.AuditLogs.SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal(product.Id.ToString(), audit.EntityId);
        Assert.Equal("op-1", audit.UserId);
        Assert.Null(audit.OldValues);
        Assert.Null(audit.NewValues);
    }

    [Theory]
    [InlineData("Operator", 1, false)]
    [InlineData("Operator", 2, true)]
    [InlineData("PlatformAdmin", null, true)]
    public async Task Controller_OperatorsSeeOnlyTheirOwnCompany(string role, int? claim, bool allowed)
    {
        await using var db = CreateContext();
        var claims = new List<Claim> { new(ClaimTypes.Role, role) };
        if (claim is not null) claims.Add(new Claim("companyId", claim.Value.ToString()));
        var controller = new ReceiptLinesController(new ReceiptLineService(db))
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth")) }
            }
        };

        var products = await controller.GetProducts(2, ct: TestContext.Current.CancellationToken);
        var coverage = await controller.GetCoverage(2, ct: TestContext.Current.CancellationToken);
        var lines = await controller.GetLines(2, "x", TestContext.Current.CancellationToken);
        var removed = await controller.RemoveProductName(2, 1, TestContext.Current.CancellationToken);

        Assert.Equal(!allowed, products.Result is ForbidResult);
        Assert.Equal(!allowed, coverage.Result is ForbidResult);
        Assert.Equal(!allowed, lines.Result is ForbidResult);
        Assert.Equal(!allowed, removed.Result is ForbidResult);
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private const string Mobile = "6900000001";

    private sealed record Seed(int CompanyId, int StoreId, string Serial, string StoreVat);

    private static async Task<Seed> SeedAsync(
        AppDbContext db, LineCaptureMode mode, int? retentionMonths = 12, string suffix = "A")
    {
        var company = new Company { Name = "C" + suffix, VatNumber = "V" + suffix, Email = "e@x", Phone = "p" };
        db.Companies.Add(company);
        await db.SaveChangesAsync();
        db.RewardSchemes.Add(new RewardScheme
        {
            CompanyId = company.Id, IsActive = true, LineCaptureMode = mode, ReceiptLineRetentionMonths = retentionMonths
        });
        var store = new Store
        {
            CompanyId = company.Id, BusinessName = "Store", VatNumber = "999000001", ZipCode = "10000",
            Address = "Addr", City = "Athens", Region = "Attica", Phone = "2100000000", Email = "s@x.test"
        };
        db.Stores.Add(store);
        if (suffix == "A")
            db.Members.Add(new Member { CompanyId = company.Id, MobileNumber = Mobile, ProfileCompleted = true });
        await db.SaveChangesAsync();
        db.TaxMachines.Add(new TaxMachine { SerialNumber = "TM-" + suffix, StoreId = store.Id });
        await db.SaveChangesAsync();
        return new Seed(company.Id, store.Id, "TM-" + suffix, store.VatNumber);
    }

    private static async Task ScanAsync(AppDbContext db, Seed seed, string id, decimal total, params ScanLine[] lines)
    {
        var scan = new ScanResult
        {
            Provider = "s1ecos", IsProviderSupported = true, TransactionId = id, SerialNumber = seed.Serial,
            VatNumber = seed.StoreVat, TotalValue = total, ReceiptDateTime = DateTime.UtcNow,
            QrUrl = "https://example.test/" + id, Lines = lines, DocumentType = "11.1"
        };
        var idempotency = new IdempotencyService(db);
        var service = new ReceiptService(db, new FixedQrSelector(scan),
            new PointsEngine(db, NullLogger<PointsEngine>.Instance, new FakeSmsSender(), idempotency, new FakeAuthService()),
            idempotency, new SpecialOfferEngine(db, idempotency));

        var (success, error, _) = await service.ScanAsync(
            seed.CompanyId, new ScanReceiptRequest(scan.QrUrl, Mobile, ScanSource.WebOperator, "key-" + id), "Operator");

        Assert.True(success, error);
    }

    private static async Task AddReceiptAsync(AppDbContext db, Seed seed, string id, DateTime date, string mobile)
    {
        var member = new Member { CompanyId = seed.CompanyId, MobileNumber = mobile, ProfileCompleted = true };
        db.Members.Add(member);
        await db.SaveChangesAsync();
        db.Receipts.Add(new Receipt
        {
            Id = id, MemberId = member.Id, StoreId = seed.StoreId, TaxMachineSerial = seed.Serial, TotalValue = 5m,
            ReceiptDateTime = date, CreatedAt = date, LineCount = 1, LinesStatus = ReceiptLinesStatus.Reconciled,
            Lines = [new ReceiptLine { LineNumber = 1, Quantity = 1m, GrossAmount = 5m }]
        });
        await db.SaveChangesAsync();
    }

    private static SaveRewardSchemeRequest Scheme(string? mode, int? months) =>
        new(PointsCurrencyName: "Points", IsActive: true, DefaultPointsPerEuro: 1m, DefaultPointsPerLitre: 1m,
            MinReceiptValueEuro: 0m, MaxReceiptsPerDay: null, MinPointsToRedeem: 100, RedeemStepPoints: 50,
            ExpiryPolicy: "None", ExpiryMonths: null, AutoUpgradeTier: true, AutoDowngradeTier: false,
            PointsRoundingMode: "Down", LineCaptureMode: mode, ReceiptLineRetentionMonths: months);

    private static string? ErrorOf(ActionResult<UdoWcl.ApiService.Common.ApiResponse<RewardSchemeDto>> result) =>
        Assert.IsType<UdoWcl.ApiService.Common.ApiResponse<RewardSchemeDto>>(
            Assert.IsType<BadRequestObjectResult>(result.Result).Value).ErrorMessage;

    // Raw SQL and ExecuteDelete are not supported by the InMemory provider.
    private static AppDbContext CreateContext()
    {
        var connection = new Microsoft.Data.Sqlite.SqliteConnection("DataSource=:memory:");
        connection.Open();
        var db = new SqliteAppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options, connection);
        db.Database.EnsureCreated();
        return db;
    }

    private sealed class SqliteAppDbContext(DbContextOptions<AppDbContext> options, Microsoft.Data.Sqlite.SqliteConnection connection)
        : AppDbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);
            builder.Entity<Member>().Property(m => m.Version)
                .HasColumnName("Version").HasColumnType("INTEGER").ValueGeneratedNever().IsConcurrencyToken(false);
            builder.Entity<SpecialOffer>().Property(o => o.Version)
                .HasColumnName("Version").HasColumnType("INTEGER").ValueGeneratedNever().IsConcurrencyToken(false);
            builder.Entity<SpecialOfferStore>().Property(s => s.Version)
                .HasColumnName("Version").HasColumnType("INTEGER").ValueGeneratedNever().IsConcurrencyToken(false);
            builder.Entity<SpecialOfferCoupon>().Property(c => c.Version)
                .HasColumnName("Version").HasColumnType("INTEGER").ValueGeneratedNever().IsConcurrencyToken(false);
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            await connection.DisposeAsync();
        }
    }

    private sealed class FixedQrSelector(ScanResult result) : QrSelector(new NullHttpClientFactory())
    {
        public override Task<ScanResult> SelectAsync(string qrUrl, CancellationToken ct = default) => Task.FromResult(result);
    }

    private sealed class NullHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }
}
