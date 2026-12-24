using UdoWcl.Models.Entities.Base;

namespace UdoWcl.Models.Entities;

public class Member : BaseEntity
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    /// <summary>Greek mobile format: 69XXXXXXXX. Unique per company.</summary>
    public string MobileNumber { get; set; } = null!;
    public string? FirstName { get; set; }
    public string? LastName { get; set; }
    public string? Email { get; set; }
    public DateTime? BirthDate { get; set; }
    public DateTime RegDate { get; set; } = DateTime.UtcNow;
    /// <summary>Web | Mobile | Operator</summary>
    public string? RegSource { get; set; }
    public int? RegStoreId { get; set; }
    public int? CategoryId { get; set; }
    public string? PhysicalCardNumber { get; set; }
    public string? ECardNumber { get; set; }
    public string? Address { get; set; }
    public string? City { get; set; }
    public string? PostCode { get; set; }
    public int TotalUsablePoints { get; set; } = 0;
    public int LifeTimePoints { get; set; } = 0;
    public int ExpiredPoints { get; set; } = 0;
    /// <summary>Current SMS consent. Materialised view of the latest <see cref="MemberConsentEvent"/> for that channel — mutate only via ConsentService.</summary>
    public bool ConsentSms { get; set; } = false;
    /// <summary>Current email consent. Materialised view of the latest <see cref="MemberConsentEvent"/> for that channel — mutate only via ConsentService.</summary>
    public bool ConsentEmail { get; set; } = false;
    /// <summary>Current Viber consent. Materialised view of the latest <see cref="MemberConsentEvent"/> for that channel — mutate only via ConsentService.</summary>
    public bool ConsentViber { get; set; } = false;
    /// <summary>Timestamp of the most recent opt-in on any channel.</summary>
    public DateTime? ConsentDate { get; set; }
    /// <summary>Legacy Qivos member ID for queries/auditing.</summary>
    public Guid? QivosId { get; set; }
    public string? Region { get; set; }
    /// <summary>Timestamp of the most recent SMS opt-out. Null while consent has never been withdrawn.</summary>
    public DateTime? SmsOptOutDate { get; set; }
    /// <summary>Timestamp of the most recent Viber opt-out. Null while consent has never been withdrawn.</summary>
    public DateTime? ViberOptOutDate { get; set; }
    /// <summary>Timestamp of the most recent email opt-out. Null while consent has never been withdrawn.</summary>
    public DateTime? EmailOptOutDate { get; set; }
    public string? PushDeviceToken { get; set; }
    public int? ReferredByMemberId { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>When true, this member is exempt from the RewardScheme.MaxReceiptsPerDay limit.</summary>
    public bool BypassDailyReceiptLimit { get; set; } = false;
    /// <summary>True once the member has provided at least their first name (profile beyond mobile-only).</summary>
    public bool ProfileCompleted { get; set; } = false;
    /// <summary>Account deletion has been requested; account is disabled pending permanent purge.</summary>
    public bool IsPendingDeletion { get; set; } = false;
    public DateTime? DeletionRequestedAt { get; set; }
    /// <summary>Permanent purge runs on or after this date (DeletionRequestedAt + 20 days).</summary>
    public DateTime? DeletionScheduledFor { get; set; }

    /// <summary>PostgreSQL system column (xmin) used as an optimistic concurrency token — see AppDbContext model configuration.</summary>
    public uint Version { get; set; }

    public Company Company { get; set; } = null!;
    public Store? RegStore { get; set; }
    public MemberCategory? Category { get; set; }
    public Member? ReferredBy { get; set; }
    public ICollection<Receipt> Receipts { get; set; } = [];
    public ICollection<PendingReceipt> PendingReceipts { get; set; } = [];
    public ICollection<MemberTransaction> Transactions { get; set; } = [];
    public ICollection<PointsExpiry> PointsExpiries { get; set; } = [];
    public ICollection<NotificationLog> NotificationLogs { get; set; } = [];
    public ICollection<MemberConsentEvent> ConsentEvents { get; set; } = [];
    public ICollection<MemberTierHistory> TierHistory { get; set; } = [];
}
