using UdoWcl.ApiService.DTOs;

namespace UdoWcl.ApiService.Services;

public interface ISpecialOfferEngine
{
    /// <summary>
    /// Evaluates every active special offer against a freshly persisted receipt and issues
    /// one coupon per matching offer, opening a "cycle" for the member at that store.
    ///
    /// Does NOT call SaveChangesAsync — the caller must save (inside the same transaction as
    /// the Receipt) so the receipt and the issued coupons commit atomically. This mirrors
    /// <see cref="IPointsEngine.EarnAsync"/>.
    ///
    /// No-ops when the member already has a live cycle at that store, when the store does not
    /// participate, when caps or the per-store soft cap are exhausted, or when the receipt has
    /// already been evaluated (issue idempotency).
    ///
    /// <paramref name="purchasedAtUtc"/> is set for receipts evaluated after the fact (AADE retry):
    /// the purchase must fall inside the offer window AND the offer must still be open now, so no
    /// coupon is issued already expired. Cycle, stock and member caps are always checked live.
    /// Null means a live scan — the window is checked against now.
    /// </summary>
    Task<int> EvaluateForReceiptAsync(int companyId, int memberId, string receiptId,
        int storeId, decimal totalValue, double litres, int? memberCategoryId,
        string? fuelCode = null, DateTime? purchasedAtUtc = null, CancellationToken ct = default);

    /// <summary>
    /// Returns the member's open cycle at a store (the coupons they may choose between),
    /// or null when there is none.
    /// </summary>
    Task<SpecialOfferCycleDto?> GetOpenCycleAsync(int companyId, int memberId, int storeId,
        CancellationToken ct = default);

    /// <summary>
    /// Returns every open cycle the member currently holds, across all stores, for member-facing
    /// clients (the mobile app) which have no store context. Normally zero or one, but a list is
    /// returned so the contract stays correct if live coupons exist at more than one store.
    /// </summary>
    Task<IReadOnlyList<MemberSpecialOfferCycleDto>> GetMyOpenCyclesAsync(int companyId,
        int memberId, CancellationToken ct = default);

    /// <summary>
    /// Discovery read: the special offers a member could still unlock right now, so the app can
    /// surface them before a qualifying scan. Filters to active, in-window, tier-eligible offers
    /// that have at least one participating store with remaining stock and are within the member's
    /// usage caps. When <paramref name="storeId"/> is supplied the result is scoped to that store.
    /// When it is null (Home), an offer is returned only if the member has at least one receipt,
    /// of any age, from an active participating store that still has stock.
    /// </summary>
    Task<IReadOnlyList<MemberSpecialOfferSummaryDto>> GetAvailableOffersAsync(int companyId,
        int memberId, int? storeId = null, CancellationToken ct = default);

    /// <summary>
    /// "You almost qualified" teasers: for the member's recent qualifying-type receipts, finds
    /// active offers whose threshold was just missed (shortfall within a small margin) so the app
    /// can nudge the member to earn a little more. Returns an empty list when nothing is close.
    /// </summary>
    Task<IReadOnlyList<SpecialOfferNearMissDto>> GetNearMissAsync(int companyId, int memberId,
        CancellationToken ct = default);

    /// <summary>
    /// Consumes one coupon at POS: marks it Used, cancels its siblings, and decrements the
    /// store's stock under an explicit transaction with optimistic concurrency.
    /// Same-store only — the coupon must belong to <paramref name="storeId"/>.
    /// </summary>
    Task<(bool success, string? error, SpecialOfferCouponDto? coupon)> UseCouponAsync(
        int companyId, int couponId, UseSpecialOfferCouponRequest request, string cashierUserId,
        CancellationToken ct = default);

    /// <summary>
    /// Cancels still-Issued coupons that were opened by a receipt which has been reversed.
    /// Does NOT call SaveChangesAsync.
    /// </summary>
    Task<int> CancelForReversedReceiptAsync(string receiptId, CancellationToken ct = default);
}
