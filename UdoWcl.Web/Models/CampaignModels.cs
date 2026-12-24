namespace UdoWcl.Web.Models;

/// <summary>Campaign filter criteria for targeting members.</summary>
public class CampaignFilterDto
{
    // Store-Based Filters
    public List<int>? StoreIds { get; set; }
    public List<int>? StoreGroupIds { get; set; }
    public List<int>? ExcludeStoreIds { get; set; }
    public int? MinStoreVisits { get; set; }

    // Receipt-store filters (see API CampaignFilterDto).
    public List<int>? ReceiptStoreIds { get; set; }
    public int? MinReceiptsAtStores { get; set; }
    public bool? RequireAllReceiptStores { get; set; }
    public int? ReceiptStoresLastDays { get; set; }
    public bool? IncludeRegisteredAtStores { get; set; }
    public List<int>? ExcludeReceiptStoreIds { get; set; }

    // Transaction/Receipt-Based Filters
    public int? MinReceiptCount { get; set; }
    public int? MaxReceiptCount { get; set; }
    public int? RecentActivityDays { get; set; }
    public int? DormantDays { get; set; }
    public DateTime? ReceiptDateFrom { get; set; }
    public DateTime? ReceiptDateTo { get; set; }
    public decimal? MinTotalSpend { get; set; }
    public decimal? MaxTotalSpend { get; set; }
    public decimal? MinAvgTransactionValue { get; set; }

    // Points/Rewards-Based Filters
    public int? MinPointsBalance { get; set; }
    public int? MaxPointsBalance { get; set; }
    public int? MinLifetimePoints { get; set; }
    public bool? HasRedeemedRewards { get; set; }

    // Registration/Account Filters
    public int? RegisteredInLastDays { get; set; }
    public DateTime? RegisteredFrom { get; set; }
    public DateTime? RegisteredTo { get; set; }
    public List<string>? RegSources { get; set; }
    public List<int>? RegStoreIds { get; set; }

    // Campaign-Based Filters
    public List<int>? ParticipatedInCampaignIds { get; set; }
    public List<int>? NotInCampaignIds { get; set; }
    public int? ExcludeCampaignsLastDays { get; set; }

    // Frozen named-segment shortcuts (not a true RFM engine).
    // VIP | AtRisk | NewPromising | Hibernating | null — unknown values are rejected.
    public string? RfmSegment { get; set; }

    // Compliance
    public bool? MustHaveConsent { get; set; } = true; // Always default to true
}

public record CampaignStoreAudienceDto(int StoreId, int MemberCount);

/// <summary>Preview audience count and send plan before sending.</summary>
public record CampaignPreviewRequest(
    string Channel, // Sms | Email
    CampaignFilterDto? Filters,
    int PointsRuleId = 0,
    int ControlPercent = 10,
    string Kind = "Offer",
    int SpecialOfferId = 0,
    int SpecialOfferPackageId = 0
);

public record CampaignPreviewResponse(
    int TotalCount,
    int WithConsentCount,
    string PreviewSummary,
    int MatchingCount = 0,
    int HoldoutCount = 0,
    int ContactCount = 0,
    bool HoldoutForced = false,
    string? Warning = null
);

/// <summary>Create a campaign. Draft if SaveAsDraft; Scheduled if ScheduledAt is set; otherwise send now.</summary>
public record CreateCampaignRequest(
    string Name,
    string Channel, // Sms | Email
    string Content,
    string? Subject, // Required for Email, ignored for Sms
    CampaignFilterDto? Filters,
    DateTime? ScheduledAt, // null = send immediately (unless SaveAsDraft)
    int PointsRuleId = 0,
    int ControlPercent = 10,
    string Kind = "Offer",
    bool SaveAsDraft = false,
    // Client-generated idempotency key; guards against duplicate campaign creation.
    string? IdempotencyKey = null,
    int SpecialOfferId = 0,
    int SpecialOfferPackageId = 0
);

/// <summary>Update a Draft or Scheduled campaign. ScheduledAt null reverts Scheduled to Draft.</summary>
public record UpdateCampaignRequest(
    string Name,
    string Channel,
    string Content,
    string? Subject,
    CampaignFilterDto? Filters,
    DateTime? ScheduledAt,
    int PointsRuleId = 0,
    int ControlPercent = 10,
    string Kind = "Offer",
    int SpecialOfferId = 0,
    int SpecialOfferPackageId = 0
);

