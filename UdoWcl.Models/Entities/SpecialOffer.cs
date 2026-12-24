using UdoWcl.Models.Entities.Base;

namespace UdoWcl.Models.Entities;

/// <summary>
/// A conditional, store-limited cash offer (e.g. "buy 30+ litres, then you may buy
/// product X for €2 in the shop"). Distinct from <see cref="RewardType"/> (points
/// catalog) and <see cref="Promotion"/> (non-transactional home-screen card).
///
/// A qualifying receipt opens a "cycle" for the member at the fuelling store and
/// issues one <see cref="SpecialOfferCoupon"/> per matching offer. The member picks
/// exactly one at POS; siblings are cancelled. Same-store only: a coupon may only be
/// used at the store that sold the qualifying fuel.
/// </summary>
public class SpecialOffer : BaseEntity
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public string Name { get; set; } = null!;
    public string? Description { get; set; }

    /// <summary>Product handed over at POS. Snapshotted onto each coupon at issue.</summary>
    public string ProductName { get; set; } = null!;
    public string? ProductDescription { get; set; }

    /// <summary>Cash amount (euros) the member pays at POS. Snapshotted onto each coupon.</summary>
    public decimal CashPrice { get; set; }

    /// <summary>
    /// What one unit of the product costs the company (euros). Operator-only, never sent to the
    /// app. Snapshotted onto each coupon at issue. null = unknown (reported as such, never as €0).
    /// </summary>
    public decimal? UnitCost { get; set; }

    /// <summary>
    /// Choice package this offer is an option of. When set, the trigger, fuel codes, window, tier,
    /// active flag and per-member limits are owned by the package and must not be edited here.
    /// </summary>
    public int? PackageId { get; set; }

    /// <summary>MinLitres | MinSpend</summary>
    public string TriggerType { get; set; } = "MinLitres";

    /// <summary>Threshold on a single receipt, e.g. 30 (litres) or 50 (euros).</summary>
    public decimal TriggerThreshold { get; set; }

    /// <summary>Higher priority is listed first at POS when several offers match.</summary>
    public int Priority { get; set; } = 0;

    /// <summary>Lifetime cap on uses of this offer per member. null = unlimited.</summary>
    public int? MaxUsesEver { get; set; }

    /// <summary>Allowed uses per member within <see cref="UsesPerWindowDays"/>. null = unlimited.</summary>
    public int? UsesPerWindowCount { get; set; }

    /// <summary>Rolling window length in days for <see cref="UsesPerWindowCount"/>.</summary>
    public int? UsesPerWindowDays { get; set; }

    /// <summary>Lifetime cap on how many coupons may be issued to a member. null = unlimited.</summary>
    public int? MaxIssuesEver { get; set; }

    /// <summary>null = available to all tiers</summary>
    public int? MemberCategoryId { get; set; }

    /// <summary>Full-size image for the offer detail view.</summary>
    public string? ImageUrl { get; set; }

    /// <summary>Thumbnail (list/home cards); falls back to <see cref="ImageUrl"/>.</summary>
    public string? ThumbnailUrl { get; set; }

    public string? TermsAndConditions { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>Offer window start (UTC). null = no lower bound.</summary>
    public DateTime? ValidFrom { get; set; }

    /// <summary>Offer window end (UTC). Unused coupons cannot outlive this. null = open-ended.</summary>
    public DateTime? ValidTo { get; set; }

    /// <summary>
    /// Hours an issued coupon stays usable, capped by <see cref="ValidTo"/>. Applied when the
    /// coupon is issued (snapshotted into its ExpiresAt), so changing it never touches coupons
    /// already issued. null = coupons last until <see cref="ValidTo"/>.
    /// </summary>
    public int? CouponValidHours { get; set; }

    /// <summary>PostgreSQL system column (xmin) used as an optimistic concurrency token.</summary>
    public uint Version { get; set; }

    public Company Company { get; set; } = null!;
    public MemberCategory? MemberCategory { get; set; }
    public SpecialOfferPackage? Package { get; set; }

    /// <summary>Fuel code restrictions. Empty = applies to all fuel types.</summary>
    public ICollection<SpecialOfferFuelCode> FuelCodes { get; set; } = [];

    /// <summary>Participating stores and their stock. No row = store does not participate.</summary>
    public ICollection<SpecialOfferStore> Stores { get; set; } = [];

    public ICollection<SpecialOfferCoupon> Coupons { get; set; } = [];
}
