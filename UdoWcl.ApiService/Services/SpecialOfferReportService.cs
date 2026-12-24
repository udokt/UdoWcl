using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.EngineNo9;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Services;

/// <summary>
/// Operator monitoring of special offers. This is the ONLY place special-offer metrics are
/// defined — Web pages (and any future AI/MCP tool) must display these figures, never
/// recompute them. Read-only: the only write is the audit row of a CSV export.
/// </summary>
public interface ISpecialOfferReportService
{
    Task<IReadOnlyList<SpecialOfferReportSummaryDto>> GetOfferSummariesAsync(
        int companyId, SpecialOfferReportRange range, int? storeId = null, CancellationToken ct = default);

    /// <summary>null when the offer does not exist or belongs to another company.</summary>
    Task<SpecialOfferReportDto?> GetOfferReportAsync(
        int companyId, int offerId, SpecialOfferReportRange range, CancellationToken ct = default);

    /// <summary>
    /// Per-purchase (cycle) report of a choice package. null when the package does not exist
    /// or belongs to another company.
    /// </summary>
    Task<SpecialOfferPackageReportDto?> GetPackageReportAsync(
        int companyId, int packageId, SpecialOfferReportRange range, CancellationToken ct = default);

    Task<PagedResult<SpecialOfferCouponSearchRowDto>> SearchCouponsAsync(
        int companyId, SpecialOfferCouponSearchFilter filter, SpecialOfferReportRange range,
        int page, int pageSize, CancellationToken ct = default);

    /// <summary>
    /// Returns every matching row (up to <see cref="SpecialOfferReportService.ExportMaxRows"/>)
    /// and records the export in <c>AuditLog</c>. Refuses — and records nothing — when the
    /// filter matches more rows than the cap, so an export is never silently truncated.
    /// </summary>
    Task<SpecialOfferCouponExportResult> ExportCouponsAsync(
        int companyId, SpecialOfferCouponSearchFilter filter, SpecialOfferReportRange range,
        string? userId, string? ipAddress, CancellationToken ct = default);
}

public sealed record SpecialOfferCouponExportResult(
    List<SpecialOfferCouponSearchRowDto>? Rows, int TotalCount, string? Error);

/// <summary>
/// An inclusive range of Europe/Athens calendar days and its UTC bounds
/// (<see cref="StartUtc"/> inclusive, <see cref="EndUtc"/> exclusive).
/// </summary>
public readonly record struct SpecialOfferReportRange(DateOnly From, DateOnly To, DateTime StartUtc, DateTime EndUtc)
{
    public int Days => To.DayNumber - From.DayNumber + 1;

    /// <summary>
    /// Fills in missing bounds (default: the last <see cref="SpecialOfferReportService.DefaultRangeDays"/>
    /// days ending today, Greek time) and validates the result.
    /// </summary>
    public static bool TryResolve(DateOnly? from, DateOnly? to, DateTime nowUtc,
        out SpecialOfferReportRange range, out string? error)
    {
        var resolvedTo = to ?? ReceiptTime.GetAthensDate(nowUtc);
        var resolvedFrom = from ?? resolvedTo.AddDays(-(SpecialOfferReportService.DefaultRangeDays - 1));

        range = default;
        if (resolvedFrom > resolvedTo)
        {
            error = "'from' must not be after 'to'.";
            return false;
        }
        if (resolvedTo.DayNumber - resolvedFrom.DayNumber + 1 > SpecialOfferReportService.MaxRangeDays)
        {
            error = $"The date range cannot exceed {SpecialOfferReportService.MaxRangeDays} days.";
            return false;
        }

        range = new SpecialOfferReportRange(
            resolvedFrom, resolvedTo,
            ReceiptTime.AthensDateStartUtc(resolvedFrom),
            ReceiptTime.AthensDateStartUtc(resolvedTo.AddDays(1)));
        error = null;
        return true;
    }
}

public class SpecialOfferReportService(AppDbContext db, TimeProvider? clock = null) : ISpecialOfferReportService
{
    public const int LowStockThreshold = 5;
    public const int MinResolvedForTakeUp = 10;
    public const int CoverWindowDays = 14;
    public const int MinUsesForCover = 5;
    public const int DefaultRangeDays = 30;
    public const int MaxRangeDays = 366;
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 100;
    public const int ExportMaxRows = 10_000;

    private static readonly string[] AllowedStatuses = ["Issued", "Used", "Expired", "Cancelled"];
    private static readonly string[] AllowedCancelReasons = ["SiblingUsed", "ReceiptReversed", "AdminCancelled"];
    private static readonly string[] AllowedDateFields = ["Issued", "Used"];

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    private DateTime NowUtc => _clock.GetUtcNow().UtcDateTime;

