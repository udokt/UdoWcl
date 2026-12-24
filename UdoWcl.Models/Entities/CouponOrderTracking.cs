namespace UdoWcl.Models.Entities;

/// <summary>
/// Tracks the physical order details for a coupon that belongs to a tiered reward (present/gift).
/// Primary key is the unique CouponCode of the Redemption.
/// </summary>
public class CouponOrderTracking
{
    /// <summary>Coupon code — PK and FK to Redemption.CouponCode.</summary>
    public string CouponCode { get; set; } = null!;

    /// <summary>Name of the shop / supplier where the present was ordered from.</summary>
    public string? ShopName { get; set; }

    /// <summary>Date the shop informed us the item was shipped.</summary>
    public DateTime? ShippingDate { get; set; }

    /// <summary>Cost of the present (€).</summary>
    public decimal? Price { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }

    public Redemption Redemption { get; set; } = null!;
}
