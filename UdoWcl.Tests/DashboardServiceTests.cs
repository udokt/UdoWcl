using System;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.Services;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.Tests;

public class DashboardServiceTests
{
    // 15:00 Greek time. Last month = 1–30 Sep Greek time = 31 Aug 21:00 UTC to 30 Sep 21:00 UTC.
    private static readonly DateTime Now = new(2026, 10, 25, 12, 0, 0, DateTimeKind.Utc);

    private static DateTime Utc(int month, int day, int hour = 0) => new(2026, month, day, hour, 0, 0, DateTimeKind.Utc);

    private static AppDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static async Task<(Company Company, Store Store, Member Active)> SeedAsync(AppDbContext db, int? maxReceiptAgeDays)
    {
        var company = new Company { Name = "C", VatNumber = "V", Email = "c@x", Phone = "1" };
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        if (maxReceiptAgeDays is not null)
            db.RewardSchemes.Add(new RewardScheme { CompanyId = company.Id, MaxReceiptAgeDays = maxReceiptAgeDays, AadeRetryMaxCount = 5 });

        var store = new Store
        {
            CompanyId = company.Id, BusinessName = "S", VatNumber = "SV", ZipCode = "1",
            Address = "A", City = "C", Region = "R", Phone = "1", Email = "s@x"
        };
        db.Stores.Add(store);

        var active = new Member { CompanyId = company.Id, MobileNumber = "6900000001", IsActive = true, RegDate = Utc(9, 10) };
        db.Members.Add(active);
        await db.SaveChangesAsync();
        return (company, store, active);
    }

    [Fact]
    public async Task Overview_UsesActiveMembersReceiptDateAndExcludesOpeningBalance()
    {
        await using var db = CreateContext();
        var (company, store, active) = await SeedAsync(db, maxReceiptAgeDays: 10);

        var inactive = new Member { CompanyId = company.Id, MobileNumber = "6900000002", IsActive = false, RegDate = Utc(9, 11) };
        var pending = new Member { CompanyId = company.Id, MobileNumber = "6900000003", IsPendingDeletion = true, RegDate = Utc(9, 12) };
        var imported = new Member { CompanyId = company.Id, MobileNumber = "6900000004", QivosId = Guid.NewGuid(), RegDate = new DateTime(2024, 3, 1, 0, 0, 0, DateTimeKind.Utc) };
        db.Members.AddRange(inactive, pending, imported);
        await db.SaveChangesAsync();

        db.Receipts.AddRange(
            Receipt("r1", active, store, 40m, Utc(9, 15)),
            Receipt("r2", active, store, 99m, Utc(10, 2)));

        db.ReceiptScanAttempts.AddRange(
            Attempt(company, ScanAttemptOutcome.Rejected, "TaxMachineNotRegistered", Utc(9, 16)),
            Attempt(company, ScanAttemptOutcome.Accepted, "Accepted", Utc(9, 16, 1)),
            Attempt(company, ScanAttemptOutcome.Accepted, "Accepted", Utc(9, 16, 2)),
            Attempt(company, ScanAttemptOutcome.Accepted, "Accepted", Utc(9, 16, 3)));

        db.MemberTransactions.AddRange(
            new MemberTransaction { MemberId = imported.Id, TransactionKind = "ManualAdjustment", Points = 500, Notes = PointsExpiryBackfillService.MigrationOpeningBalanceNote, CreatedAt = Utc(9, 1, 12) },
            new MemberTransaction { MemberId = active.Id, TransactionKind = "PointsEarned", Points = 20, CreatedAt = Utc(9, 15) },
            new MemberTransaction { MemberId = active.Id, TransactionKind = "PointsRedeemed", Points = -8, CreatedAt = Utc(9, 20) });
        await db.SaveChangesAsync();

        var overview = await new DashboardService(db).GetOverviewAsync(company.Id, DashboardService.LastMonth, Now);

        Assert.Equal(2, overview.RegisteredMembers);
        Assert.Equal(1, overview.NewRegistrations.Current);
        Assert.Equal(1, overview.QualifyingTransactions.Current);
        Assert.Equal(40m, overview.MemberSales.Current);
        Assert.Equal(25m, overview.ReceiptRejection.RatePercent);
        Assert.Equal(20, overview.PointsIssued.Current);
        Assert.Equal(8, overview.PointsRedeemed.Current);
    }

