using UdoWcl.Models.Entities.Base;

namespace UdoWcl.Models.Entities;

/// <summary>Records a single redemption event when a member spends points for a reward.</summary>
public class Redemption : BaseEntity
{
    public int Id { get; set; }
    public int MemberId { get; set; }
    public int RewardTypeId { get; set; }
    /// <summary>FK to the MemberTransaction of kind PointsRedeemed.</summary>
    public int MemberTransactionId { get; set; }
    public int PointsSpent { get; set; }
    public decimal Value { get; set; }

    /// <summary>
    /// Snapshot of RewardType.FundedCost at the moment of redemption. Later edits to the
    /// RewardType (e.g. changing the funded/estimated cost) must never retroactively change
    /// the cost of a past redemption — campaign ROI / loyalty-cost reporting must read these
    /// snapshot columns, not RewardType directly. null = reward wasn't cost-shared at the time.
    /// </summary>
    public decimal? FundedCost { get; set; }
    /// <summary>Snapshot of RewardType.EstimatedCost at the moment of redemption. See <see cref="FundedCost"/>.</summary>
    public decimal? EstimatedCost { get; set; }

    /// <summary>Pending | Issued | Used | Expired | Cancelled</summary>
    public string Status { get; set; } = "Pending";

    /// <summary>Auto-generated coupon/voucher code when RewardKind = Coupon.</summary>
    public string? CouponCode { get; set; }
    public DateTime? IssuedAt  { get; set; }
    public DateTime? UsedAt    { get; set; }
    public DateTime? ExpiresAt { get; set; }

    /// <summary>Store where the reward was physically used.</summary>
    public int?    RedeemedAtStoreId  { get; set; }
    public string? RedeemedByUserId   { get; set; }

    public Member              Member          { get; set; } = null!;
    public RewardType          RewardType      { get; set; } = null!;
    public MemberTransaction   Transaction     { get; set; } = null!;
    public Store?              RedeemedAtStore { get; set; }
    public AppUser?            RedeemedBy      { get; set; }
    public CouponOrderTracking? OrderTracking  { get; set; }
}
