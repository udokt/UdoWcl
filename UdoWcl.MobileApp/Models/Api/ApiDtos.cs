using UdoWcl.MobileApp.Resources.Strings;

namespace UdoWcl.MobileApp.Services;

// ── Response Models ─────────────────────────────────────────────────────

public record MemberDetailResult(
    int Id,
    string MobileNumber,
    string? FirstName,
    string? LastName,
    string? Email,
    int TotalUsablePoints,
    int LifeTimePoints,
    int? CategoryId,
    string? CategoryName,
    bool IsActive,
    bool ConsentSms,
    bool ConsentEmail,
    bool ConsentViber,
    bool IsPendingDeletion,
    DateTime? DeletionScheduledFor,
    DateTime? BirthDate = null,
    string? Address = null,
    string? City = null,
    string? PostCode = null,
    bool ProfileCompleted = false
);

public record UpdateMemberBody(
    string? FirstName,
    string? LastName,
    string? Email,
    DateTime? BirthDate = null,
    string? Address = null,
    string? City = null,
    string? PostCode = null,
    // Null means "leave unchanged" — the profile screen must not revoke consent it never showed.
    bool? ConsentSms = null,
    bool? ConsentEmail = null,
    bool? ConsentViber = null
);

public record ReceiptResult(
    string Id,
    decimal TotalValue,
    double Litres,
    int PointsAwarded,
    string? Provider,
    DateTime ReceiptDateTime
);

public record TransactionResult(
    int Id,
    string TransactionKind,
    int Points,
    decimal Value,
    string? Notes,
    DateTime CreatedAt,
    DateTime? ExpiresAt = null)
{
    /// <summary>CreatedAt converted to the device's local timezone for display.</summary>
    public DateTime CreatedAtLocal => CreatedAt.ToLocalTime();

    /// <summary>True when this is an earn transaction with a known expiry date.</summary>
    public bool HasExpiry => Points > 0 && ExpiresAt.HasValue;

    /// <summary>Formatted expiry string for display; empty when not applicable.</summary>
    public string ExpiryDisplay => HasExpiry
        ? string.Format(AppResources.Transactions_ExpiresOn, ExpiresAt!.Value.ToString("dd/MM/yyyy"))
        : string.Empty;
}

public record PagedTransactionResult(
    List<TransactionResult> Items,
    int TotalCount,
    int Page,
    int PageSize)
{
    public bool HasMore => Page * PageSize < TotalCount;
}

/// <summary>
/// A scan AADE had not received yet, from GET .../receipts/member/{id}/pending.
/// <see cref="Status"/> is a string so a status added server-side later does not
/// break deserialization; unknown values render as waiting.
/// </summary>
public record PendingReceiptResult(
    int Id,
    DateTime ScannedAt,
    string? StoreName,
    string Status,
    int? PointsAwarded,
    DateTime? ProcessedAt,
    string? ReasonCode)
{
    public const string StatusWaiting  = "Waiting";
    public const string StatusCredited = "Credited";
    public const string StatusGaveUp   = "GaveUp";
    public const string StatusRejected = "Rejected";

    public DateTime ScannedAtLocal => ScannedAt.ToLocalTime();

    public bool HasStoreName => !string.IsNullOrWhiteSpace(StoreName);

    public string StatusIcon => Status switch
    {
        StatusCredited => "✅",
        StatusGaveUp   => "⚠️",
        StatusRejected => "❌",
        _              => "⏳",
    };

    public string StatusText => Status switch
    {
        StatusCredited => string.Format(AppResources.PendingReceipt_Credited, PointsAwarded ?? 0),
        StatusGaveUp   => AppResources.PendingReceipt_GaveUp,
        StatusRejected => ReasonCode is null
            ? AppResources.PendingReceipt_Rejected
            : UdoWcl.MobileApp.Helpers.ApiErrorLocalizer.Localize(ReasonCode),
        _              => AppResources.PendingReceipt_Waiting,
    };
}

/// <summary>Active in-app promotion card from GET .../promotions/active.</summary>
public record PromotionResult(
    int Id,
    int CompanyId,
    string Title,
    string? Subtitle,
    string? BadgeLabel,
    string? ImageUrl,
    string? ThumbnailUrl,
    int? MemberCategoryId,
    string? MemberCategoryName,
    bool IsActive,
    DateTime StartsAt,
    DateTime? EndsAt,
    int SortOrder,
    string ActionType,
    int? ActionRewardTypeId,
    string? ActionRewardTypeName,
    string? ActionRewardKind,
    int? ActionRewardPointsCost,
    string? ActionRewardThumbnailUrl,
    string? ActionUrl);