    [Fact]
    public async Task Overview_UsesGreekCalendarDays()
    {
        await using var db = CreateContext();
        var (company, store, active) = await SeedAsync(db, maxReceiptAgeDays: 10);

        db.Receipts.AddRange(
            Receipt("first-greek-day", active, store, 10m, Utc(8, 31, 22)),   // 1 Sep 01:00 Greek → September
            Receipt("first-oct-greek", active, store, 20m, Utc(9, 30, 22)),   // 1 Oct 01:00 Greek → October
            Receipt("august", active, store, 5m, Utc(8, 31, 20)));            // 31 Aug 23:00 Greek → August
        await db.SaveChangesAsync();

        var overview = await new DashboardService(db).GetOverviewAsync(company.Id, DashboardService.LastMonth, Now);

        Assert.Equal(10m, overview.MemberSales.Current);
        Assert.Equal(5m, overview.MemberSales.Previous);
        Assert.Equal(new DateOnly(2026, 9, 1), overview.FirstDay);
        Assert.Equal(new DateOnly(2026, 9, 30), overview.LastDay);
    }

    [Fact]
    public async Task Overview_RejectionRateIgnoresRepeatScansAndAadeQueue()
    {
        await using var db = CreateContext();
        var (company, _, _) = await SeedAsync(db, maxReceiptAgeDays: 10);

        db.ReceiptScanAttempts.AddRange(
            Attempt(company, ScanAttemptOutcome.Rejected, "BannedVat", Utc(9, 10)),
            Attempt(company, ScanAttemptOutcome.Accepted, "Accepted", Utc(9, 10, 1)),
            Attempt(company, ScanAttemptOutcome.Rejected, "ReceiptAlreadyExists", Utc(9, 10, 2)),
            Attempt(company, ScanAttemptOutcome.Rejected, "ReceiptAlreadyQueued", Utc(9, 10, 3)),
            Attempt(company, ScanAttemptOutcome.Accepted, "ConcurrentDuplicateKeyReplay", Utc(9, 10, 4)),
            Queued(company, "never-tracked", Utc(9, 10, 5)),
            Attempt(company, ScanAttemptOutcome.Rejected, "ReceiptNotSent", Utc(9, 10, 6), provider: "epsilonnet"));
        await db.SaveChangesAsync();

        var rate = (await new DashboardService(db).GetOverviewAsync(company.Id, DashboardService.LastMonth, Now)).ReceiptRejection;

        // Epsilon's ReceiptNotSent is never queued, so it is a plain rejection.
        Assert.Equal(2, rate.Rejected);
        Assert.Equal(3, rate.Attempts);
        Assert.Equal(66.7m, rate.RatePercent);
        Assert.Equal(3, rate.Repeats);
        Assert.Equal(1, rate.QueuedForAade.Scans);
        Assert.Equal(["BannedVat", "ReceiptNotSent"], rate.Reasons.Select(r => r.ReasonCode));
    }

    [Fact]
    public async Task Overview_ReportsWhatHappenedToScansQueuedForAade()
    {
        await using var db = CreateContext();
        var (company, _, active) = await SeedAsync(db, maxReceiptAgeDays: 10);

        db.ReceiptScanAttempts.AddRange(
            Queued(company, "accepted", Utc(9, 5)),
            Queued(company, "waiting", Utc(9, 6)),
            Queued(company, "failed", Utc(9, 7)),
            Queued(company, "exhausted", Utc(9, 8)),
            Queued(company, "purged", Utc(9, 9)),
            Queued(company, "other-period", Utc(8, 9)),
            Attempt(company, ScanAttemptOutcome.Accepted, "Accepted", Utc(9, 10)),
            Attempt(company, ScanAttemptOutcome.Rejected, "MemberNotFound", Utc(9, 11)));
        db.PendingReceipts.AddRange(
            new PendingReceipt { QrUrl = "accepted", MemberId = active.Id, Status = "Completed", RetryCount = 3 },
            new PendingReceipt { QrUrl = "waiting", MemberId = active.Id, Status = "Pending", RetryCount = 2 },
            new PendingReceipt { QrUrl = "failed", MemberId = active.Id, Status = "Failed" },
            new PendingReceipt { QrUrl = "exhausted", MemberId = active.Id, Status = "Pending", RetryCount = 5 },
            new PendingReceipt { QrUrl = "other-period", MemberId = active.Id, Status = "Pending" });
        await db.SaveChangesAsync();

        var rate = (await new DashboardService(db).GetOverviewAsync(company.Id, DashboardService.LastMonth, Now))
            .ReceiptRejection;
        var queue = rate.QueuedForAade;

        Assert.Equal(5, queue.Scans);
        Assert.Equal(1, queue.Accepted);
        Assert.Equal(1, queue.Waiting);
        Assert.Equal(2, queue.GivenUp);

        // Decided: 2 on the spot + 1 accepted later + 2 given up. Waiting and untraceable are left out.
        Assert.Equal(3, rate.Rejected);
        Assert.Equal(5, rate.Attempts);
        Assert.Equal(60m, rate.RatePercent);
        Assert.Equal("AadeGivenUp", rate.Reasons[0].ReasonCode);
        Assert.Equal(2, rate.Reasons[0].Count);
    }

