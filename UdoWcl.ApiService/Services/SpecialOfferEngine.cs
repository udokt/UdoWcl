using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.DTOs;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Services;

/// <summary>
/// Authoritative implementation of the special-offer lifecycle.
///
/// Issue: a qualifying receipt opens a cycle and issues one coupon per matching offer.
/// Use:   the member picks exactly one at POS; siblings are cancelled and the store's
///        stock is decremented under optimistic concurrency.
///
/// Same-store only: a coupon is usable only at the store that sold the qualifying fuel.
/// </summary>
public class SpecialOfferEngine(AppDbContext db, IIdempotencyService idempotency)
    : ISpecialOfferEngine
{
    private const string IdempotencyScope = "SpecialOfferCouponUse";

    // Near-miss discovery: only receipts from the last N days count, and only when the member
    // fell short of the threshold by at most this fraction (25%).
    private const int NearMissWindowDays = 7;
    private const decimal NearMissMarginFraction = 0.25m;

    private static string BuildCycleKey(int memberId, int storeId, string receiptId)
        => $"{memberId}:{storeId}:{receiptId}";

    // ── Issue ────────────────────────────────────────────────────────────────────────

    public async Task<int> EvaluateForReceiptAsync(int companyId, int memberId, string receiptId,
        int storeId, decimal totalValue, double litres, int? memberCategoryId,
        string? fuelCode = null, DateTime? purchasedAtUtc = null, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var qualifyAt = purchasedAtUtc ?? now;
        var mustBeOpenAt = qualifyAt > now ? qualifyAt : now;

        // Issue idempotency: if this receipt already produced coupons (e.g. an AADE retry or a
        // re-scan), never open a second cycle for it.
        var alreadyEvaluated = await db.SpecialOfferCoupons
            .AnyAsync(c => c.QualifyingReceiptId == receiptId, ct);
        if (alreadyEvaluated) return 0;

        // Cycle guard. A cycle is the set of coupons sharing a CycleKey; it stays open while at
        // least one of its coupons is still live (Issued and not past ExpiresAt). While a cycle
        // is open, further qualifying receipts do nothing — only a fresh purchase after the
        // cycle closes may open a new one. Closing is lazy: an all-expired cycle simply stops
        // matching this predicate, so no background sweep is required for correctness.
        var hasOpenCycle = await db.SpecialOfferCoupons
            .AnyAsync(c => c.MemberId == memberId
                        && c.StoreId == storeId
                        && c.Status == "Issued"
                        && (c.ExpiresAt == null || c.ExpiresAt > now), ct);
        if (hasOpenCycle) return 0;

        // Candidate offers: active, in window at purchase time and still open now, tier-eligible,
        // and participating at this store.
        var candidates = await db.SpecialOffers
            .Include(o => o.FuelCodes)
            .Where(o => o.CompanyId == companyId
                     && o.IsActive
                     && (o.ValidFrom == null || o.ValidFrom <= qualifyAt)
                     && (o.ValidTo == null || o.ValidTo >= mustBeOpenAt)
                     && (o.MemberCategoryId == null || o.MemberCategoryId == memberCategoryId)
                     && o.Stores.Any(s => s.StoreId == storeId && s.IsActive))
            .OrderByDescending(o => o.Priority)
            .ThenBy(o => o.Id)
            .ToListAsync(ct);

        if (candidates.Count == 0) return 0;

        var offerIds = candidates.Select(o => o.Id).ToList();

        var storeRows = await db.SpecialOfferStores
            .Where(s => s.StoreId == storeId && offerIds.Contains(s.SpecialOfferId))
            .ToDictionaryAsync(s => s.SpecialOfferId, ct);

        // Live-issued counts are derived from the coupon table rather than stored, so that
        // expired and cancelled coupons stop counting toward the soft cap. A stored counter
        // would only ever grow and would eventually freeze issuing at a busy station.
        var liveIssued = await db.SpecialOfferCoupons
            .Where(c => c.StoreId == storeId
                     && offerIds.Contains(c.SpecialOfferId)
                     && c.Status == "Issued"
                     && (c.ExpiresAt == null || c.ExpiresAt > now))
            .GroupBy(c => c.SpecialOfferId)
            .Select(g => new { OfferId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.OfferId, x => x.Count, ct);

        var cycleKey = BuildCycleKey(memberId, storeId, receiptId);
        var issued = 0;

        foreach (var offer in candidates)
        {
            if (!MatchesTrigger(offer, totalValue, litres, fuelCode)) continue;
            if (!storeRows.TryGetValue(offer.Id, out var storeRow)) continue;

            // Soft cap at issue: deliberate over-issue is allowed up to the buffer, so some
            // members may arrive to a sold-out counter, but issuing is never unbounded.
            liveIssued.TryGetValue(offer.Id, out var live);
            if (storeRow.RedeemedCount + live >= storeRow.EffectiveMaxIssued) continue;

            if (!await MemberCapsAllowAsync(offer, memberId, now, ct)) continue;

            db.SpecialOfferCoupons.Add(new SpecialOfferCoupon
            {
                SpecialOfferId      = offer.Id,
                MemberId            = memberId,
                StoreId             = storeId,
                QualifyingReceiptId = receiptId,
                CycleKey            = cycleKey,
                ProductNameSnapshot = offer.ProductName,
                CashPriceSnapshot   = offer.CashPrice,
                UnitCostSnapshot    = offer.UnitCost,
                SpecialOfferPackageId = offer.PackageId,
                Status              = "Issued",
                IssuedAt            = now,
                ExpiresAt           = CouponExpiry(offer.ValidTo, offer.CouponValidHours, now)
            });

            issued++;
        }

        // If every matching offer was capped out we deliberately issue nothing at all,
        // so an empty cycle can never exist.
        return issued;
    }

    /// <summary>
    /// A coupon expires <paramref name="validHours"/> after issue, but never after the offer ends.
    /// Without hours it lasts until the offer ends (null = never).
    /// </summary>
    public static DateTime? CouponExpiry(DateTime? validTo, int? validHours, DateTime issuedAtUtc)
    {
        if (validHours is not { } hours) return validTo;
        var byHours = issuedAtUtc.AddHours(hours);
        return validTo is { } end && end < byHours ? end : byHours;
    }

    private static bool MatchesTrigger(SpecialOffer offer, decimal totalValue, double litres,
        string? fuelCode)
    {
        if (!FuelMatches(offer, fuelCode)) return false;

        // Qualification is always on this single receipt, never a rolling total.
        return offer.TriggerType switch
        {
            "MinLitres" => (decimal)litres >= offer.TriggerThreshold,
            "MinSpend"  => totalValue >= offer.TriggerThreshold,
            _           => false
        };
    }

    /// <summary>
    /// Fuel-code restriction check. No rows on the offer = applies to all fuel types.
    /// </summary>
    private static bool FuelMatches(SpecialOffer offer, string? fuelCode)
    {
        if (offer.FuelCodes.Count == 0) return true;
        if (string.IsNullOrWhiteSpace(fuelCode)) return false;
        return offer.FuelCodes.Any(f =>
            string.Equals(f.FuelCode, fuelCode, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Caps are counted on uses, except MaxIssuesEver which counts coupons ever handed out.
    /// Cooldown therefore starts at use: walking away without buying does not burn the
    /// "x per n days" budget, expiry merely ends the cycle.
    ///
    /// For an option of a choice package the caps belong to the package: uses of any option
    /// count, and MaxIssuesEver counts qualifying purchases (cycles), not option coupons.
    /// Coupons added earlier in the same evaluation are not saved yet, so every option of one
    /// purchase gets the same decision.
    /// </summary>
    private async Task<bool> MemberCapsAllowAsync(SpecialOffer offer, int memberId, DateTime now,
        CancellationToken ct)
    {
        var packageId = offer.PackageId;
        var scope = packageId is { } pkg
            ? db.SpecialOfferCoupons.Where(c => c.MemberId == memberId
                && (c.Offer.PackageId == pkg || c.SpecialOfferPackageId == pkg))
            : db.SpecialOfferCoupons.Where(c => c.MemberId == memberId && c.SpecialOfferId == offer.Id);

        if (offer.MaxUsesEver is { } maxUses)
        {
            var uses = await scope.CountAsync(c => c.Status == "Used", ct);
            if (uses >= maxUses) return false;
        }

        if (offer.UsesPerWindowCount is { } windowCount && offer.UsesPerWindowDays is { } windowDays)
        {
            var since = now.AddDays(-windowDays);
            var recentUses = await scope.CountAsync(c => c.Status == "Used" && c.UsedAt >= since, ct);
            if (recentUses >= windowCount) return false;
        }

        if (offer.MaxIssuesEver is { } maxIssues)
        {
            var issues = packageId is null
                ? await scope.CountAsync(ct)
                : await scope.Select(c => c.CycleKey).Distinct().CountAsync(ct);
            if (issues >= maxIssues) return false;
        }

        return true;
    }

    // ── POS read ─────────────────────────────────────────────────────────────────────

    public async Task<SpecialOfferCycleDto?> GetOpenCycleAsync(int companyId, int memberId,
        int storeId, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;

        var live = await db.SpecialOfferCoupons
            .Include(c => c.Offer)
            .Where(c => c.MemberId == memberId
                     && c.StoreId == storeId
                     && c.Status == "Issued"
                     && c.Offer.CompanyId == companyId
                     && c.Offer.IsActive
                     && (c.ExpiresAt == null || c.ExpiresAt > now))
            .OrderByDescending(c => c.Offer.Priority)
            .ThenBy(c => c.Id)
            .ToListAsync(ct);

        if (live.Count == 0) return null;

        // Should a member somehow hold coupons from more than one cycle, the newest wins.
        var cycleKey = live
            .OrderByDescending(c => c.IssuedAt)
            .Select(c => c.CycleKey)
            .First();

        var options = live.Where(c => c.CycleKey == cycleKey).ToList();
        var offerIds = options.Select(c => c.SpecialOfferId).ToList();

        var stock = await db.SpecialOfferStores
            .Where(s => s.StoreId == storeId && offerIds.Contains(s.SpecialOfferId))
            .ToDictionaryAsync(s => s.SpecialOfferId, s => s.Allocation - s.RedeemedCount, ct);

        var dtos = options.Select(c =>
        {
            var remaining = stock.TryGetValue(c.SpecialOfferId, out var r) ? r : 0;
            return MapCoupon(c, remaining);
        }).ToList();

        var first = options[0];
        return new SpecialOfferCycleDto(
            CycleKey:            cycleKey,
            MemberId:            memberId,
            StoreId:             storeId,
            QualifyingReceiptId: first.QualifyingReceiptId,
            IssuedAt:            options.Min(c => c.IssuedAt),
            ExpiresAt:           options.Min(c => c.ExpiresAt),
            Options:             dtos);
    }

    // ── Member read (store-agnostic) ────────────────────────────────────────────────────────

    public async Task<IReadOnlyList<MemberSpecialOfferCycleDto>> GetMyOpenCyclesAsync(
        int companyId, int memberId, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;

        // Same liveness predicate as GetOpenCycleAsync, but not narrowed to a single store.
        var live = await db.SpecialOfferCoupons
            .Include(c => c.Offer)
            .Include(c => c.Store)
            .Where(c => c.MemberId == memberId
                     && c.Status == "Issued"
                     && c.Offer.CompanyId == companyId
                     && c.Offer.IsActive
                     && (c.ExpiresAt == null || c.ExpiresAt > now))
            .OrderByDescending(c => c.Offer.Priority)
            .ThenBy(c => c.Id)
            .ToListAsync(ct);

        if (live.Count == 0) return [];

        var offerIds = live.Select(c => c.SpecialOfferId).Distinct().ToList();
        var storeIds = live.Select(c => c.StoreId).Distinct().ToList();

        var stockRows = await db.SpecialOfferStores
            .Where(s => storeIds.Contains(s.StoreId) && offerIds.Contains(s.SpecialOfferId))
            .Select(s => new { s.StoreId, s.SpecialOfferId, Remaining = s.Allocation - s.RedeemedCount })
            .ToListAsync(ct);

        var stock = stockRows.ToDictionary(s => (s.StoreId, s.SpecialOfferId), s => s.Remaining);

        var result = new List<MemberSpecialOfferCycleDto>();

        foreach (var byStore in live.GroupBy(c => c.StoreId))
        {
            // Should coupons from more than one cycle exist at a store, the newest wins —
            // mirrors GetOpenCycleAsync so POS and the app never disagree.
            var cycleKey = byStore
                .OrderByDescending(c => c.IssuedAt)
                .Select(c => c.CycleKey)
                .First();

            var options = byStore.Where(c => c.CycleKey == cycleKey).ToList();

            var dtos = options.Select(c =>
            {
                var remaining = stock.TryGetValue((c.StoreId, c.SpecialOfferId), out var r) ? r : 0;
                return MapCoupon(c, remaining);
            }).ToList();

            var store = options[0].Store;

            result.Add(new MemberSpecialOfferCycleDto(
                CycleKey:     cycleKey,
                StoreId:      byStore.Key,
                StoreName:    store.BusinessName,
                StoreAddress: $"{store.Address}, {store.City}",
                IssuedAt:     options.Min(c => c.IssuedAt),
                ExpiresAt:    options.Min(c => c.ExpiresAt),
                Options:      dtos));
        }

        // Soonest deadline first — that is the one the member must act on.
        return result
            .OrderBy(c => c.ExpiresAt ?? DateTime.MaxValue)
            .ThenByDescending(c => c.IssuedAt)
            .ToList();
    }

    // ── Member read (discovery: available offers + near-miss) ─────────────────────────────

    public async Task<IReadOnlyList<MemberSpecialOfferSummaryDto>> GetAvailableOffersAsync(
        int companyId, int memberId, int? storeId = null, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;

        // Home (no store scope): only offers the member can unlock at a store they have actually
        // fuelled at before. The store/map surface is scoped to one store and is not restricted.
        HashSet<int>? visitedStoreIds = null;
        if (storeId is null)
        {
            visitedStoreIds = (await db.Receipts
                .Where(r => r.MemberId == memberId && r.Store.CompanyId == companyId)
                .Select(r => r.StoreId)
                .Distinct()
                .ToListAsync(ct))
                .ToHashSet();

            if (visitedStoreIds.Count == 0) return [];
        }

        var memberCategoryId = await db.Members
            .Where(m => m.Id == memberId && m.CompanyId == companyId)
            .Select(m => m.CategoryId)
            .FirstOrDefaultAsync(ct);

        // Active, in-window, tier-eligible offers that participate in at least one live store
        // (optionally narrowed to a single store for the store/map detail surface).
        var candidates = await db.SpecialOffers
            .Include(o => o.Stores)
            .Where(o => o.CompanyId == companyId
                     && o.IsActive
                     && (o.ValidFrom == null || o.ValidFrom <= now)
                     && (o.ValidTo == null || o.ValidTo >= now)
                     && (o.MemberCategoryId == null || o.MemberCategoryId == memberCategoryId)
                     && o.Stores.Any(s => s.IsActive
                                       && (storeId == null || s.StoreId == storeId)))
            .OrderByDescending(o => o.Priority)
            .ThenBy(o => o.Id)
            .ToListAsync(ct);

        if (candidates.Count == 0) return [];

        var offerIds = candidates.Select(o => o.Id).ToList();

        // Remaining stock per (store, offer) so an offer with no stock anywhere is hidden.
        var stockRows = (await db.SpecialOfferStores
            .Where(s => s.IsActive
                     && offerIds.Contains(s.SpecialOfferId)
                     && (storeId == null || s.StoreId == storeId))
            .Select(s => new { s.StoreId, s.SpecialOfferId, s.Allocation, s.RedeemedCount })
            .ToListAsync(ct))
            .Select(s => new { s.StoreId, s.SpecialOfferId, Remaining = s.Allocation - s.RedeemedCount })
            .ToList();

        // Store names only needed when scoped to a single store.
        string? scopedStoreName = null;
        if (storeId is { } sid)
        {
            scopedStoreName = await db.Stores
                .Where(s => s.Id == sid)
                .Select(s => s.BusinessName)
                .FirstOrDefaultAsync(ct);
        }

        var result = new List<MemberSpecialOfferSummaryDto>();

        foreach (var offer in candidates)
        {
            var offerStock = stockRows.Where(s => s.SpecialOfferId == offer.Id).ToList();
            var storesWithStock = offerStock.Where(s => s.Remaining > 0).ToList();
            if (storesWithStock.Count == 0) continue;

            if (visitedStoreIds is not null
                && !storesWithStock.Any(s => visitedStoreIds.Contains(s.StoreId))) continue;

            if (!await MemberCapsAllowAsync(offer, memberId, now, ct)) continue;

            result.Add(new MemberSpecialOfferSummaryDto(
                Id:                 offer.Id,
                Name:               offer.Name,
                Description:        offer.Description,
                ProductName:        offer.ProductName,
                ProductDescription: offer.ProductDescription,
                CashPrice:          offer.CashPrice,
                TriggerType:        offer.TriggerType,
                TriggerThreshold:   offer.TriggerThreshold,
                StoreCount:         storesWithStock.Count,
                StoreId:            storeId,
                StoreName:          storeId is null ? null : scopedStoreName,
                ValidTo:            offer.ValidTo,
                ImageUrl:           offer.ImageUrl,
                ThumbnailUrl:       offer.ThumbnailUrl,
                TermsAndConditions: offer.TermsAndConditions));
        }

        return result;
    }

    public async Task<IReadOnlyList<SpecialOfferNearMissDto>> GetNearMissAsync(
        int companyId, int memberId, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var since = now.AddDays(-NearMissWindowDays);

        var memberCategoryId = await db.Members
            .Where(m => m.Id == memberId && m.CompanyId == companyId)
            .Select(m => m.CategoryId)
            .FirstOrDefaultAsync(ct);

        // The member's recent receipts, newest first — the source of "you almost qualified".
        var recentReceipts = await db.Receipts
            .Where(r => r.MemberId == memberId
                     && r.Store.CompanyId == companyId
                     && r.CreatedAt >= since)
            .OrderByDescending(r => r.CreatedAt)
            .Select(r => new { r.StoreId, r.TotalValue, r.Litres, r.FuelCode })
            .ToListAsync(ct);

        if (recentReceipts.Count == 0) return [];

        var candidates = await db.SpecialOffers
            .Include(o => o.FuelCodes)
            .Include(o => o.Stores)
            .Where(o => o.CompanyId == companyId
                     && o.IsActive
                     && (o.ValidFrom == null || o.ValidFrom <= now)
                     && (o.ValidTo == null || o.ValidTo >= now)
                     && (o.MemberCategoryId == null || o.MemberCategoryId == memberCategoryId))
            .OrderByDescending(o => o.Priority)
            .ThenBy(o => o.Id)
            .ToListAsync(ct);

        if (candidates.Count == 0) return [];

        var result = new List<SpecialOfferNearMissDto>();
        var seen = new HashSet<int>();

        foreach (var offer in candidates)
        {
            if (offer.TriggerThreshold <= 0) continue;

            foreach (var receipt in recentReceipts)
            {
                // Must be a participating store and a matching fuel type, but below threshold.
                if (!offer.Stores.Any(s => s.IsActive && s.StoreId == receipt.StoreId)) continue;
                if (!FuelMatches(offer, receipt.FuelCode)) continue;

                var achieved = offer.TriggerType switch
                {
                    "MinLitres" => (decimal)receipt.Litres,
                    "MinSpend"  => (decimal)receipt.TotalValue,
                    _           => -1m
                };
                if (achieved < 0) continue;

                var shortfall = offer.TriggerThreshold - achieved;
                // Below threshold, and within the near-miss margin (default 25%).
                if (shortfall <= 0) continue;
                if (shortfall > offer.TriggerThreshold * NearMissMarginFraction) continue;

                if (!seen.Add(offer.Id)) break;

                result.Add(new SpecialOfferNearMissDto(
                    OfferId:          offer.Id,
                    Name:             offer.Name,
                    ProductName:      offer.ProductName,
                    CashPrice:        offer.CashPrice,
                    TriggerType:      offer.TriggerType,
                    TriggerThreshold: offer.TriggerThreshold,
                    Achieved:         achieved,
                    Shortfall:        shortfall,
                    ImageUrl:         offer.ImageUrl,
                    ThumbnailUrl:     offer.ThumbnailUrl));
                break;
            }
        }

        return result
            .OrderBy(r => r.Shortfall)
            .ToList();
    }

    // ── Use ─────────────

    public async Task<(bool success, string? error, SpecialOfferCouponDto? coupon)> UseCouponAsync(
        int companyId, int couponId, UseSpecialOfferCouponRequest request, string cashierUserId,
        CancellationToken ct = default)
    {
        // Retry once on a concurrency conflict (another cashier changed the stock row between
        // our read and write) by re-running the whole check-and-use sequence on fresh data.
        const int maxAttempts = 2;
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            var (result, isConflict) = await TryUseCouponAsync(
                companyId, couponId, request, cashierUserId, ct);
            if (!isConflict || attempt == maxAttempts)
                return result;
        }

        return (false, "ConcurrencyConflict", null);
    }

    private async Task<((bool success, string? error, SpecialOfferCouponDto? coupon) result, bool isConflict)>
        TryUseCouponAsync(int companyId, int couponId, UseSpecialOfferCouponRequest request,
            string cashierUserId, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        var coupon = await db.SpecialOfferCoupons
            .Include(c => c.Offer)
            .FirstOrDefaultAsync(c => c.Id == couponId && c.Offer.CompanyId == companyId, ct);

        if (coupon is null) return NotConflict((false, "CouponNotFound", null));

        // Same-store only: the coupon must be used where the qualifying fuel was sold.
        if (coupon.StoreId != request.StoreId)
            return NotConflict((false, "WrongStore", null));

        if (coupon.Status == "Used")
        {
            // Replaying the same POS request is a success, not a double-consume.
            return coupon.IdempotencyRef == request.IdempotencyKey
                ? NotConflict((true, null, MapCoupon(coupon, 0)))
                : NotConflict((false, "CouponAlreadyUsed", null));
        }

        if (coupon.Status != "Issued")
            return NotConflict((false, "CouponNotUsable", null));

        var now = DateTime.UtcNow;
        if (coupon.ExpiresAt is { } expiresAt && expiresAt <= now)
            return NotConflict((false, "CouponExpired", null));

        // The offer window is a second, independent clock — a coupon can never outlive its offer.
        if (coupon.Offer.ValidTo is { } validTo && validTo < now)
            return NotConflict((false, "OfferEnded", null));

        var storeRow = await db.SpecialOfferStores
            .FirstOrDefaultAsync(s => s.SpecialOfferId == coupon.SpecialOfferId
                                   && s.StoreId == coupon.StoreId, ct);

        if (storeRow is null || !storeRow.IsActive)
            return NotConflict((false, "StoreNotParticipating", null));

        // Hard cap at use. Because issuing deliberately over-issues, arriving to a sold-out
        // counter is an expected outcome; the cycle stays open so the member may pick another
        // still-in-stock option from the same choice set.
        if (storeRow.RedeemedCount >= storeRow.Allocation)
            return NotConflict((false, "OutOfStock", null));

        storeRow.RedeemedCount++;

        coupon.Status           = "Used";
        coupon.UsedAt           = now;
        coupon.RedeemedByUserId = cashierUserId;
        coupon.IdempotencyRef   = request.IdempotencyKey;

        // Using one coupon closes the cycle: every sibling from the same qualifying receipt
        // becomes unusable. This is the only positive close path.
        var siblings = await db.SpecialOfferCoupons
            .Where(c => c.CycleKey == coupon.CycleKey && c.Id != coupon.Id && c.Status == "Issued")
            .ToListAsync(ct);

        foreach (var sibling in siblings)
        {
            sibling.Status       = "Cancelled";
            sibling.CancelReason = "SiblingUsed";
        }

        var dto = MapCoupon(coupon, storeRow.Allocation - storeRow.RedeemedCount);

        idempotency.AddToContext(new IdempotencyKey
        {
            Scope              = IdempotencyScope,
            Key                = request.IdempotencyKey,
            CompanyId          = companyId,
            MemberId           = coupon.MemberId,
            ResponseStatusCode = 200,
            ResponsePayload    = JsonSerializer.Serialize(dto)
        });

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(ct);
            // Another cashier took the unit we were about to sell — re-run against fresh data.
            foreach (var entry in db.ChangeTracker.Entries().ToList())
                entry.State = EntityState.Detached;
            return ((false, "ConcurrencyConflict", null), true);
        }
        catch (DbUpdateException ex)
        {
            var msg = ex.InnerException?.Message ?? ex.Message;
            if (msg.Contains("duplicate key") || msg.Contains("23505"))
            {
                await transaction.RollbackAsync(ct);
                // A concurrent request with the same idempotency key already committed;
                // replay its outcome rather than surfacing a generic failure.
                var winner = await idempotency.GetAsync(IdempotencyScope, request.IdempotencyKey);
                if (winner?.ResponsePayload is not null && winner.BelongsTo(companyId))
                {
                    var cached = JsonSerializer.Deserialize<SpecialOfferCouponDto>(winner.ResponsePayload);
                    return ((cached is not null, cached is null ? "ConcurrentDuplicateKey" : null, cached), false);
                }
                return ((false, "ConcurrentDuplicateKey", null), false);
            }
            throw;
        }

        await transaction.CommitAsync(ct);
        return ((true, null, dto), false);
    }

    // ── Receipt reversal ─────────────────────────────────────────────────────────────

    public async Task<int> CancelForReversedReceiptAsync(string receiptId,
        CancellationToken ct = default)
    {
        var coupons = await db.SpecialOfferCoupons
            .Where(c => c.QualifyingReceiptId == receiptId && c.Status == "Issued")
            .ToListAsync(ct);

        foreach (var coupon in coupons)
        {
            coupon.Status       = "Cancelled";
            coupon.CancelReason = "ReceiptReversed";
        }

        // Already-used coupons are left untouched: the product has physically changed hands.
        return coupons.Count;
    }

    // ── Helpers ──────────────────────────────────────────────────────────────────────

    private static ((bool, string?, SpecialOfferCouponDto?), bool) NotConflict(
        (bool success, string? error, SpecialOfferCouponDto? coupon) result)
        => (result, false);

    private static SpecialOfferCouponDto MapCoupon(SpecialOfferCoupon c, int remainingStock)
        => new(
            Id:                  c.Id,
            SpecialOfferId:      c.SpecialOfferId,
            OfferName:           c.Offer?.Name ?? string.Empty,
            MemberId:            c.MemberId,
            StoreId:             c.StoreId,
            QualifyingReceiptId: c.QualifyingReceiptId,
            CycleKey:            c.CycleKey,
            ProductName:         c.ProductNameSnapshot,
            CashPrice:           c.CashPriceSnapshot,
            Status:              c.Status,
            CancelReason:        c.CancelReason,
            IssuedAt:            c.IssuedAt,
            ExpiresAt:           c.ExpiresAt,
            UsedAt:              c.UsedAt,
            RemainingStock:      remainingStock,
            IsRedeemable:        c.Status == "Issued"
                                 && remainingStock > 0
                                 && (c.ExpiresAt == null || c.ExpiresAt > DateTime.UtcNow),
            ImageUrl:            c.Offer?.ImageUrl,
            ThumbnailUrl:        c.Offer?.ThumbnailUrl,
            Description:         c.Offer?.Description,
            ProductDescription:  c.Offer?.ProductDescription);
}
