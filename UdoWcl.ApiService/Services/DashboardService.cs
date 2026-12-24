using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.EngineNo9;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Services;

public sealed class DashboardService(AppDbContext db) : IDashboardService
{
    public const string LastMonth = "last-month";
    public const string ThisMonth = "this-month";
    public const string Last7Days = "last-7-days";
    public const string Last30Days = "last-30-days";

    /// <summary>
    /// Late-scan window assumed when the reward scheme sets no MaxReceiptAgeDays. Without a limit
    /// a period never strictly closes, so this keeps "provisional" meaningful.
    /// </summary>
    public const int DefaultLateScanDays = 30;

    /// <summary>Scan the receipt again, or the same receipt already queued: not a quality failure.</summary>
    public static readonly string[] RepeatReasonCodes =
        ["ReceiptAlreadyExists", "ReceiptAlreadyQueued", "ConcurrentDuplicateKey", "ConcurrentDuplicateKeyReplay"];

    /// <summary>
    /// With provider "aade" this code means the scan was queued and AadeRetryJob decides later.
    /// Other providers (e.g. Epsilon) return it as a plain rejection.
    /// </summary>
    public const string AwaitingAadeReasonCode = "ReceiptNotSent";

    /// <summary>Reason shown in the breakdown for queued AADE scans the retry job gave up on.</summary>
    public const string AadeGivenUpReasonCode = "AadeGivenUp";

    public async Task<DashboardOverviewResponse> GetOverviewAsync(
        int companyId, string? period, DateTime? utcNow = null, CancellationToken ct = default)
    {
        var now = DateTime.SpecifyKind(utcNow ?? DateTime.UtcNow, DateTimeKind.Utc);
        var p = Resolve(period, now);

        var scheme = await db.RewardSchemes.AsNoTracking()
            .Where(s => s.CompanyId == companyId && s.IsActive)
            .Select(s => new { s.MaxReceiptAgeDays, s.AadeRetryMaxCount })
            .FirstOrDefaultAsync(ct);
        var lateDays = scheme?.MaxReceiptAgeDays ?? DefaultLateScanDays;
        var retryMax = scheme?.AadeRetryMaxCount ?? 5;

        var members = db.Members.AsNoTracking()
            .Where(m => m.CompanyId == companyId && m.IsActive && !m.IsPendingDeletion);

        var registered = await members.CountAsync(ct);
        var newRegs = await CountBetween(members, m => m.RegDate, p, ct);

        var receipts = db.Receipts.AsNoTracking().Where(r => r.Store.CompanyId == companyId);
        var transactions = await CountBetween(receipts, r => r.ReceiptDateTime, p, ct);
        var sales = await SumBetween(receipts, r => r.ReceiptDateTime, r => r.TotalValue, p, ct);

        var scans = await GetScanStatsAsync(companyId, p.From, p.To, retryMax, ct);
        var previousScans = await GetScanStatsAsync(companyId, p.PreviousFrom, p.PreviousTo, retryMax, ct);

        var ledger = db.MemberTransactions.AsNoTracking()
            .Where(t => t.Member.CompanyId == companyId);
        var issuedSource = ledger.Where(t => t.Points > 0
            && !(t.TransactionKind == "ManualAdjustment"
                 && t.Notes == PointsExpiryBackfillService.MigrationOpeningBalanceNote));
        var issued = await SumBetween(issuedSource, t => t.CreatedAt, t => (long)t.Points, p, ct);
        var redeemedSource = ledger.Where(t => t.TransactionKind == "PointsRedeemed");
        var redeemed = await SumBetween(redeemedSource, t => t.CreatedAt, t => (long)-t.Points, p, ct);

        // A receipt dated inside the period is scanned on or after its date, so only queue entries
        // created since the period started can still land in it. Failed and retry-exhausted entries
        // will never become receipts.
        var periodStart = p.From;
        var pending = await db.PendingReceipts.AsNoTracking().CountAsync(r =>
            (r.Status == "Pending" || r.Status == "Processing")
            && r.RetryCount < retryMax
            && r.CreatedAt >= periodStart
            && ((r.Member != null && r.Member.CompanyId == companyId)
                || (r.TaxMachine != null && r.TaxMachine.Store.CompanyId == companyId)), ct);

        var finalOn = p.EndDate.AddDays(lateDays);
        var provisional = p.IsOpen || ReceiptTime.GetAthensDate(now) < finalOn || pending > 0;

        return new DashboardOverviewResponse(
            p.Name,
            new DateTimeOffset(p.From, TimeSpan.Zero),
            new DateTimeOffset(p.To, TimeSpan.Zero),
            p.FirstDay,
            p.LastDay,
            provisional,
            finalOn,
            registered,
            new DashboardCountMetric(newRegs.Current, newRegs.Previous),
            new DashboardCountMetric(transactions.Current, transactions.Previous),
            new DashboardMoneyMetric(sales.Current, sales.Previous),
            new DashboardRateMetric(
                scans.Rejected, scans.Attempts,
                previousScans.Rejected, previousScans.Attempts,
                Rate(scans.Rejected, scans.Attempts),
                Rate(previousScans.Rejected, previousScans.Attempts),
                scans.Repeats,
                scans.Queue,
                scans.Reasons),
            new DashboardCountMetric(issued.Current, issued.Previous),
            new DashboardCountMetric(redeemed.Current, redeemed.Previous),
            pending);
    }