public record CampaignDto(
    int Id,
    int CompanyId,
    string Name,
    string Channel,
    string? Subject,
    string Content,
    string Status,
    DateTime? ScheduledAt,
    DateTime? SentAt,
    int RecipientCount,
    DateTime CreatedAt,
    int? PointsRuleId = null,
    int ControlPercent = 0,
    int AcceptedCount = 0,
    int RejectedCount = 0,
    int SendFailedCount = 0,
    string Kind = "Offer",
    int DeliveredCount = 0,
    int DeliveryFailedCount = 0,
    CampaignFilterDto? Filters = null,
    int? SpecialOfferId = null,
    int? SpecialOfferPackageId = null
);

/// <summary>Campaign recipient detail with submit status and optional handset DLR.</summary>
public record CampaignRecipientDto(
    int NotificationLogId,
    int MemberId,
    string MemberMobile,
    string? MemberFirstName,
    string? MemberLastName,
    string Recipient,
    string Status,
    string? ErrorMessage,
    string? ProviderMessageId,
    DateTime? SentAt,
    DateTime CreatedAt,
    string? DeliveryStatus = null,
    DateTime? DeliveredAt = null
);

/// <summary>Member's campaign participation history.</summary>
public record MemberCampaignDto(
    int CampaignId,
    string CampaignName,
    string Channel,
    string? Subject,
    string Status,
    DateTime? SentAt,
    DateTime CreatedAt
);

/// <summary>Measured lift/outcome summary for a campaign (dashboard read model).</summary>
public record CampaignResultDto(
    int CampaignId,
    string CampaignName,
    string Channel,
    DateTime? SentAt,
    DateTime ComputedAt,
    DateTime? WindowStart,
    DateTime? WindowEnd,
    int SentCount,
    int ControlCount,
    int TreatmentConverted,
    int ControlConverted,
    double TreatmentRate,
    double ControlRate,
    double IncrementalConversions,
    decimal IncrementalRevenue,
    int PointsCost,
    decimal PointsCostEuro,
    decimal NetValue,
    bool IsSignificant,
    int? MeasurementVersion = null,
    string? Status = null,
    string? EvidenceLabel = null,
    string? OutcomeKind = null,
    double? RateDifferenceLow = null,
    double? RateDifferenceHigh = null,
    decimal? SpendDifferenceLow = null,
    decimal? SpendDifferenceHigh = null,
    decimal? NetValueEstimate = null,
    DateTime? FinalizedAt = null,
    bool WindowChangedAfterMeasurement = false,
    string? MeasurementNote = null,
    int? PointsRuleId = null,
    int? SpecialOfferId = null,
    int? SpecialOfferPackageId = null,
    IReadOnlyList<CampaignGroupMeasureDto>? Groups = null
);

/// <summary>One experiment group. Null on the result until the evidence step has run.</summary>
public record CampaignGroupMeasureDto(
    string Group,
    int AssignedCount,
    int DeliveredCount,
    int QualifyingPurchases,
    int MembersQualified,
    int UsedPurchases,
    int ExpiredPurchases,
    int OpenPurchases,
    int LostToOtherPurchases,
    int VoidedPurchases,
    int MembersUsed,
    decimal CashCollected,
    decimal ProductCost,
    int UnknownCostCount,
    decimal? NetCost,
    decimal? TakeUpPercent,
    int OfferCardViewers,
    int Visits,
    decimal Spend,
    decimal Litres,
    int BeforeVisits,
    decimal BeforeSpend,
    decimal BeforeLitres,
    int BeforeDays
);

/// <summary>Live send-progress snapshot polled while a bulk SMS/email dispatch runs.</summary>
public record CampaignProgressDto(
    int CampaignId,
    string Status,
    int TotalRecipients,
    int SentCount,
    int FailedCount,
    int ProcessedCount,
    bool IsComplete,
    CampaignPreflightDto? Preflight = null
);

/// <summary>Provider pre-flight (balance / IP-whitelist) result surfaced to the UI.</summary>
public record CampaignPreflightDto(
    bool Ok,
    string Reason,
    decimal? Balance = null,
    string? Message = null
);
