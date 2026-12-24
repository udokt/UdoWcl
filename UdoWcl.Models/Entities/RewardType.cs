using UdoWcl.Models.Entities.Base;

namespace UdoWcl.Models.Entities;

public class RewardType : BaseEntity
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public string Name { get; set; } = null!;
    public string? Description { get; set; }
    public int PointsCost { get; set; }
    public decimal Value { get; set; }
    /// <summary>
    /// For "for all" cost-shared rewards (e.g. fuel discount): the petroleum company's
    /// own funded share of the reward value, in euros (e.g. €2 of a €4 discount).
    /// Drives the real cost-per-point used by the campaign ROI / EuroPerPoint blend.
    /// null = not a cost-shared reward.
    /// </summary>
    public decimal? FundedCost { get; set; }
    /// <summary>
    /// For tiered gift/present rewards funded 100% by the company: the estimated
    /// purchase (landed) cost per unit, in euros. Used before the actual shipped
    /// cost is recorded on CouponOrderTracking.Price. null = no estimate.
    /// </summary>
    public decimal? EstimatedCost { get; set; }
    public string? SvgIcon { get; set; }
    /// <summary>null = available to all tiers</summary>
    public int? MemberCategoryId { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime? ValidFrom { get; set; }
    public DateTime? ValidTo { get; set; }
    /// <summary>Discount | Coupon | Gift | FreeProduct | Cashback</summary>
    public string RewardKind { get; set; } = "Discount";
    public string? TermsAndConditions { get; set; }
    /// <summary>null = unlimited redemptions per member.</summary>
    public int? MaxRedemptionsPerMember { get; set; }
    /// <summary>Maximum number of times this reward type can be issued to the same member within a rolling 24-hour window. null = unlimited.</summary>
    public int? MaxIssuedPerMember { get; set; }
    /// <summary>Full URL of the catalog card image.</summary>
    public string? ImageUrl { get; set; }
    /// <summary>URL of the thumbnail image (200×200 px) for list/homepage cards.</summary>
    public string? ThumbnailUrl { get; set; }
    /// <summary>One-line tagline shown under the title in the catalog card.</summary>
    public string? ShortDescription { get; set; }
    /// <summary>Optional overlay chip text, e.g. "NEW", "HOT", "LIMITED".</summary>
    public string? BadgeLabel { get; set; }
    /// <summary>When true and MemberCategoryId is set, an SMS is sent to the member upon redemption.</summary>
    public bool SendSmsOnRedemption { get; set; } = false;

    public Company Company { get; set; } = null!;
    public MemberCategory? MemberCategory { get; set; }
    public ICollection<MemberTransaction> Transactions { get; set; } = [];
    public ICollection<Redemption> Redemptions { get; set; } = [];
}