    private sealed record ScanStats(
        int Rejected, int Attempts, int Repeats, DashboardAadeQueue Queue, IReadOnlyList<DashboardReasonCount> Reasons);

    /// <summary>
    /// Rejection = share of decided scans that failed. A scan is decided when it was accepted or
    /// rejected on the spot, or when it was queued for AADE and the retry job has since accepted it
    /// (success) or given up (failure). Repeat scans and still-waiting queue entries are left out.
    /// </summary>
    private async Task<ScanStats> GetScanStatsAsync(
        int companyId, DateTime from, DateTime to, int retryMax, CancellationToken ct)
    {
        var inPeriod = db.ReceiptScanAttempts.AsNoTracking()
            .Where(a => a.CompanyId == companyId && a.IngestedAtUtc >= from && a.IngestedAtUtc < to);
        var queuedScans = inPeriod.Where(a => a.Provider == "aade" && a.ReasonCode == AwaitingAadeReasonCode);
        var decidedOnScan = inPeriod.Where(a => !RepeatReasonCodes.Contains(a.ReasonCode)
            && !(a.Provider == "aade" && a.ReasonCode == AwaitingAadeReasonCode));

        var onScan = await decidedOnScan
            .GroupBy(a => new { a.Outcome, a.ReasonCode })
            .Select(g => new { g.Key.Outcome, g.Key.ReasonCode, Count = g.Count() })
            .ToListAsync(ct);
        var repeats = await inPeriod.CountAsync(a => RepeatReasonCodes.Contains(a.ReasonCode), ct);
        var queued = await queuedScans.CountAsync(ct);

        // Scan rows never change, so follow each queued scan to its AADE queue entry (same QR URL)
        // to see what the retry job did with it. Entries at the retry limit stay "Pending" but are
        // never retried again, so they count as given up.
        var queueOutcomes = await db.PendingReceipts.AsNoTracking()
            .Where(r => queuedScans.Any(a => a.RawQrPayload == r.QrUrl))
            .GroupBy(r => new { r.Status, GaveUp = r.RetryCount >= retryMax })
            .Select(g => new { g.Key.Status, g.Key.GaveUp, Count = g.Count() })
            .ToListAsync(ct);
        var accepted = queueOutcomes.Where(o => o.Status == "Completed").Sum(o => o.Count);
        var givenUp = queueOutcomes.Where(o => o.Status == "Failed"
            || (o.GaveUp && o.Status is "Pending" or "Processing")).Sum(o => o.Count);
        var waiting = queueOutcomes.Where(o => !o.GaveUp && o.Status is "Pending" or "Processing").Sum(o => o.Count);

        var reasons = onScan
            .Where(o => o.Outcome == ScanAttemptOutcome.Rejected)
            .Select(o => new DashboardReasonCount(o.ReasonCode, o.Count))
            .ToList();
        if (givenUp > 0)
            reasons.Add(new DashboardReasonCount(AadeGivenUpReasonCode, givenUp));
        reasons = reasons.OrderByDescending(r => r.Count).ThenBy(r => r.ReasonCode, StringComparer.Ordinal).ToList();

        var rejected = reasons.Sum(r => r.Count);
        var attempts = onScan.Sum(o => o.Count) + accepted + givenUp;
        return new ScanStats(rejected, attempts, repeats, new DashboardAadeQueue(queued, accepted, waiting, givenUp), reasons);
    }

    /// <summary>A reporting window on Greek calendar days, with its comparison window.</summary>
    /// <param name="EndDate">Greek date the period ends on, exclusive.</param>
    /// <param name="IsOpen">True for this month: the period itself has not ended yet.</param>
    public sealed record DashboardPeriod(
        string Name,
        DateTime From, DateTime To,
        DateTime PreviousFrom, DateTime PreviousTo,
        DateOnly FirstDay, DateOnly LastDay, DateOnly EndDate,
        bool IsOpen);

