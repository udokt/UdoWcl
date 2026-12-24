using UdoWcl.Models.Entities.Base;

namespace UdoWcl.Models.Entities;

public class MemberCategory : BaseEntity
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public string Name { get; set; } = null!;
    public string? Description { get; set; }
    public string? BadgeIconUrl { get; set; }
    public int MinLifeTimePoints { get; set; } = 0;
    /// <summary>
    /// Rolling validation window in months.
    /// 0 = use lifetime points (default / backward-compatible).
    /// &gt; 0 = sum PointsEarned transactions in the last N months.
    /// </summary>
    public int ValidationWindowMonths { get; set; } = 0;
    /// <summary>When true, an SMS is sent to the member upon automatic tier upgrade to this category.</summary>
    public bool SendSmsOnTierUpgrade { get; set; } = false;

    public Company Company { get; set; } = null!;
    public ICollection<Member> Members { get; set; } = [];
    public ICollection<PointsRule> PointsRules { get; set; } = [];
    public ICollection<RewardType> RewardTypes { get; set; } = [];
    public ICollection<TierNotificationRecipient> NotificationRecipients { get; set; } = [];
}
