namespace UdoWcl.Models.Entities;

/// <summary>
/// Append-only tax-audit evidence for OTP-confirmed redemptions of tiered coupons
/// (RewardType.RewardKind == "Coupon" &amp;&amp; MemberCategoryId != null). Created when the
/// member starts the redemption "challenge" (OTP sent) and stamped when they "confirm"
/// (OTP verified and the Redemption is created). Never mutate PointsBefore/SmsSentAt/
/// MobileNumber/name snapshots after creation - they must reflect what was true at the
/// moment the SMS was sent, regardless of later profile edits.
/// </summary>
public class RedemptionConfirmation
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public int MemberId { get; set; }
    public int RewardTypeId { get; set; }

    /// <summary>Set only once the redemption is created, at confirm time.</summary>
    public int? RedemptionId { get; set; }

    /// <summary>Snapshot of Member.MobileNumber at challenge time.</summary>
    public string MobileNumber { get; set; } = null!;
    /// <summary>Snapshot of Member.FirstName at challenge time.</summary>
    public string? MemberFirstName { get; set; }
    /// <summary>Snapshot of Member.LastName at challenge time.</summary>
    public string? MemberLastName { get; set; }

    /// <summary>Member.TotalUsablePoints at challenge time, before any deduction.</summary>
    public int PointsBefore { get; set; }
    /// <summary>Member.TotalUsablePoints after the redemption deducted PointsSpent. Null until Confirmed.</summary>
    public int? PointsAfter { get; set; }

    /// <summary>UTC instant the OTP SMS was sent to the member.</summary>
    public DateTime SmsSentAt { get; set; }
    /// <summary>UTC instant the member successfully entered the OTP code. Null until Confirmed.</summary>
    public DateTime? ConfirmedAt { get; set; }

    /// <summary>Pending | Confirmed | Expired | Cancelled</summary>
    public string Status { get; set; } = "Pending";

    /// <summary>easysms.gr smsId for the OTP send, used to correlate provider delivery reports.</summary>
    public string? ProviderMessageId { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Company Company { get; set; } = null!;
    public Member Member { get; set; } = null!;
    public RewardType RewardType { get; set; } = null!;
    public Redemption? Redemption { get; set; }
}