    /// <summary>
    /// Last month is compared with the month before; this month (to now) with the same elapsed time
    /// of last month; rolling windows end at today's Greek midnight and compare with the window before.
    /// </summary>
    public static DashboardPeriod Resolve(string? period, DateTime utcNow)
    {
        var today = ReceiptTime.GetAthensDate(utcNow);
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var name = Normalize(period);

        switch (name)
        {
            case ThisMonth:
            {
                var from = ReceiptTime.AthensDateStartUtc(monthStart);
                var previousFrom = ReceiptTime.AthensDateStartUtc(monthStart.AddMonths(-1));
                var previousTo = previousFrom + (utcNow - from);
                if (previousTo > from) previousTo = from;
                return new DashboardPeriod(name, from, utcNow, previousFrom, previousTo,
                    monthStart, today, today.AddDays(1), IsOpen: true);
            }
            case Last7Days:
            case Last30Days:
            {
                var days = name == Last7Days ? 7 : 30;
                var first = today.AddDays(-days);
                return new DashboardPeriod(name,
                    ReceiptTime.AthensDateStartUtc(first), ReceiptTime.AthensDateStartUtc(today),
                    ReceiptTime.AthensDateStartUtc(first.AddDays(-days)), ReceiptTime.AthensDateStartUtc(first),
                    first, today.AddDays(-1), today, IsOpen: false);
            }
            default:
            {
                var first = monthStart.AddMonths(-1);
                return new DashboardPeriod(name,
                    ReceiptTime.AthensDateStartUtc(first), ReceiptTime.AthensDateStartUtc(monthStart),
                    ReceiptTime.AthensDateStartUtc(first.AddMonths(-1)), ReceiptTime.AthensDateStartUtc(first),
                    first, monthStart.AddDays(-1), monthStart, IsOpen: false);
            }
        }
    }

    private static string Normalize(string? period) => period switch
    {
        ThisMonth => ThisMonth,
        Last7Days => Last7Days,
        Last30Days => Last30Days,
        _ => LastMonth
    };

    private static decimal? Rate(long rejected, long attempts) =>
        attempts == 0 ? null : Math.Round(rejected * 100m / attempts, 1);

    private static async Task<(long Current, long Previous)> CountBetween<T>(
        IQueryable<T> source,
        System.Linq.Expressions.Expression<Func<T, DateTime>> timestamp,
        DashboardPeriod p,
        CancellationToken ct)
    {
        var current = await source.Where(InRange(timestamp, p.From, p.To)).CountAsync(ct);
        var previous = await source.Where(InRange(timestamp, p.PreviousFrom, p.PreviousTo)).CountAsync(ct);
        return (current, previous);
    }

    private static async Task<(decimal Current, decimal Previous)> SumBetween<T>(
        IQueryable<T> source,
        System.Linq.Expressions.Expression<Func<T, DateTime>> timestamp,
        System.Linq.Expressions.Expression<Func<T, decimal>> value,
        DashboardPeriod p,
        CancellationToken ct)
    {
        var current = await source.Where(InRange(timestamp, p.From, p.To)).SumAsync(value, ct);
        var previous = await source.Where(InRange(timestamp, p.PreviousFrom, p.PreviousTo)).SumAsync(value, ct);
        return (current, previous);
    }

    private static async Task<(long Current, long Previous)> SumBetween<T>(
        IQueryable<T> source,
        System.Linq.Expressions.Expression<Func<T, DateTime>> timestamp,
        System.Linq.Expressions.Expression<Func<T, long>> value,
        DashboardPeriod p,
        CancellationToken ct)
    {
        var current = await source.Where(InRange(timestamp, p.From, p.To)).SumAsync(value, ct);
        var previous = await source.Where(InRange(timestamp, p.PreviousFrom, p.PreviousTo)).SumAsync(value, ct);
        return (current, previous);
    }

    private static System.Linq.Expressions.Expression<Func<T, bool>> InRange<T>(
        System.Linq.Expressions.Expression<Func<T, DateTime>> timestamp, DateTime from, DateTime to)
    {
        var parameter = timestamp.Parameters[0];
        var body = System.Linq.Expressions.Expression.AndAlso(
            System.Linq.Expressions.Expression.GreaterThanOrEqual(timestamp.Body, System.Linq.Expressions.Expression.Constant(from)),
            System.Linq.Expressions.Expression.LessThan(timestamp.Body, System.Linq.Expressions.Expression.Constant(to)));
        return System.Linq.Expressions.Expression.Lambda<Func<T, bool>>(body, parameter);
    }
}