/// <summary>One option the member may choose at the till, from GET .../special-offers/cycles/mine.</summary>
public record SpecialOfferCouponResult(
    int Id,
    int SpecialOfferId,
    string OfferName,
    int MemberId,
    int StoreId,
    string QualifyingReceiptId,
    string CycleKey,
    string ProductName,
    decimal CashPrice,
    string Status,
    string? CancelReason,
    DateTime IssuedAt,
    DateTime? ExpiresAt,
    DateTime? UsedAt,
    int RemainingStock,
    bool IsRedeemable,
    string? ImageUrl = null,
    string? ThumbnailUrl = null,
    string? Description = null,
    string? ProductDescription = null)
{
    public string? ThumbnailOrImageUrl =>
        !string.IsNullOrWhiteSpace(ThumbnailUrl) ? ThumbnailUrl : ImageUrl;

    public string? DetailImageUrl =>
        !string.IsNullOrWhiteSpace(ImageUrl) ? ImageUrl : ThumbnailUrl;
}

/// <summary>
/// An open cycle at one store. The member chooses exactly one of <see cref="Options"/>;
/// redemption is performed by the cashier at POS, never by the app.
/// </summary>
public record SpecialOfferCycleResult(
    string CycleKey,
    int StoreId,
    string StoreName,
    string? StoreAddress,
    DateTime IssuedAt,
    DateTime? ExpiresAt,
    List<SpecialOfferCouponResult> Options);

/// <summary>
/// A special offer the member could still unlock, from GET .../special-offers/offers/available.
/// This is discovery ("catalog") content shown before a qualifying scan — not an unlocked coupon.
/// </summary>
public record SpecialOfferSummaryResult(
    int Id,
    string Name,
    string? Description,
    string ProductName,
    string? ProductDescription,
    decimal CashPrice,
    string TriggerType,
    decimal TriggerThreshold,
    int StoreCount,
    int? StoreId,
    string? StoreName,
    DateTime? ValidTo,
    string? ImageUrl,
    string? ThumbnailUrl,
    string? TermsAndConditions = null)
{
    public string? ThumbnailOrImageUrl =>
        !string.IsNullOrWhiteSpace(ThumbnailUrl) ? ThumbnailUrl : ImageUrl;

    public bool HasImage =>
        !string.IsNullOrWhiteSpace(ThumbnailUrl) || !string.IsNullOrWhiteSpace(ImageUrl);

    /// <summary>Localized "Fuel 30L+" / "Spend €50+" rule text, formatted client-side.</summary>
    public string TriggerText =>
        UdoWcl.MobileApp.Helpers.SpecialOfferTextFormatter.FormatTrigger(TriggerType, TriggerThreshold);
}

/// <summary>
/// A "you almost qualified" teaser, from GET .../special-offers/offers/near-miss.
/// </summary>
public record SpecialOfferNearMissResult(
    int OfferId,
    string Name,
    string ProductName,
    decimal CashPrice,
    string TriggerType,
    decimal TriggerThreshold,
    decimal Achieved,
    decimal Shortfall,
    string? ImageUrl,
    string? ThumbnailUrl)
{
    public string? ThumbnailOrImageUrl =>
        !string.IsNullOrWhiteSpace(ThumbnailUrl) ? ThumbnailUrl : ImageUrl;
}

/// <summary>
/// Provisional client-side eligibility for a reward — mirrors (but never replaces) the
/// server's authoritative checks in <c>PointsEngine</c>/redemption controllers. Used so
/// the Home surfaces and the reward detail popup can never disagree with each other.
/// </summary>
public enum RewardEligibility
{
    Eligible,
    InsufficientPoints,
    WrongTier,
    NotYetValid,
    Expired
}

