namespace UdoWcl.Models.Entities;

/// <summary>
/// Add-only link from a coupon to the single campaign that unambiguously matches it.
/// Coupon rows are never updated (they carry a row version used by the cashier).
/// A coupon that matches more than one campaign is left unlinked.
/// </summary>
public class CampaignCouponLink
{
    public int Id { get; set; }
    public int CampaignId { get; set; }
    public int SpecialOfferCouponId { get; set; }
    public DateTime LinkedAt { get; set; }

    public Campaign Campaign { get; set; } = null!;
    public SpecialOfferCoupon Coupon { get; set; } = null!;
}