    /// <summary>Validates the enumerated search-filter values. Returns an error message or null.</summary>
    public static string? ValidateFilter(SpecialOfferCouponSearchFilter filter)
    {
        if (filter.Status is not null && !AllowedStatuses.Contains(filter.Status))
            return $"Status must be one of: {string.Join(", ", AllowedStatuses)}.";
        if (filter.CancelReason is not null && !AllowedCancelReasons.Contains(filter.CancelReason))
            return $"CancelReason must be one of: {string.Join(", ", AllowedCancelReasons)}.";
        if (filter.DateField is not null && !AllowedDateFields.Contains(filter.DateField))
            return $"DateField must be one of: {string.Join(", ", AllowedDateFields)}.";
        return null;
    }

    // ── Summaries ────────────────────────────────────────────────────────────────

    public async Task<IReadOnlyList<SpecialOfferReportSummaryDto>> GetOfferSummariesAsync(
        int companyId, SpecialOfferReportRange range, int? storeId = null, CancellationToken ct = default)
    {
        var now = NowUtc;

        var offers = await db.SpecialOffers.AsNoTracking()
            .Where(o => o.CompanyId == companyId)
            .OrderByDescending(o => o.Priority).ThenBy(o => o.Id)
            .Select(o => new { o.Id, o.Name, o.ProductName, o.IsActive, o.ValidFrom, o.ValidTo })
            .ToListAsync(ct);
        if (offers.Count == 0) return [];

        var scope = CouponScope(companyId, offerId: null, storeId);
        var cohort = await LoadCohortAsync(scope, range, now, ct);
        var used = await LoadUsedAsync(scope, range.StartUtc, range.EndUtc, ct);
        var recent = await LoadUsedAsync(scope, now.AddDays(-CoverWindowDays), now, ct);
        var stock = await LoadStockAsync(companyId, offerId: null, storeId, ct);

        return offers.Select(o =>
        {
            var offerStock = stock.Where(s => s.OfferId == o.Id).ToList();
            var counts = CohortCounts.From(cohort.Where(c => c.OfferId == o.Id));
            var offerUsed = used.Where(u => u.OfferId == o.Id).ToList();
            var totals = BuildTotals(
                counts,
                used: offerUsed.Sum(u => u.Count),
                cashCollected: offerUsed.Sum(u => u.Cash),
                uniqueMembers: 0,
                offerStock,
                recentUses: recent.Where(r => r.OfferId == o.Id).Sum(r => r.Count),
                productCost: offerUsed.Sum(u => u.Cost),
                costUnknown: offerUsed.Sum(u => u.CostUnknown));

            return new SpecialOfferReportSummaryDto(
                o.Id, o.Name, o.ProductName,
                ComputeStatus(o.IsActive, o.ValidFrom, o.ValidTo, totals.StockLeft, now),
                totals.Issued, totals.Used, totals.TakeUpPercent, totals.CashCollected,
                totals.StockLeft, totals.DaysOfCover, totals.IsLowStock,
                ParticipatingStores: offerStock.Count(s => s.IsActive));
        }).ToList();
    }

    // ── Single-offer report ──────────────────────────────────────────────────────

    public async Task<SpecialOfferReportDto?> GetOfferReportAsync(
        int companyId, int offerId, SpecialOfferReportRange range, CancellationToken ct = default)
    {
        var now = NowUtc;

        var offer = await db.SpecialOffers.AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == offerId && o.CompanyId == companyId, ct);
        if (offer is null) return null;

        var scope = CouponScope(companyId, offerId, storeId: null);
        var usedInRange = scope.Where(c => c.Status == "Used"
                                        && c.UsedAt >= range.StartUtc && c.UsedAt < range.EndUtc);

        var cohort = await LoadCohortAsync(scope, range, now, ct);
        var used = await LoadUsedAsync(scope, range.StartUtc, range.EndUtc, ct);
        var recent = await LoadUsedAsync(scope, now.AddDays(-CoverWindowDays), now, ct);
        var stock = await LoadStockAsync(companyId, offerId, storeId: null, ct);
        var uniqueMembers = await usedInRange.Select(c => c.MemberId).Distinct().CountAsync(ct);

        var totals = BuildTotals(
            CohortCounts.From(cohort),
            used: used.Sum(u => u.Count),
            cashCollected: used.Sum(u => u.Cash),
            uniqueMembers,
            stock,
            recentUses: recent.Sum(r => r.Count),
            productCost: used.Sum(u => u.Cost),
            costUnknown: used.Sum(u => u.CostUnknown));

        var daily = await BuildDailyAsync(scope, usedInRange, range, ct);
        var stores = await BuildStoreRowsAsync(scope, cohort, used, stock, ct);
        var cashiers = await BuildCashierRowsAsync(usedInRange, ct);

