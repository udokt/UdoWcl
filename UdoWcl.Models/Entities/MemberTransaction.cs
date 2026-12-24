namespace UdoWcl.Models.Entities;

public class MemberTransaction
{
    public int Id { get; set; }
    public int MemberId { get; set; }
    public int? RewardTypeId { get; set; }
    /// <summary>
    /// PointsEarned | PointsRedeemed | PointsExpired |
    /// BirthdayBonus | WelcomeBonus | Referral | ManualAdjustment
    /// </summary>
    public string TransactionKind { get; set; } = null!;
    public int Points { get; set; }
    public decimal Value { get; set; }
    public string? Notes { get; set; }
    public string? CreatedByUserId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    /// <summary>Receipt that triggered this earn transaction.</summary>
    public string? ReceiptId { get; set; }
    /// <summary>PointsRule that was applied to calculate the earn.</summary>
    public int? PointsRuleId { get; set; }
    /// <summary>
    /// Campaign credited with driving this earn. Stamped post-hoc by the nightly
    /// attribution job (never on the earn hot path). null = organic / unattributed.
    /// </summary>
    public int? CampaignId { get; set; }

    public Member Member { get; set; } = null!;
    public RewardType? RewardType { get; set; }
    public AppUser? CreatedBy { get; set; }
    public Receipt? Receipt { get; set; }
    public PointsRule? PointsRule { get; set; }
    public Redemption? Redemption { get; set; }
    public Campaign? Campaign { get; set; }
}
