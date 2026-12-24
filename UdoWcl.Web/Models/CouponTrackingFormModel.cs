namespace UdoWcl.Web.Models;

public class CouponTrackingFormModel
{
    public int     CompanyId      { get; set; }
    public int     RedemptionId   { get; set; }
    public string  CouponCode     { get; set; } = string.Empty;
    public string  IssuedAt       { get; set; } = string.Empty;
    public string  RewardTypeName { get; set; } = string.Empty;
    public string  MemberMobile   { get; set; } = string.Empty;
    public string  MemberFullName { get; set; } = string.Empty;
    public int?    StoreId        { get; set; }
    public List<StoreOption> Stores { get; set; } = [];
    public string?   ShopName     { get; set; }
    public DateTime? ShippingDate { get; set; }
    public decimal?  Price        { get; set; }

    public record StoreOption(int Id, string Name);
}
