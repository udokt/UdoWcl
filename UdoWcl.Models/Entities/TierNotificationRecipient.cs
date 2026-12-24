using UdoWcl.Models.Entities.Base;

namespace UdoWcl.Models.Entities;

/// <summary>
/// Non-member recipient (partner / operator) emailed when a tiered coupon redemption
/// for this tier is confirmed via OTP, so the order can be placed.
/// </summary>
public class TierNotificationRecipient : BaseEntity
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public int MemberCategoryId { get; set; }
    public string Email { get; set; } = null!;
    public string? Name { get; set; }

    public Company Company { get; set; } = null!;
    public MemberCategory MemberCategory { get; set; } = null!;
}