    private static ReceiptScanAttempt Queued(Company company, string qr, DateTime at) => new()
    {
        CompanyId = company.Id, Outcome = ScanAttemptOutcome.Rejected, ReasonCode = "ReceiptNotSent",
        IngestedAtUtc = at, RawQrPayload = qr, Provider = "aade"
    };

    [Fact]
    public async Task Overview_LastMonthIsFinalAfterLateScanWindowAndIgnoresDeadQueueEntries()
    {
        await using var db = CreateContext();
        var (company, _, active) = await SeedAsync(db, maxReceiptAgeDays: 10);

        db.PendingReceipts.AddRange(
            new PendingReceipt { QrUrl = "failed", MemberId = active.Id, Status = "Failed", CreatedAt = Utc(9, 20) },
            new PendingReceipt { QrUrl = "exhausted", MemberId = active.Id, Status = "Pending", RetryCount = 5, CreatedAt = Utc(9, 20) },
            new PendingReceipt { QrUrl = "before", MemberId = active.Id, Status = "Pending", CreatedAt = Utc(8, 20) });
        await db.SaveChangesAsync();

        var overview = await new DashboardService(db).GetOverviewAsync(company.Id, DashboardService.LastMonth, Now);

        Assert.Equal(new DateOnly(2026, 10, 11), overview.FinalOn);
        Assert.False(overview.IsProvisional);
        Assert.Equal(0, overview.PendingReceipts);
    }

    [Fact]
    public async Task Overview_LiveAadeQueueKeepsPeriodProvisional()
    {
        await using var db = CreateContext();
        var (company, _, active) = await SeedAsync(db, maxReceiptAgeDays: 10);
        db.PendingReceipts.Add(new PendingReceipt { QrUrl = "live", MemberId = active.Id, Status = "Pending", RetryCount = 2, CreatedAt = Utc(9, 29) });
        await db.SaveChangesAsync();

        var overview = await new DashboardService(db).GetOverviewAsync(company.Id, DashboardService.LastMonth, Now);

        Assert.True(overview.IsProvisional);
        Assert.Equal(1, overview.PendingReceipts);
    }

    [Theory]
    [InlineData(null, true)]   // no scheme limit → 30-day default → final on 31 Oct
    [InlineData(30, true)]
    [InlineData(20, false)]    // final on 21 Oct
    public async Task Overview_LastMonthProvisionalWhileLateScansAllowed(int? maxReceiptAgeDays, bool provisional)
    {
        await using var db = CreateContext();
        var (company, _, _) = await SeedAsync(db, maxReceiptAgeDays);

        var overview = await new DashboardService(db).GetOverviewAsync(company.Id, DashboardService.LastMonth, Now);

        Assert.Equal(provisional, overview.IsProvisional);
    }

    [Fact]
    public void Resolve_ThisMonth_IsOpenAndComparesSameElapsedTime()
    {
        var p = DashboardService.Resolve(DashboardService.ThisMonth, Now);

        Assert.True(p.IsOpen);
        Assert.Equal(Utc(9, 30, 21), p.From);                 // 1 Oct 00:00 Greek (summer time)
        Assert.Equal(Now, p.To);
        Assert.Equal(Utc(8, 31, 21), p.PreviousFrom);
        Assert.Equal(p.PreviousFrom + (p.To - p.From), p.PreviousTo);
        Assert.Equal(new DateOnly(2026, 10, 25), p.LastDay);
    }

    [Fact]
    public void Resolve_LastMonth_ComparesWithFullPreviousMonth()
    {
        var p = DashboardService.Resolve(DashboardService.LastMonth, Now);

        Assert.Equal(Utc(8, 31, 21), p.From);
        Assert.Equal(Utc(9, 30, 21), p.To);
        Assert.Equal(Utc(7, 31, 21), p.PreviousFrom);          // all of August, not the last 30 days of it
        Assert.Equal(p.From, p.PreviousTo);
    }

    private static Receipt Receipt(string id, Member member, Store store, decimal value, DateTime at) => new()
    {
        Id = id, MemberId = member.Id, StoreId = store.Id, TaxMachineSerial = "TM", TotalValue = value, ReceiptDateTime = at
    };

    private static ReceiptScanAttempt Attempt(Company company, ScanAttemptOutcome outcome, string reason, DateTime at, string? provider = null) => new()
    {
        CompanyId = company.Id, Outcome = outcome, ReasonCode = reason, IngestedAtUtc = at, Provider = provider
    };
}