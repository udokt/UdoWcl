using UdoWcl.Models.Entities.Base;

namespace UdoWcl.Models.Entities;

public class Campaign : BaseEntity
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public string Name { get; set; } = null!;
    public const string KindOffer = "Offer";
    public const string KindAnnouncement = "Announcement";

    /// <summary>Sms | Email | Viber | Push</summary>
    public string Channel { get; set; } = null!;
    /// <summary>Offer (promoted rule + holdout) | Announcement (broadcast, no experiment).</summary>
    public string Kind { get; set; } = KindOffer;
    public string? FromLabel { get; set; }
    public string? Subject { get; set; }
    public string Content { get; set; } = null!;
    /// <summary>Draft | Scheduled | Sending | Sent | Cancelled</summary>
    public string Status { get; set; } = "Draft";
    public DateTime? ScheduledAt { get; set; }
    public DateTime? SentAt { get; set; }
    public string? CreatedByUserId { get; set; }

    /// <summary>
    /// The single PointsRule this campaign promotes. Used for post-hoc attribution:
    /// an earn is credited to this campaign only if the earn fired this exact rule.
    /// null = legacy/unattributable campaign.
    /// </summary>
    public int? PointsRuleId { get; set; }

    /// <summary>
    /// The single SpecialOffer this campaign promotes (alternative to <see cref="PointsRuleId"/>;
    /// an Offer campaign targets exactly one of the two). Measured post-hoc from coupons issued
    /// for this offer to treatment vs control members. null = not a special-offer campaign.
    /// </summary>
    public int? SpecialOfferId { get; set; }

    /// <summary>
    /// The choice package this campaign promotes (third alternative to <see cref="PointsRuleId"/>
    /// and <see cref="SpecialOfferId"/>). A conversion is a qualifying purchase that unlocked the
    /// package, whichever option the member then picked. null = not a package campaign.
    /// </summary>
    public int? SpecialOfferPackageId { get; set; }

    /// <summary>
    /// Percentage (0-100) of the resolved audience randomly held back (not sent) to
    /// measure incremental lift. 0 = send to everyone (default / legacy behaviour).
    /// </summary>
    public int ControlPercent { get; set; } = 0;

    /// <summary>Treatment recipients accepted by the provider (or successfully emailed).</summary>
    public int AcceptedCount { get; set; }

    /// <summary>Treatment recipients explicitly rejected by the SMS provider.</summary>
    public int RejectedCount { get; set; }

    /// <summary>Treatment recipients that failed for transport/API/missing-address reasons.</summary>
    public int SendFailedCount { get; set; }

    /// <summary>
    /// Planned treatment-recipient count, stamped once when the send is enqueued. Used as the
    /// stable denominator for live progress so polling does not show a moving/zero total before
    /// the first chunk writes its NotificationLog rows. Not overwritten on job resume.
    /// </summary>
    public int PlannedRecipientCount { get; set; }

    /// <summary>True when the provider pre-flight (balance / IP-whitelist) failed for this send.</summary>
    public bool PreflightFailed { get; set; }

    /// <summary>Pre-flight failure classification: CredentialsOrIp | ProviderError | InsufficientBalance.</summary>
    public string? PreflightReason { get; set; }

    /// <summary>Human-readable pre-flight failure detail surfaced to the progress panel.</summary>
    public string? PreflightMessage { get; set; }

    public Company Company { get; set; } = null!;
    public AppUser? CreatedBy { get; set; }
    public PointsRule? PointsRule { get; set; }
    public SpecialOffer? SpecialOffer { get; set; }
    public SpecialOfferPackage? SpecialOfferPackage { get; set; }
    public ICollection<CampaignAudience> Audiences { get; set; } = [];
    public ICollection<NotificationLog> NotificationLogs { get; set; } = [];
}
