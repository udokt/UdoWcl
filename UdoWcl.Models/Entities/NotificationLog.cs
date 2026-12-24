namespace UdoWcl.Models.Entities;

public class NotificationLog
{
    public int Id { get; set; }
    public int? CampaignId { get; set; }
    public int MemberId { get; set; }
    /// <summary>Sms | Email | Viber | Push</summary>
    public string Channel { get; set; } = null!;
    /// <summary>Phone number or email address</summary>
    public string Recipient { get; set; } = null!;
    public string? Subject { get; set; }
    public string? Body { get; set; }
    /// <summary>Submit-time outcome: Sent | Failed | Pending | ControlHoldout. Not overwritten by DLR.</summary>
    public string Status { get; set; } = null!;
    public string? ErrorMessage { get; set; }
    /// <summary>Provider-assigned message ID returned by easysms.gr bulk API (smsId field).</summary>
    public string? ProviderMessageId { get; set; }
    /// <summary>
    /// Handset delivery report from easysms.gr: Delivered | Failed | Pending.
    /// Ops-only; attribution still uses <see cref="Status"/>.
    /// </summary>
    public string? DeliveryStatus { get; set; }
    public DateTime? DeliveredAt { get; set; }
    public DateTime? DeliveryStatusUpdatedAt { get; set; }
    public DateTime? SentAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>UTC instant the member-state snapshot was captured. Null on pre-snapshot rows.</summary>
    public DateTime? SnapshotAt { get; set; }
    /// <summary>Most recent <see cref="Receipt.ReceiptDateTime"/> at snapshot time. Null if the member had no receipts.</summary>
    public DateTime? SnapshotLastReceiptAt { get; set; }
    /// <summary>Receipt count at snapshot time. Null on pre-snapshot rows.</summary>
    public int? SnapshotReceiptCount { get; set; }
    /// <summary>Sum of receipt TotalValue at snapshot time. Null on pre-snapshot rows.</summary>
    public decimal? SnapshotTotalSpend { get; set; }
    /// <summary>Member.TotalUsablePoints at snapshot time.</summary>
    public int? SnapshotUsablePoints { get; set; }
    /// <summary>Member.LifeTimePoints at snapshot time.</summary>
    public int? SnapshotLifetimePoints { get; set; }
    /// <summary>Member.CategoryId at snapshot time.</summary>
    public int? SnapshotCategoryId { get; set; }
    /// <summary>Tier name frozen at snapshot time so later category renames do not rewrite history.</summary>
    public string? SnapshotCategoryName { get; set; }
    public bool? SnapshotConsentSms { get; set; }
    public bool? SnapshotConsentEmail { get; set; }
    public bool? SnapshotConsentViber { get; set; }

    public Campaign? Campaign { get; set; }
    public Member Member { get; set; } = null!;

    /// <summary>
    /// Freeze member recency, frequency, spend, points, tier, and consent onto this log.
    /// Caller must have loaded <see cref="Member.Receipts"/> (and <see cref="Member.Category"/> if a name is needed).
    /// </summary>
    public void CaptureMemberSnapshot(Member member, DateTime asOf)
    {
        ArgumentNullException.ThrowIfNull(member);

        SnapshotAt = DateTime.SpecifyKind(asOf, DateTimeKind.Utc);
        SnapshotUsablePoints = member.TotalUsablePoints;
        SnapshotLifetimePoints = member.LifeTimePoints;
        SnapshotCategoryId = member.CategoryId;
        SnapshotCategoryName = member.Category?.Name;
        SnapshotConsentSms = member.ConsentSms;
        SnapshotConsentEmail = member.ConsentEmail;
        SnapshotConsentViber = member.ConsentViber;

        var receipts = member.Receipts ?? [];
        SnapshotReceiptCount = receipts.Count;
        SnapshotTotalSpend = receipts.Count == 0
            ? 0m
            : receipts.Sum(r => (decimal)r.TotalValue);
        SnapshotLastReceiptAt = receipts.Count == 0
            ? null
            : receipts.Max(r => r.ReceiptDateTime);
    }
}
