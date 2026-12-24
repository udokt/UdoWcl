using UdoWcl.Models.Entities.Base;

namespace UdoWcl.Models.Entities;

/// <summary>
/// Participation of a single store in a <see cref="SpecialOffer"/>, plus that store's
/// own stock of the offered product. No row for a store = the store does not
/// participate: fuelling there never issues coupons for this offer.
///
/// Two caps apply:
/// <list type="bullet">
/// <item>Hard cap at use — <see cref="RedeemedCount"/> may never exceed <see cref="Allocation"/>.</item>
/// <item>Soft cap at issue — stop issuing when (RedeemedCount + currently-live Issued coupons)
/// reaches <see cref="EffectiveMaxIssued"/>. Expired/cancelled coupons must not count,
/// so the live figure is derived from the coupon table rather than stored here.</item>
/// </list>
/// </summary>
public class SpecialOfferStore : BaseEntity
{
    public int Id { get; set; }
    public int SpecialOfferId { get; set; }
    public int StoreId { get; set; }

    /// <summary>Units of the product this store can actually hand over (hard cap at use).</summary>
    public int Allocation { get; set; }

    /// <summary>Units already handed over at POS.</summary>
    public int RedeemedCount { get; set; }

    /// <summary>Explicit soft cap on issuing. null = Allocation + <see cref="IssueBuffer"/>.</summary>
    public int? MaxIssued { get; set; }

    /// <summary>Deliberate over-issue allowance when <see cref="MaxIssued"/> is null.</summary>
    public int IssueBuffer { get; set; } = 0;

    public bool IsActive { get; set; } = true;

    /// <summary>PostgreSQL system column (xmin) — guards the stock decrement at use.</summary>
    public uint Version { get; set; }

    public SpecialOffer Offer { get; set; } = null!;
    public Store Store { get; set; } = null!;

    /// <summary>Resolved soft cap used by the issue path.</summary>
    public int EffectiveMaxIssued => MaxIssued ?? Allocation + IssueBuffer;

    /// <summary>Units still available to hand over at POS.</summary>
    public int RemainingStock => Allocation - RedeemedCount;
}
