using UdoWcl.Models.Entities.Base;

namespace UdoWcl.Models.Entities;

/// <summary>
/// A single issued right to buy the offer's product for cash at the store that sold
/// the qualifying fuel (same-store only).
///
/// Coupons sharing a <see cref="CycleKey"/> form one "cycle": the member picks exactly
/// one at POS. Using it marks the chosen coupon Used and its siblings
/// Cancelled(SiblingUsed). A cycle closes on use, or passively once every coupon in it
/// has expired — the next qualifying receipt may then open a fresh cycle.
/// Offer terms are snapshotted at issue so later admin edits never alter a live coupon.
/// </summary>
public class SpecialOfferCoupon : BaseEntity
{
    public int Id { get; set; }
    public int SpecialOfferId { get; set; }
    public int MemberId { get; set; }

    /// <summary>Store that sold the qualifying fuel and where the coupon must be used.</summary>
    public int StoreId { get; set; }

    /// <summary>The receipt that opened this cycle. Audit + issue idempotency.</summary>
    public string QualifyingReceiptId { get; set; } = null!;

    /// <summary>"{MemberId}:{StoreId}:{ReceiptId}" — groups sibling coupons of one cycle.</summary>
    public string CycleKey { get; set; } = null!;

    /// <summary>Product name copied from the offer at issue time.</summary>
    public string ProductNameSnapshot { get; set; } = null!;

    /// <summary>Cash price (euros) copied from the offer at issue time.</summary>
    public decimal CashPriceSnapshot { get; set; }

    /// <summary>Offer unit cost (euros) copied at issue time. null = cost was unknown.</summary>
    public decimal? UnitCostSnapshot { get; set; }

    /// <summary>
    /// Choice package the offer belonged to at issue time. Package reports and campaign
    /// measurement use this snapshot, so later regrouping never rewrites history.
    /// </summary>
    public int? SpecialOfferPackageId { get; set; }

    /// <summary>Issued | Used | Cancelled | Expired</summary>
    public string Status { get; set; } = "Issued";

    /// <summary>SiblingUsed | ReceiptReversed | AdminCancelled</summary>
    public string? CancelReason { get; set; }

    public DateTime IssuedAt { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Offer window end (<see cref="SpecialOffer.ValidTo"/>) snapshotted at issue.
    /// null = no date expiry; the coupon still becomes unusable when the store is out of stock.
    /// </summary>
    public DateTime? ExpiresAt { get; set; }

    public DateTime? UsedAt { get; set; }

    /// <summary>Cashier (AppUser) who handed over the product and took the cash.</summary>
    public string? RedeemedByUserId { get; set; }

    /// <summary>Idempotency key of the POS use request that consumed this coupon.</summary>
    public string? IdempotencyRef { get; set; }

    /// <summary>PostgreSQL system column (xmin) — guards the Issued -> Used transition.</summary>
    public uint Version { get; set; }

    public SpecialOffer Offer { get; set; } = null!;
    public Member Member { get; set; } = null!;
    public Store Store { get; set; } = null!;
    public Receipt QualifyingReceipt { get; set; } = null!;
    public AppUser? RedeemedBy { get; set; }
}
