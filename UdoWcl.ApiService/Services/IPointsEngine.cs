using UdoWcl.ApiService.DTOs;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Services;

public interface IPointsEngine
{
    /// <summary>
    /// Evaluates all matching PointsRules for a receipt and awards points to the member.
    /// Returns the number of points awarded (0 if no matching rule).
    /// Does NOT call SaveChangesAsync — the caller must save (and should do so inside a
    /// transaction together with the related Receipt) so the receipt/points award is atomic.
    /// </summary>
    /// <param name="storeId">
    /// Receipt store. When set, rules that exclude this store are skipped so a lower-priority
    /// rule can match. Null keeps the previous behaviour and ignores exclusions.
    /// </param>
    Task<int> EarnAsync(int companyId, int memberId, string receiptId,
                        decimal totalValue, double litres, int? productCategoryId,
                        int? memberCategoryId, string? fuelCode = null, int? storeId = null,
                        CancellationToken ct = default);

    /// <summary>
    /// Redeems a RewardType for a member. Creates a Redemption record and a PointsRedeemed
    /// MemberTransaction. Returns the new RedemptionDto or an error string.
    /// </summary>
    Task<(bool success, string? error, RedemptionDto? redemption)> RedeemAsync(
        int companyId, CreateRedemptionRequest request, string? operatorUserId,
        CancellationToken ct = default);

    /// <summary>Marks an issued redemption as Used at a store.</summary>
    Task<(bool success, string? error)> UseRedemptionAsync(
        int companyId, int redemptionId, int storeId, string operatorUserId,
        CancellationToken ct = default);

    /// <summary>
    /// Starts the OTP-confirmed redemption flow for a tiered coupon (RewardType.RewardKind ==
    /// "Coupon" &amp;&amp; MemberCategoryId != null). Validates eligibility (same checks as RedeemAsync,
    /// minus the actual deduction), sends an OTP, and records an immutable RedemptionConfirmation
    /// evidence row snapshotting the member's mobile/name/points-before. Does not deduct points or
    /// create a Redemption.
    /// </summary>
    Task<(bool success, string? error, ChallengeRedemptionResponse? data)> ChallengeRedemptionAsync(
        int companyId, ChallengeRedemptionRequest request, CancellationToken ct = default);

    /// <summary>
    /// Completes a challenged tiered-coupon redemption: atomically consumes the OTP tied to the
    /// RedemptionConfirmation's mobile number, then performs the actual redemption (points
    /// deduction + Redemption row) and stamps the RedemptionConfirmation as Confirmed with
    /// PointsAfter/ConfirmedAt/RedemptionId.
    /// </summary>
    Task<(bool success, string? error, RedemptionDto? redemption)> ConfirmRedemptionAsync(
        int companyId, ConfirmRedemptionRequest request, string? operatorUserId,
        CancellationToken ct = default);

    /// <summary>
    /// Re-evaluates the member's tier based on current points.
    /// Call after any operation that changes LifeTimePoints outside EarnAsync.
    /// When <paramref name="forceEvaluate"/> is <c>true</c> the AutoUpgradeTier flag on the
    /// scheme is ignored — use this for manual adjustments and welcome bonuses so that tier
    /// is always kept consistent regardless of the scheme setting.
    /// When the tier actually changes, a <see cref="MemberTierHistory"/> row is written stamped
    /// with <paramref name="reason"/> so the movement stays reconstructable later.
    /// </summary>
    Task CheckTierAsync(Member member, RewardScheme? scheme,
        bool forceEvaluate = false, string reason = "AutomaticEvaluation", CancellationToken ct = default);

    /// <summary>
    /// Schedules a PointsExpiry record for the given member if the active scheme
    /// has an expiry policy. Safe to call for any earn source (birthday, manual, etc.).
    /// Does NOT call SaveChangesAsync — caller is responsible.
    /// </summary>
    Task ScheduleExpiryAsync(int memberId, int companyId, int points, CancellationToken ct = default);

    /// <summary>
    /// Single authoritative primitive for mutating a member's point balance. All flows that
    /// award or deduct points (earning, welcome bonus, birthday bonus, manual adjustments,
    /// expiry) must go through this method instead of touching
    /// <see cref="Member.TotalUsablePoints"/>/<see cref="Member.LifeTimePoints"/> directly, so
    /// balance mutation and the corresponding <see cref="MemberTransaction"/> audit record
    /// always stay in sync.
    /// Does NOT call SaveChangesAsync — the caller is responsible for committing.
    /// </summary>
    /// <param name="member">The member whose balance is being changed (must be tracked by the DbContext).</param>
    /// <param name="delta">
    /// Points to apply. Positive increases <see cref="Member.TotalUsablePoints"/> and
    /// <see cref="Member.LifeTimePoints"/>. Negative decreases <see cref="Member.TotalUsablePoints"/>
    /// and consumes the member's open <see cref="PointsExpiry"/> lots soonest-expiring first
    /// (<see cref="PointsExpiry.RemainingPoints"/>), so expiry never removes points already spent.
    /// Ignored (recomputed) when <paramref name="isExpiry"/> is <c>true</c>.
    /// </param>
    /// <param name="transactionKind">e.g. "PointsEarned", "WelcomeBonus", "BirthdayBonus", "ManualAdjustment", "PointsRedeemed", "PointsExpired".</param>
    /// <param name="isExpiry">
    /// When <c>true</c>, treats <paramref name="delta"/> as the (positive) amount of points expiring:
    /// deduction is clamped to the member's current usable balance and
    /// <see cref="Member.ExpiredPoints"/> is incremented accordingly.
    /// </param>
    /// <param name="scheduleExpiry">When <c>true</c> and the applied delta is positive, schedules a <see cref="PointsExpiry"/> via <see cref="ScheduleExpiryAsync"/>.</param>
    /// <param name="scheme">The company's active <see cref="RewardScheme"/>, used for expiry scheduling and tier evaluation. Pass <c>null</c> to have it looked up automatically.</param>
    /// <param name="evaluateTier">When <c>true</c>, re-evaluates the member's tier via <see cref="CheckTierAsync"/> after the balance change.</param>
    /// <param name="forceTierEvaluate">Forwarded to <see cref="CheckTierAsync"/> when <paramref name="evaluateTier"/> is <c>true</c>.</param>
    /// <returns>The <see cref="MemberTransaction"/> that was added to the context (not yet saved).</returns>
    Task<MemberTransaction> ApplyDeltaAsync(
        Member member,
        int delta,
        string transactionKind,
        string? notes = null,
        string? receiptId = null,
        int? pointsRuleId = null,
        int? rewardTypeId = null,
        string? createdByUserId = null,
        decimal? value = null,
        bool isExpiry = false,
        bool scheduleExpiry = false,
        RewardScheme? scheme = null,
        bool evaluateTier = true,
        bool forceTierEvaluate = false,
        CancellationToken ct = default);
}