public record RewardTypeResult(
    int Id,
    string Name,
    string? Description,
    int PointsCost,
    decimal Value,
    bool IsActive,
    string RewardKind,
    int? MemberCategoryId,
    string? MemberCategoryName,
    string? ImageUrl,
    string? ShortDescription,
    string? BadgeLabel,
    DateTime? ValidFrom = null,
    DateTime? ValidTo   = null,
    string? ThumbnailUrl = null,
    string? TermsAndConditions = null,
    /// <summary>
    /// True when this instance was reconstructed from the disk cache rather than a live
    /// API response. A cache snapshot may have been persisted before this field existed
    /// (or before the member's tier/points changed), so Description/TermsAndConditions/
    /// validity dates here are only "last known" — callers that gate a monetary action
    /// (redeem) on these details must refresh from the server first.
    /// </summary>
    bool IsFromCache = false,
    /// <summary>
    /// True when RewardKind == "Coupon" && MemberCategoryId != null — the client must use the
    /// /redemptions/challenge + /redemptions/confirm OTP flow instead of POST /redemptions directly.
    /// </summary>
    bool RequiresOtpConfirmation = false
)
{
    /// <summary>Returns ThumbnailUrl when set, falls back to ImageUrl for backwards-compat.</summary>
    public string? ThumbnailOrImageUrl => ThumbnailUrl ?? ImageUrl;

    public bool HasImage  => !string.IsNullOrEmpty(ThumbnailOrImageUrl);
    public bool ShowEmoji => !HasImage;

    /// <summary>
    /// Provisional eligibility check combining points, tier restriction and validity window.
    /// This is a display/UX hint only — the server remains the sole source of truth for
    /// whether a redemption actually succeeds.
    /// </summary>
    public RewardEligibility GetEligibility(int memberPoints, int? memberCategoryId, DateTime nowUtc)
    {
        if (MemberCategoryId.HasValue && MemberCategoryId.Value != memberCategoryId)
            return RewardEligibility.WrongTier;
        if (ValidFrom.HasValue && ValidFrom.Value > nowUtc)
            return RewardEligibility.NotYetValid;
        if (ValidTo.HasValue && ValidTo.Value < nowUtc)
            return RewardEligibility.Expired;
        if (memberPoints < PointsCost)
            return RewardEligibility.InsufficientPoints;
        return RewardEligibility.Eligible;
    }

    public bool IsEligible(int memberPoints, int? memberCategoryId, DateTime nowUtc) =>
        GetEligibility(memberPoints, memberCategoryId, nowUtc) == RewardEligibility.Eligible;
}

public record CreateRewardTypeRequest(
    string Name,
    string? Description,
    int PointsCost,
    decimal Value,
    int? MemberCategoryId,
    string? ImageUrl,
    string? ShortDescription,
    string? BadgeLabel,
    string RewardKind = "Coupon"
);

public record StoreResult(
    int Id,
    string BusinessName,
    string Address,
    string City,
    string Phone,
    string? Description,
    double? Latitude,
    double? Longitude,
    bool IsActive
);

public record MemberCategoryResult(
    int Id,
    string Name,
    string? Description,
    string? BadgeIconUrl,
    int MinLifeTimePoints
);

public record CategoryRewardsResult(
    int CategoryId,
    string CategoryName,
    List<RewardTypeResult> Rewards
);

public record RedemptionResult(
    int Id,
    int MemberId,
    int RewardTypeId,
    string RewardTypeName,
    int PointsSpent,
    decimal Value,
    string Status,
    string? CouponCode,
    DateTime? ExpiresAt
);

public record PostalCodeResult(
    string City,
    string Municipality,
    string RegionalUnit,
    string Region
);

public record VersionCheckResult(
    bool   IsSupported,
    bool   IsCurrent,
    string MinimumVersion,
    string LatestVersion,
    string StoreUrl
);

public record LegalDocumentResult(
    int    Id,
    string Slug,
    string Title,
    string HtmlContent,
    string Version,
    DateTime UpdatedAt
);

public record SupportInfoResult(
    string Email,
    string Phone
);

// ── Request Bodies (named so they can be registered in AppJsonContext for trim-safe
// serialization; System.Text.Json source generation cannot target anonymous types) ────

public record SendOtpRequest(string MobileNumber, string Purpose);

public record VerifyOtpRequest(string MobileNumber, string OtpCode, string Purpose);

public record MemberLoginRequest(string MobileNumber, string OtpCode, string Purpose);

/// <summary>
/// <see cref="SupportsPendingState"/> opts in to the <c>ReceiptPendingAade</c> code; servers
/// that predate it ignore the unknown property.
/// </summary>
public record ScanReceiptRequest(string QrUrl, string MobileNumber, int ScanSource, string IdempotencyKey, bool SupportsPendingState = true);

public record CreateRedemptionRequest(int MemberId, int RewardTypeId, string IdempotencyKey);

// ── OTP-confirmed redemption (tiered coupons) ─────────────────────────────────
// Two-step flow: /redemptions/challenge sends an OTP + records tax-audit evidence,
// then /redemptions/confirm consumes the OTP and performs the actual redemption.

public record ChallengeRedemptionRequest(int MemberId, int RewardTypeId);

public record ChallengeRedemptionResult(int ConfirmationId, string MobileNumber);

public record ConfirmRedemptionRequest(int ConfirmationId, string OtpCode, int? StoreId, string IdempotencyKey);

/// <summary>Empty JSON body ("{}") for POST endpoints that take no payload.</summary>
public record EmptyRequest;

/// <summary>
/// Body for member logout. Carrying the exact refresh token this session used lets the server
/// revoke only that token, instead of every active session for the member — otherwise a logout
/// retried later (offline/queued) could kill a newer session created by a re-login (MOB-003).
/// </summary>
public record MemberLogoutRequestBody(string? RefreshToken);
