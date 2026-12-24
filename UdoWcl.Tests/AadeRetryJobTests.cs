using System;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.EngineNo9;
using UdoWcl.ApiService.Jobs;
using UdoWcl.ApiService.Services;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;
using UdoWcl.Models.Enums;
using UdoWcl.Tests.Fakes;
using Xunit;

namespace UdoWcl.Tests;

/// <summary>
/// A receipt queued because AADE did not have it yet must face the same earning gates as a
/// live scan when the retry job finally creates it.
/// </summary>
public partial class AadeRetryJobTests
{
    private const string Serial = "TM-AADE";
    private const string QrUrl = "https://mydata.aade.gr/receipt/123";

    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new AppDbContext(options);
    }

    private static AadeRetryJob CreateJob(AppDbContext db, DateTime receiptLocal) =>
        CreateJob(db, new StubHttpClientFactory(AadeHtml(receiptLocal)));

    private static AadeRetryJob CreateJob(AppDbContext db, IHttpClientFactory httpClientFactory) =>
        new(db,
            new PointsEngine(db, NullLogger<PointsEngine>.Instance, new FakeSmsSender(), new IdempotencyService(db), new FakeAuthService()),
            new SpecialOfferEngine(db, new IdempotencyService(db)),
            httpClientFactory,
            NullLogger<AadeRetryJob>.Instance);

    private static ReceiptService CreateReceiptService(AppDbContext db, IHttpClientFactory httpClientFactory) =>
        new(db, new QrSelector(httpClientFactory),
            new PointsEngine(db, NullLogger<PointsEngine>.Instance, new FakeSmsSender(), new IdempotencyService(db), new FakeAuthService()),
            new IdempotencyService(db),
            new SpecialOfferEngine(db, new IdempotencyService(db)));

    private static async Task<(Company company, Store store, Member member)> SeedAsync(
        AppDbContext db, Action<RewardScheme> configure, DateTime queuedAtUtc, bool queuePending = true)
    {
        var company = new Company { Name = "C", VatNumber = "V", Email = "e@x", Phone = "p" };
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        var scheme = new RewardScheme { CompanyId = company.Id, IsActive = true };
        configure(scheme);
        db.RewardSchemes.Add(scheme);

        var store = new Store
        {
            CompanyId = company.Id, BusinessName = "S", VatNumber = "111111111", ZipCode = "10000",
            Address = "A", City = "Athens", Region = "Attica", Phone = "2100000000", Email = "s@x.test"
        };
        db.Stores.Add(store);
        var member = new Member
        {
            CompanyId = company.Id, MobileNumber = "6911111111", ProfileCompleted = true,
            RegDate = DateTime.UtcNow.AddYears(-1)
        };
        db.Members.Add(member);
        await db.SaveChangesAsync();

        db.TaxMachines.Add(new TaxMachine { SerialNumber = Serial, StoreId = store.Id });
        if (queuePending)
        {
            db.PendingReceipts.Add(new PendingReceipt
            {
                QrUrl = QrUrl, TaxMachineSerial = Serial, MemberId = member.Id,
                Status = "Pending", CreatedAt = queuedAtUtc
            });
        }
        await db.SaveChangesAsync();
        return (company, store, member);
    }

    private static DateTime AthensLocalDaysAgo(int days) =>
        ReceiptTime.GetAthensDate(DateTime.UtcNow).AddDays(-days).ToDateTime(new TimeOnly(10, 0));

    [Fact]
    public async Task RunAsync_DailyCapAlreadyReached_FailsPendingRow_WithoutReceiptOrPoints()
    {
        await using var db = CreateContext();
        var receiptLocal = AthensLocalDaysAgo(1);
        var (_, store, member) = await SeedAsync(db, s => s.MaxReceiptsPerDay = 2, DateTime.UtcNow.AddDays(-1));

        // Two receipts already scanned for the same Greek day fill the cap.
        var sameDayUtc = ReceiptTime.FromAthensLocal(receiptLocal.AddHours(-1));
        db.Receipts.AddRange(
            new Receipt { Id = "r1", MemberId = member.Id, StoreId = store.Id, TaxMachineSerial = Serial, Provider = "aade", TotalValue = 40, ReceiptDateTime = sameDayUtc },
            new Receipt { Id = "r2", MemberId = member.Id, StoreId = store.Id, TaxMachineSerial = Serial, Provider = "aade", TotalValue = 40, ReceiptDateTime = sameDayUtc });
        await db.SaveChangesAsync();

        await CreateJob(db, receiptLocal).RunAsync();

        Assert.Equal(2, await db.Receipts.CountAsync());
        Assert.Empty(db.MemberTransactions);
        var pending = await db.PendingReceipts.SingleAsync();
        Assert.Equal("Failed", pending.Status);
        Assert.Equal("DailyReceiptLimitReached", pending.LastError);
        Assert.Equal(0, pending.RetryCount);
    }

    [Fact]
    public async Task RunAsync_ReceiptTooOldWhenQueued_FailsPendingRow()
    {
        await using var db = CreateContext();
        var queuedAt = DateTime.UtcNow.AddDays(-7);
        await SeedAsync(db, s => s.MaxReceiptAgeDays = 7, queuedAt);

        await CreateJob(db, AthensLocalDaysAgo(47)).RunAsync();

        Assert.Empty(db.Receipts);
        Assert.Empty(db.MemberTransactions);
        var pending = await db.PendingReceipts.SingleAsync();
        Assert.Equal("Failed", pending.Status);
        Assert.Equal("ReceiptTooOld", pending.LastError);
    }

    [Fact]
    public async Task RunAsync_ReceiptAgeMeasuredFromQueueTime_AadeDelayDoesNotAgeItOut()
    {
        await using var db = CreateContext();
        // Scanned 5 days after its date (inside the 7-day window); AADE took another 5 days.
        await SeedAsync(db, s => s.MaxReceiptAgeDays = 7, DateTime.UtcNow.AddDays(-5));

        await CreateJob(db, AthensLocalDaysAgo(10)).RunAsync();

        Assert.Single(db.Receipts);
        Assert.Equal("Completed", (await db.PendingReceipts.SingleAsync()).Status);
    }

    [Fact]
    public async Task RunAsync_MemberDeactivatedWhileQueued_FailsPendingRow()
    {
        await using var db = CreateContext();
        var (_, _, member) = await SeedAsync(db, _ => { }, DateTime.UtcNow.AddDays(-1));
        member.IsActive = false;
        member.IsPendingDeletion = true;
        await db.SaveChangesAsync();

        await CreateJob(db, AthensLocalDaysAgo(1)).RunAsync();

        Assert.Empty(db.Receipts);
        var pending = await db.PendingReceipts.SingleAsync();
        Assert.Equal("Failed", pending.Status);
        Assert.Equal("MemberPendingDeletion", pending.LastError);
    }

    // Purchase 3 days ago; the job runs now. Offsets are days relative to now.
    [Theory]
    [InlineData(-10, 10, 1)]   // open at purchase and now → coupon
    [InlineData(-1, 10, 0)]    // started after the purchase → none
    [InlineData(-10, -1, 0)]   // valid at purchase but ended since → none (would be dead on arrival)
    public async Task RunAsync_IssuesSpecialOfferCoupon_OnlyWhenValidAtPurchaseAndStillOpen(
        int validFromDays, int validToDays, int expectedCoupons)
    {
        await using var db = CreateContext();
        var (company, store, _) = await SeedAsync(db, _ => { }, DateTime.UtcNow.AddDays(-2));
        var offer = new SpecialOffer
        {
            CompanyId = company.Id, Name = "Coffee", ProductName = "Coffee", CashPrice = 1m,
            TriggerType = "MinLitres", TriggerThreshold = 10m, IsActive = true,
            ValidFrom = DateTime.UtcNow.AddDays(validFromDays),
            ValidTo = DateTime.UtcNow.AddDays(validToDays)
        };
        db.SpecialOffers.Add(offer);
        await db.SaveChangesAsync();
        db.SpecialOfferStores.Add(new SpecialOfferStore
        {
            SpecialOfferId = offer.Id, StoreId = store.Id, Allocation = 10, IsActive = true
        });
        await db.SaveChangesAsync();

        await CreateJob(db, AthensLocalDaysAgo(3)).RunAsync();

        var receipt = await db.Receipts.SingleAsync();
        var coupons = await db.SpecialOfferCoupons.ToListAsync();
        Assert.Equal(expectedCoupons, coupons.Count);
        Assert.All(coupons, c => Assert.Equal(receipt.Id, c.QualifyingReceiptId));
        Assert.Equal("Completed", (await db.PendingReceipts.SingleAsync()).Status);
    }

    [Fact]
    public void Parse_HalfIssuedReceipt_StripsMarker_SoIdMatchesFinalReceipt()
    {
        var halfIssued = ProviderAade.Parse(AadeHtml(AthensLocalDaysAgo(1), notIssuedYet: true), new Uri(QrUrl));
        var final = ProviderAade.Parse(AadeHtml(AthensLocalDaysAgo(1)), new Uri(QrUrl));

        Assert.False(halfIssued.NotSentToAade);
        Assert.Equal($"{Serial}.19.7.17.25", halfIssued.TransactionId);
        Assert.Equal(final.TransactionId, halfIssued.TransactionId);
    }

    [Fact]
    public void Parse_WarningBox_IsNotSentToAade()
    {
        var scan = ProviderAade.Parse(AadeWarningHtml(), new Uri(QrUrl));

        Assert.True(scan.IsProviderSupported);
        Assert.True(scan.NotSentToAade);
        Assert.Equal(Serial, scan.SerialNumber);
    }

    [Fact]
    public async Task RunAsync_HalfIssuedPage_CompletesWithFinalId()
    {
        await using var db = CreateContext();
        await SeedAsync(db, _ => { }, DateTime.UtcNow.AddDays(-1));

        await CreateJob(db, new StubHttpClientFactory(AadeHtml(AthensLocalDaysAgo(1), notIssuedYet: true))).RunAsync();

        Assert.Equal($"{Serial}.19.7.17.25", (await db.Receipts.SingleAsync()).Id);
        Assert.Equal("Completed", (await db.PendingReceipts.SingleAsync()).Status);
    }

    /// <summary>
    /// Regression for the duplicate seen live: the first scan hit the warning box and was queued,
    /// a rescan hit the half-issued page and was stored under an ID containing
    /// "ΔΕΝΕΚΔΟΘΗΚΕΑΚΟΜΗ", and the retry job then created a second receipt (double
    /// points) under the final ID. Now the rescan earns under the final ID and the job only
    /// closes the queued row.
    /// </summary>
    [Fact]
    public async Task QueuedScan_ThenHalfIssuedRescan_ThenRetry_CreatesExactlyOneReceipt()
    {
        await using var db = CreateContext();
        var (company, _, member) = await SeedAsync(db, _ => { }, DateTime.UtcNow, queuePending: false);
        var receiptLocal = AthensLocalDaysAgo(1);
        var http = new StubHttpClientFactory(AadeWarningHtml());

        var queued = await CreateReceiptService(db, http).ScanAsync(company.Id,
            new ScanReceiptRequest(QrUrl, member.MobileNumber, ScanSource.AndroidApp, "k1"), "Member");
        Assert.Equal("ReceiptAlreadyQueued", queued.error);
        Assert.Equal("Pending", (await db.PendingReceipts.SingleAsync()).Status);

        http.Html = AadeHtml(receiptLocal, notIssuedYet: true);
        var rescan = await CreateReceiptService(db, http).ScanAsync(company.Id,
            new ScanReceiptRequest(QrUrl, member.MobileNumber, ScanSource.AndroidApp, "k2"), "Member");
        Assert.True(rescan.success);
        Assert.Equal($"{Serial}.19.7.17.25", rescan.receipt!.Id);

        http.Html = AadeHtml(receiptLocal);
        await CreateJob(db, http).RunAsync();

        Assert.Equal($"{Serial}.19.7.17.25", (await db.Receipts.SingleAsync()).Id);
        Assert.Equal("Completed", (await db.PendingReceipts.SingleAsync()).Status);

        var again = await CreateReceiptService(db, http).ScanAsync(company.Id,
            new ScanReceiptRequest(QrUrl, member.MobileNumber, ScanSource.AndroidApp, "k3"), "Member");
        Assert.Equal("ReceiptAlreadyExists", again.error);
        Assert.Single(db.Receipts);
    }

    /// <summary>
    /// Published mobile apps render ReceiptNotSent as "could not be submitted, try again", so a
    /// queued AADE scan from the app returns ReceiptAlreadyQueued instead. Clients that opt in get
    /// ReceiptPendingAade. The attempt log keeps ReceiptNotSent (the dashboard counts queued scans
    /// by it) and web callers that don't opt in are unchanged.
    /// </summary>
    [Theory]
    [InlineData(ScanSource.AndroidApp, false, "ReceiptAlreadyQueued")]
    [InlineData(ScanSource.IosApp, false, "ReceiptAlreadyQueued")]
    [InlineData(ScanSource.PosTerminal, false, "ReceiptNotSent")]
    [InlineData(ScanSource.WebOperator, false, "ReceiptNotSent")]
    [InlineData(ScanSource.AndroidApp, true, "ReceiptPendingAade")]
    [InlineData(ScanSource.IosApp, true, "ReceiptPendingAade")]
    public async Task QueuedAadeScan_ReturnsClientCodeBySource_ButAlwaysLogsReceiptNotSent(
        ScanSource source, bool supportsPendingState, string expectedError)
    {
        await using var db = CreateContext();
        var (company, _, member) = await SeedAsync(db, _ => { }, DateTime.UtcNow, queuePending: false);
        var http = new StubHttpClientFactory(AadeWarningHtml());

        var result = await CreateReceiptService(db, http).ScanAsync(company.Id,
            new ScanReceiptRequest(QrUrl, member.MobileNumber, source, "k1", supportsPendingState), "Member");

        Assert.False(result.success);
        Assert.Equal(expectedError, result.error);
        Assert.Equal("Pending", (await db.PendingReceipts.SingleAsync()).Status);
        Assert.Equal("ReceiptNotSent", (await db.ReceiptScanAttempts.SingleAsync()).ReasonCode);
    }

    [Fact]
    public async Task FrequentPass_StillNotSent_DoesNotCountRetry()
    {
        await using var db = CreateContext();
        await SeedAsync(db, _ => { }, DateTime.UtcNow.AddHours(-1));

        await CreateJob(db, new StubHttpClientFactory(AadeWarningHtml())).RunAsync(countRetries: false);

        var pending = await db.PendingReceipts.SingleAsync();
        Assert.Equal("Pending", pending.Status);
        Assert.Equal(0, pending.RetryCount);
        Assert.Equal("Receipt still not forwarded to AADE", pending.LastError);
    }

    [Fact]
    public async Task FrequentPass_IssuedReceipt_CompletesAndCreatesReceipt()
    {
        await using var db = CreateContext();
        await SeedAsync(db, _ => { }, DateTime.UtcNow.AddHours(-1));

        await CreateJob(db, AthensLocalDaysAgo(1)).RunAsync(countRetries: false);

        Assert.Single(db.Receipts);
        Assert.Equal("Completed", (await db.PendingReceipts.SingleAsync()).Status);
    }

    [Fact]
    public async Task FrequentPass_SkipsReceiptsQueuedBeforeWindow_DailyPassCountsThem()
    {
        await using var db = CreateContext();
        await SeedAsync(db, _ => { }, DateTime.UtcNow - AadeRetryJob.FrequentPassWindow - TimeSpan.FromHours(1));
        var http = new StubHttpClientFactory(AadeWarningHtml());

        await CreateJob(db, http).RunAsync(countRetries: false);

        Assert.Equal(0, http.Requests);
        Assert.Equal(0, (await db.PendingReceipts.SingleAsync()).RetryCount);

        await CreateJob(db, http).RunAsync();

        Assert.Equal(1, http.Requests);
        Assert.Equal(1, (await db.PendingReceipts.SingleAsync()).RetryCount);
    }

    /// <summary>AADE page for a receipt not yet forwarded: warning box, serial in the third &lt;strong&gt;.</summary>
    private static string AadeWarningHtml() =>
        "<html><body><div class='callout warning box-warning lead'>not sent</div>" +
        $"<strong>a</strong><strong>b</strong><strong>{Serial}</strong></body></html>";

    /// <summary>Minimal AADE receipt page laid out the way <see cref="ProviderAade.Parse"/> reads it.</summary>
    private static string AadeHtml(DateTime receiptLocal, bool notIssuedYet = false)
    {
        var tds = Enumerable.Range(0, 52).Select(i => i.ToString(CultureInfo.InvariantCulture)).ToArray();
        tds[5] = receiptLocal.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
        tds[9] = Serial;
        tds[11] = "111111111";
        if (notIssuedYet)
            tds[17] = "17 ΔΕΝ ΕΚΔΟΘΗΚΕ ΑΚΟΜΗ";
        tds[49] = "UNLEADED 95";
        tds[51] = "20.00";

        var sb = new StringBuilder("<html><body><strong>x</strong><strong>40.00 EUR </strong><table><tr>");
        foreach (var td in tds) sb.Append("<td>").Append(td).Append("</td>");
        return sb.Append("</tr></table></body></html>").ToString();
    }

    private sealed class StubHttpClientFactory(string html) : IHttpClientFactory
    {
        public string Html { get; set; } = html;
        public int Requests;

        public HttpClient CreateClient(string name) => new(new StubHandler(this));
    }

    private sealed class StubHandler(StubHttpClientFactory factory) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref factory.Requests);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(factory.Html) });
        }
    }
}