        return new SpecialOfferReportDto(
            offer.Id, offer.Name, offer.ProductName, offer.CashPrice,
            ComputeStatus(offer.IsActive, offer.ValidFrom, offer.ValidTo, totals.StockLeft, now),
            offer.IsActive, offer.ValidFrom, offer.ValidTo,
            range.From, range.To, totals, daily, stores, cashiers);
    }

    // ── Choice-package report ────────────────────────────────────────────────────

    public async Task<SpecialOfferPackageReportDto?> GetPackageReportAsync(
        int companyId, int packageId, SpecialOfferReportRange range, CancellationToken ct = default)
    {
        var now = NowUtc;

        var package = await db.SpecialOfferPackages.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == packageId && p.CompanyId == companyId, ct);
        if (package is null) return null;

        // Coupons are attributed to the package they belonged to when issued, so later
        // regrouping never rewrites the history of a past purchase.
        var coupons = await db.SpecialOfferCoupons.AsNoTracking()
            .Where(c => c.SpecialOfferPackageId == packageId
                     && c.IssuedAt >= range.StartUtc && c.IssuedAt < range.EndUtc)
            .Select(c => new PackageCouponRow(
                c.CycleKey, c.SpecialOfferId, c.StoreId, c.MemberId, c.Status, c.CancelReason,
                (c.ExpiresAt != null && c.ExpiresAt <= now) || (c.Offer.ValidTo != null && c.Offer.ValidTo < now),
                c.CashPriceSnapshot, c.UnitCostSnapshot))
            .ToListAsync(ct);

        var currentOptions = await db.SpecialOffers.AsNoTracking()
            .Where(o => o.PackageId == packageId)
            .Select(o => o.Id)
            .ToListAsync(ct);
        var optionIds = currentOptions.Union(coupons.Select(c => c.OfferId)).ToList();

        var offers = await db.SpecialOffers.AsNoTracking()
            .Where(o => optionIds.Contains(o.Id))
            .OrderByDescending(o => o.Priority).ThenBy(o => o.Id)
            .Select(o => new { o.Id, o.Name, o.ProductName, o.CashPrice, o.UnitCost })
            .ToListAsync(ct);

        var rows = await db.SpecialOfferStores.AsNoTracking()
            .Include(s => s.Store)
            .Where(s => currentOptions.Contains(s.SpecialOfferId))
            .ToListAsync(ct);
        var live = await db.SpecialOfferCoupons.AsNoTracking()
            .Where(c => currentOptions.Contains(c.SpecialOfferId)
                     && c.Status == "Issued" && (c.ExpiresAt == null || c.ExpiresAt > now))
            .GroupBy(c => new { c.SpecialOfferId, c.StoreId })
            .Select(g => new { g.Key.SpecialOfferId, g.Key.StoreId, Count = g.Count() })
            .ToListAsync(ct);

        bool AvailableNow(SpecialOfferStore row) => IsIssuable(
            row.IsActive, row.RedeemedCount,
            live.FirstOrDefault(l => l.SpecialOfferId == row.SpecialOfferId && l.StoreId == row.StoreId)?.Count ?? 0,
            row.EffectiveMaxIssued);

        var cycles = coupons.GroupBy(c => c.CycleKey).Select(g => new
        {
            StoreId = g.First().StoreId,
            MemberId = g.First().MemberId,
            Outcome = CycleOutcome(g),
            Chosen = g.FirstOrDefault(c => c.Status == "Used"),
            Offered = g.Select(c => c.OfferId).Distinct().ToList(),
            FullChoice = currentOptions.Count > 0 && currentOptions.All(id => g.Any(c => c.OfferId == id))
        }).ToList();

        var used = cycles.Where(c => c.Chosen is not null).Select(c => c.Chosen!).ToList();
        var cash = used.Sum(c => c.Cash);
        var cost = used.Sum(c => c.UnitCost ?? 0m);
        var costUnknown = used.Count(c => c.UnitCost is null);
        var usedCycles = cycles.Count(c => c.Outcome == "Used");
        var expiredCycles = cycles.Count(c => c.Outcome == "Expired");
        var fullChoice = cycles.Count(c => c.FullChoice);
        var stockLeft = rows.Where(r => r.IsActive).Sum(r => Math.Max(0, r.Allocation - r.RedeemedCount));

        var totals = new SpecialOfferPackageReportTotalsDto(
            cycles.Count,
            usedCycles,
            expiredCycles,
            cycles.Count(c => c.Outcome == "LostToOtherOffer"),
            cycles.Count(c => c.Outcome == "Voided"),
            cycles.Count(c => c.Outcome == "Open"),
            TakeUpPercent(usedCycles, expiredCycles),
            fullChoice,
            cycles.Count == 0 ? null : Math.Round(fullChoice * 100m / cycles.Count, 1),
            cycles.Where(c => c.Outcome == "Used").Select(c => c.MemberId).Distinct().Count(),
            cash,
            cost,
            costUnknown,
            NetOfferCost(cost, cash, costUnknown),
            stockLeft);

        var options = offers.Select(o =>
        {
            var chosen = used.Where(c => c.OfferId == o.Id).ToList();
            var optionRows = rows.Where(r => r.SpecialOfferId == o.Id).ToList();
            return new SpecialOfferPackageOptionReportDto(
                o.Id, o.Name, o.ProductName, o.CashPrice, o.UnitCost,
                Offered: cycles.Count(c => c.Offered.Contains(o.Id)),
                Chosen: chosen.Count,
                ChoiceSharePercent: usedCycles == 0 ? null : Math.Round(chosen.Count * 100m / usedCycles, 1),
                CashCollected: chosen.Sum(c => c.Cash),
                ProductCost: chosen.Sum(c => c.UnitCost ?? 0m),
                CostUnknownCount: chosen.Count(c => c.UnitCost is null),
                StockLeft: optionRows.Where(r => r.IsActive).Sum(r => Math.Max(0, r.Allocation - r.RedeemedCount)),
                StationsUnavailableNow: optionRows.Count(r => !AvailableNow(r)),
                IsCurrentOption: currentOptions.Contains(o.Id));
        }).ToList();

        var stations = rows.Select(r => r.StoreId)
            .Union(cycles.Select(c => c.StoreId))
            .Distinct()
            .Select(storeId =>
            {
                var here = cycles.Where(c => c.StoreId == storeId).ToList();
                var hereUsed = here.Count(c => c.Outcome == "Used");
                var stationRows = rows.Where(r => r.StoreId == storeId).ToList();
                return new SpecialOfferPackageStationReportDto(
                    storeId,
                    stationRows.FirstOrDefault()?.Store?.BusinessName ?? $"#{storeId}",
                    here.Count,
                    hereUsed,
                    here.Count(c => c.FullChoice),
                    TakeUpPercent(hereUsed, here.Count(c => c.Outcome == "Expired")),
                    OptionsUnavailableNow: currentOptions.Count(id =>
                        stationRows.FirstOrDefault(r => r.SpecialOfferId == id) is not { } row || !AvailableNow(row)));
            })
            .OrderBy(s => s.StoreName)
            .ToList();

        return new SpecialOfferPackageReportDto(
            package.Id, package.Name,
            ComputeStatus(package.IsActive, package.ValidFrom, package.ValidTo, stockLeft, now),
            package.IsActive, package.ValidFrom, package.ValidTo,
            range.From, range.To, totals, options, stations);
    }

    /// <summary>
    /// Outcome of one qualifying purchase of a package, first match wins: Used (an option was
    /// picked), LostToOtherOffer (a competing non-package offer from the same purchase was
    /// picked), Open (an option can still be picked), Expired, Voided (reversed/cancelled).
    /// </summary>
    private static string CycleOutcome(IEnumerable<PackageCouponRow> cycle)
        => PurchaseOutcome(cycle.Select(c => (c.Status, c.CancelReason, c.Overdue)));

    /// <summary>
    /// Outcome of one qualifying purchase, first match wins. Shared with campaign evidence
    /// so a package purchase is counted once, the same way the package report counts it.
    /// </summary>
    public static string PurchaseOutcome(IEnumerable<(string Status, string? CancelReason, bool Overdue)> coupons)
    {
        var statuses = coupons.Select(c => (Status: EffectiveStatus(c.Status, c.Overdue), c.CancelReason)).ToList();
        if (statuses.Count == 0) return "Voided";
        if (statuses.Any(s => s.Status == "Used")) return "Used";
        if (statuses.Any(s => s.Status == "Cancelled" && s.CancelReason == "SiblingUsed")) return "LostToOtherOffer";
        if (statuses.Any(s => s.Status == "Issued")) return "Open";
        if (statuses.Any(s => s.Status == "Expired")) return "Expired";
        return "Voided";
    }

    /// <summary>
    /// What the offer cost the company: product cost minus cash collected.
    /// Null when any used purchase has no unit cost — never a partial figure.
    /// </summary>
    public static decimal? NetOfferCost(decimal productCost, decimal cashCollected, int costUnknown)
        => costUnknown > 0 ? null : productCost - cashCollected;

    /// <summary>
    /// Whether a qualifying purchase at this station would offer the option right now:
    /// switched on and below the soft issue cap. Mirrors the issuing engine's check.
    /// </summary>
    public static bool IsIssuable(bool isActive, int redeemedCount, int liveIssued, int effectiveMaxIssued)
        => isActive && redeemedCount + liveIssued < effectiveMaxIssued;

    private sealed record PackageCouponRow(
        string CycleKey, int OfferId, int StoreId, int MemberId, string Status, string? CancelReason,
        bool Overdue, decimal Cash, decimal? UnitCost);

    private static async Task<List<SpecialOfferDailyPointDto>> BuildDailyAsync(
        IQueryable<SpecialOfferCoupon> scope, IQueryable<SpecialOfferCoupon> usedInRange,
        SpecialOfferReportRange range, CancellationToken ct)
    {
        // Day boundaries are Greek local midnight, which SQL cannot group by portably — the
        // single-offer, bounded range keeps these timestamp lists small enough to bucket here.
        var issuedAt = await scope
            .Where(c => c.IssuedAt >= range.StartUtc && c.IssuedAt < range.EndUtc)
            .Select(c => c.IssuedAt)
            .ToListAsync(ct);
        var usedAt = await usedInRange.Select(c => c.UsedAt).ToListAsync(ct);

        var issuedByDay = issuedAt
            .GroupBy(ReceiptTime.GetAthensDate)
            .ToDictionary(g => g.Key, g => g.Count());
        var usedByDay = usedAt
            .Where(u => u.HasValue)
            .GroupBy(u => ReceiptTime.GetAthensDate(u!.Value))
            .ToDictionary(g => g.Key, g => g.Count());

        var result = new List<SpecialOfferDailyPointDto>(range.Days);
        for (var day = range.From; day <= range.To; day = day.AddDays(1))
        {
            result.Add(new SpecialOfferDailyPointDto(
                day,
                issuedByDay.GetValueOrDefault(day),
                usedByDay.GetValueOrDefault(day)));
        }
        return result;
    }

    private async Task<List<SpecialOfferStoreReportDto>> BuildStoreRowsAsync(
        IQueryable<SpecialOfferCoupon> scope, List<CohortRow> cohort, List<UsedRow> used,
        List<StockRow> stock, CancellationToken ct)
    {
        var lastUsed = await scope
            .Where(c => c.Status == "Used" && c.UsedAt != null)
            .GroupBy(c => c.StoreId)
            .Select(g => new { StoreId = g.Key, Last = g.Max(c => c.UsedAt) })
            .ToDictionaryAsync(x => x.StoreId, x => x.Last, ct);

        // A store can have coupons but no participation row any more (removed from the offer);
        // it still belongs in the breakdown so per-store figures add up to the totals.
        var storeIds = stock.Select(s => s.StoreId)
            .Concat(cohort.Select(c => c.StoreId))
            .Concat(used.Select(u => u.StoreId))
            .Distinct()
            .ToList();
        var missingIds = storeIds.Where(id => stock.All(s => s.StoreId != id)).ToList();
        var missingNames = missingIds.Count == 0
            ? new Dictionary<int, string>()
            : await db.Stores.AsNoTracking()
                .Where(s => missingIds.Contains(s.Id))
                .ToDictionaryAsync(s => s.Id, s => s.BusinessName, ct);

        return storeIds.Select(id =>
        {
            var s = stock.FirstOrDefault(x => x.StoreId == id);
            var counts = CohortCounts.From(cohort.Where(c => c.StoreId == id));
            var remaining = s is null ? 0 : Math.Max(0, s.Allocation - s.Redeemed);
            var isActive = s?.IsActive ?? false;

            return new SpecialOfferStoreReportDto(
                id,
                s?.StoreName ?? missingNames.GetValueOrDefault(id) ?? $"#{id}",
                isActive,
                Allocation: s?.Allocation ?? 0,
                Redeemed: s?.Redeemed ?? 0,
                remaining,
                Issued: counts.Issued,
                Used: used.Where(u => u.StoreId == id).Sum(u => u.Count),
                TakeUpPercent(counts.CohortUsed, counts.Expired),
                lastUsed.GetValueOrDefault(id),
                IsLowStock: isActive && remaining <= LowStockThreshold);
        })
        .OrderBy(r => r.StoreName)
        .ToList();
    }

    private async Task<List<SpecialOfferCashierReportDto>> BuildCashierRowsAsync(
        IQueryable<SpecialOfferCoupon> usedInRange, CancellationToken ct)
    {
        var counts = await usedInRange
            .GroupBy(c => c.RedeemedByUserId)
            .Select(g => new { UserId = g.Key, Count = g.Count() })
            .ToListAsync(ct);
        if (counts.Count == 0) return [];

        var ids = counts.Where(c => c.UserId != null).Select(c => c.UserId!).ToList();
        var users = await db.Users.AsNoTracking()
            .Where(u => ids.Contains(u.Id))
            .Select(u => new { u.Id, u.FirstName, u.LastName, u.UserName })
            .ToDictionaryAsync(u => u.Id, ct);

        return counts
            .Select(c =>
            {
                var name = string.Empty;
                if (c.UserId is not null && users.TryGetValue(c.UserId, out var u))
                    name = JoinName(u.FirstName, u.LastName) ?? u.UserName ?? string.Empty;
                return new SpecialOfferCashierReportDto(c.UserId, name, c.Count);
            })
            .OrderByDescending(c => c.Used)
            .ToList();
    }

    // ── Coupon search / export ───────────────────────────────────────────────────

    public async Task<PagedResult<SpecialOfferCouponSearchRowDto>> SearchCouponsAsync(
        int companyId, SpecialOfferCouponSearchFilter filter, SpecialOfferReportRange range,
        int page, int pageSize, CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = pageSize < 1 ? DefaultPageSize : Math.Min(pageSize, MaxPageSize);

        var query = BuildSearchQuery(companyId, filter, range, NowUtc);
        var total = await query.CountAsync(ct);
        var rows = await ProjectRowsAsync(
            Order(query, filter).Skip((page - 1) * pageSize).Take(pageSize), NowUtc, ct);

        return new PagedResult<SpecialOfferCouponSearchRowDto>(rows, total, page, pageSize);
    }

    public async Task<SpecialOfferCouponExportResult> ExportCouponsAsync(
        int companyId, SpecialOfferCouponSearchFilter filter, SpecialOfferReportRange range,
        string? userId, string? ipAddress, CancellationToken ct = default)
    {
        var now = NowUtc;
        var query = BuildSearchQuery(companyId, filter, range, now);

        var total = await query.CountAsync(ct);
        if (total > ExportMaxRows)
        {
            return new SpecialOfferCouponExportResult(null, total,
                $"The filter matches {total:N0} coupons; exports are limited to {ExportMaxRows:N0}. Narrow the filter and try again.");
        }

        var rows = await ProjectRowsAsync(Order(query, filter), now, ct);

        // Exported member data (names, full mobile numbers) leaves the platform, so every
        // export is evidenced. AuditSaveChangesInterceptor does not record inserts, so the
        // row is written explicitly.
        db.AuditLogs.Add(new AuditLog
        {
            CompanyId = companyId,
            UserId = userId,
            Action = "Export",
            EntityName = nameof(SpecialOfferCoupon),
            EntityId = filter.OfferId?.ToString(),
            NewValues = JsonSerializer.Serialize(new
            {
                Filter = filter,
                Range = new { range.From, range.To },
                RowCount = rows.Count
            }),
            IpAddress = ipAddress,
            CreatedAt = now
        });
        await db.SaveChangesAsync(ct);

        return new SpecialOfferCouponExportResult(rows, total, null);
    }

    private IQueryable<SpecialOfferCoupon> BuildSearchQuery(
        int companyId, SpecialOfferCouponSearchFilter filter, SpecialOfferReportRange range, DateTime now)
    {
        var query = CouponScope(companyId, filter.OfferId, filter.StoreId);

        query = filter.DateField == "Used"
            ? query.Where(c => c.UsedAt >= range.StartUtc && c.UsedAt < range.EndUtc)
            : query.Where(c => c.IssuedAt >= range.StartUtc && c.IssuedAt < range.EndUtc);

        // Status filters use the effective status so they agree with the report's figures.
        query = filter.Status switch
        {
            "Used" => query.Where(c => c.Status == "Used"),
            "Cancelled" => query.Where(c => c.Status == "Cancelled"),
            "Issued" => query.Where(c => c.Status == "Issued"
                && !((c.ExpiresAt != null && c.ExpiresAt <= now) || (c.Offer.ValidTo != null && c.Offer.ValidTo < now))),
            "Expired" => query.Where(c => c.Status == "Expired"
                || (c.Status == "Issued"
                    && ((c.ExpiresAt != null && c.ExpiresAt <= now) || (c.Offer.ValidTo != null && c.Offer.ValidTo < now)))),
            _ => query
        };

        if (!string.IsNullOrWhiteSpace(filter.CancelReason))
            query = query.Where(c => c.CancelReason == filter.CancelReason);

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim();
            var lower = term.ToLower();
            query = query.Where(c => c.Member.MobileNumber.Contains(term)
                                  || (c.Member.LastName != null && c.Member.LastName.ToLower().Contains(lower))
                                  || c.QualifyingReceiptId == term);
        }

        return query;
    }

    private static IQueryable<SpecialOfferCoupon> Order(
        IQueryable<SpecialOfferCoupon> query, SpecialOfferCouponSearchFilter filter)
        => filter.DateField == "Used"
            ? query.OrderByDescending(c => c.UsedAt).ThenByDescending(c => c.Id)
            : query.OrderByDescending(c => c.IssuedAt).ThenByDescending(c => c.Id);

    private static async Task<List<SpecialOfferCouponSearchRowDto>> ProjectRowsAsync(
        IQueryable<SpecialOfferCoupon> query, DateTime now, CancellationToken ct)
    {
        var raw = await query
            .Select(c => new
            {
                c.Id,
                c.SpecialOfferId,
                OfferName = c.Offer.Name,
                c.ProductNameSnapshot,
                c.CashPriceSnapshot,
                c.Status,
                c.CancelReason,
                Overdue = (c.ExpiresAt != null && c.ExpiresAt <= now) || (c.Offer.ValidTo != null && c.Offer.ValidTo < now),
                c.IssuedAt,
                c.UsedAt,
                c.ExpiresAt,
                c.StoreId,
                StoreName = c.Store.BusinessName,
                c.MemberId,
                MemberFirstName = c.Member.FirstName,
                MemberLastName = c.Member.LastName,
                c.Member.MobileNumber,
                CashierFirstName = c.RedeemedBy != null ? c.RedeemedBy.FirstName : null,
                CashierLastName = c.RedeemedBy != null ? c.RedeemedBy.LastName : null,
                CashierUserName = c.RedeemedBy != null ? c.RedeemedBy.UserName : null,
                c.QualifyingReceiptId
            })
            .ToListAsync(ct);

        return raw.Select(r =>
        {
            var deleted = IsDeletedMember(r.MobileNumber);
            return new SpecialOfferCouponSearchRowDto(
                r.Id, r.SpecialOfferId, r.OfferName, r.ProductNameSnapshot, r.CashPriceSnapshot,
                EffectiveStatus(r.Status, r.Overdue), r.CancelReason,
                r.IssuedAt, r.UsedAt, r.ExpiresAt,
                r.StoreId, r.StoreName,
                r.MemberId,
                deleted ? null : JoinName(r.MemberFirstName, r.MemberLastName),
                deleted ? null : r.MobileNumber,
                deleted,
                JoinName(r.CashierFirstName, r.CashierLastName) ?? r.CashierUserName,
                r.QualifyingReceiptId);
        }).ToList();
    }

    // ── Shared loading ───────────────────────────────────────────────────────────

    private IQueryable<SpecialOfferCoupon> CouponScope(int companyId, int? offerId, int? storeId)
    {
        var query = db.SpecialOfferCoupons.AsNoTracking().Where(c => c.Offer.CompanyId == companyId);
        if (offerId.HasValue) query = query.Where(c => c.SpecialOfferId == offerId.Value);
        if (storeId.HasValue) query = query.Where(c => c.StoreId == storeId.Value);
        return query;
    }

    /// <summary>Coupons issued in the range, grouped down to the fields that decide their outcome.</summary>
    private static Task<List<CohortRow>> LoadCohortAsync(
        IQueryable<SpecialOfferCoupon> scope, SpecialOfferReportRange range, DateTime now, CancellationToken ct)
        => scope
            .Where(c => c.IssuedAt >= range.StartUtc && c.IssuedAt < range.EndUtc)
            .GroupBy(c => new
            {
                c.SpecialOfferId,
                c.StoreId,
                c.Status,
                c.CancelReason,
                Overdue = (c.ExpiresAt != null && c.ExpiresAt <= now) || (c.Offer.ValidTo != null && c.Offer.ValidTo < now)
            })
            .Select(g => new CohortRow(
                g.Key.SpecialOfferId, g.Key.StoreId, g.Key.Status, g.Key.CancelReason, g.Key.Overdue, g.Count()))
            .ToListAsync(ct);

    /// <summary>Coupons used in [startUtc, endUtc), grouped by offer and store.</summary>
    private static Task<List<UsedRow>> LoadUsedAsync(
        IQueryable<SpecialOfferCoupon> scope, DateTime startUtc, DateTime endUtc, CancellationToken ct)
        => scope
            .Where(c => c.Status == "Used" && c.UsedAt >= startUtc && c.UsedAt < endUtc)
            .GroupBy(c => new { c.SpecialOfferId, c.StoreId })
            .Select(g => new UsedRow(
                g.Key.SpecialOfferId, g.Key.StoreId, g.Count(), g.Sum(c => c.CashPriceSnapshot),
                g.Sum(c => c.UnitCostSnapshot ?? 0m), g.Count(c => c.UnitCostSnapshot == null)))
            .ToListAsync(ct);

    private Task<List<StockRow>> LoadStockAsync(int companyId, int? offerId, int? storeId, CancellationToken ct)
    {
        var query = db.SpecialOfferStores.AsNoTracking().Where(s => s.Offer.CompanyId == companyId);
        if (offerId.HasValue) query = query.Where(s => s.SpecialOfferId == offerId.Value);
        if (storeId.HasValue) query = query.Where(s => s.StoreId == storeId.Value);

        return query
            .Select(s => new StockRow(
                s.SpecialOfferId, s.StoreId, s.Store.BusinessName, s.Allocation, s.RedeemedCount, s.IsActive))
            .ToListAsync(ct);
    }

    // ── Metric definitions (pure) ────────────────────────────────────────────────

    /// <summary>
    /// Offer status, first match wins: Inactive (switched off by the operator), Scheduled
    /// (window not started), Ended (window passed), OutOfStock (no active store has stock), Live.
    /// </summary>
    public static string ComputeStatus(bool isActive, DateTime? validFrom, DateTime? validTo, int stockLeft, DateTime nowUtc)
    {
        if (!isActive) return "Inactive";
        if (validFrom.HasValue && validFrom.Value > nowUtc) return "Scheduled";
        if (validTo.HasValue && validTo.Value < nowUtc) return "Ended";
        if (stockLeft <= 0) return "OutOfStock";
        return "Live";
    }

    /// <summary>
    /// Used ÷ (Used + Expired) over coupons whose outcome is known. Still-open, picked-another
    /// and voided coupons are excluded. null below <see cref="MinResolvedForTakeUp"/> outcomes.
    /// </summary>
    public static decimal? TakeUpPercent(int cohortUsed, int expired)
    {
        var resolved = cohortUsed + expired;
        if (resolved < MinResolvedForTakeUp) return null;
        return Math.Round(cohortUsed * 100m / resolved, 1);
    }

    /// <summary>
    /// Days the remaining stock lasts at the average daily use of the last
    /// <see cref="CoverWindowDays"/> days. null when there were fewer than
    /// <see cref="MinUsesForCover"/> uses — too little signal to project.
    /// </summary>
    public static int? DaysOfCover(int stockLeft, int recentUses)
    {
        if (recentUses < MinUsesForCover) return null;
        var perDay = recentUses / (double)CoverWindowDays;
        return (int)Math.Floor(stockLeft / perDay);
    }

    /// <summary>
    /// The status a coupon is reported with: an Issued coupon past its expiry is dead (the
    /// engine never offers it again) even before the hourly expiry job flips it.
    /// </summary>
    public static string EffectiveStatus(string status, bool overdue)
        => status == "Issued" && overdue ? "Expired" : status;

    public static bool IsDeletedMember(string? mobileNumber)
        => mobileNumber is not null && mobileNumber.StartsWith("DELETED-", StringComparison.Ordinal);

    private static SpecialOfferReportTotalsDto BuildTotals(
        CohortCounts cohort, int used, decimal cashCollected, int uniqueMembers,
        IReadOnlyCollection<StockRow> stock, int recentUses, decimal productCost = 0, int costUnknown = 0)
    {
        var active = stock.Where(s => s.IsActive).ToList();
        var stockLeft = active.Sum(s => Math.Max(0, s.Allocation - s.Redeemed));

        return new SpecialOfferReportTotalsDto(
            cohort.Issued,
            used,
            cohort.CohortUsed,
            cohort.Expired,
            cohort.PickedAnother,
            cohort.Voided,
            cohort.StillOpen,
            TakeUpPercent(cohort.CohortUsed, cohort.Expired),
            uniqueMembers,
            cashCollected,
            stockLeft,
            DaysOfCover(stockLeft, recentUses),
            IsLowStock: active.Any(s => Math.Max(0, s.Allocation - s.Redeemed) <= LowStockThreshold),
            ProductCost: productCost,
            CostUnknownCount: costUnknown);
    }

    private static string? JoinName(string? first, string? last)
    {
        var name = $"{first} {last}".Trim();
        return name.Length == 0 ? null : name;
    }

    private sealed record CohortRow(int OfferId, int StoreId, string Status, string? CancelReason, bool Overdue, int Count);

    private sealed record UsedRow(int OfferId, int StoreId, int Count, decimal Cash, decimal Cost = 0, int CostUnknown = 0);

    private sealed record StockRow(int OfferId, int StoreId, string StoreName, int Allocation, int Redeemed, bool IsActive);

    /// <summary>Outcome buckets of a cohort of issued coupons.</summary>
    private readonly record struct CohortCounts(
        int Issued, int CohortUsed, int Expired, int PickedAnother, int Voided, int StillOpen)
    {
        public static CohortCounts From(IEnumerable<CohortRow> rows)
        {
            int issued = 0, used = 0, expired = 0, picked = 0, voided = 0, open = 0;
            foreach (var r in rows)
            {
                issued += r.Count;
                switch (EffectiveStatus(r.Status, r.Overdue))
                {
                    case "Used": used += r.Count; break;
                    case "Expired": expired += r.Count; break;
                    case "Issued": open += r.Count; break;
                    // A member choosing a sibling product is a normal outcome, not a loss.
                    case "Cancelled" when r.CancelReason == "SiblingUsed": picked += r.Count; break;
                    // Receipt reversals and admin cancellations: excluded from every rate.
                    default: voided += r.Count; break;
                }
            }
            return new CohortCounts(issued, used, expired, picked, voided, open);
        }
    }
}
