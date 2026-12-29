using System.ComponentModel.DataAnnotations;
using UdoWcl.Models.Enums;

namespace UdoWcl.ApiService.DTOs;

// ── Legal Documents ─────────────────────────────────────────────────────────

public record LegalDocumentDto(
    int Id,
    string Slug,
    string Title,
    string HtmlContent,
    string Version,
    DateTime UpdatedAt
);

public record UpsertLegalDocumentRequest(
    [Required] string Title,
    [Required] string HtmlContent,
    [Required] string Version
);

// 

public record CompanyDto(
    int Id,
    string Name,
    string VatNumber,
    string Email,
    string Phone,
    string? LogoUrl,
    string? ProgramName,
    bool IsActive,
    int StoreCount
);

public record CreateCompanyRequest(
    [Required] string Name,
    [Required] string VatNumber,
    [Required][EmailAddress] string Email,
    [Required] string Phone,
    string? LogoUrl,
    string? ProgramName,
    string? PrimaryColour,
    string? SecondaryColour
);

// ── Support Contact (mobile app "Contact us" screens) ───────────────────────
// Reuses Company.Email/Phone — the same fields shown/edited on the Companies page.

public record SupportInfoDto(
    string Email,
    string Phone
);

public record UpdateSupportInfoRequest(
    [Required][EmailAddress] string Email,
    [Required] string Phone
);

//
public record SendOtpRequest(
    [Required][RegularExpression(@"^69\d{8}$", ErrorMessage = "Invalid Greek mobile number")]
    string MobileNumber,
    string Purpose = "MemberLogin"   // MemberRegister | MemberLogin | PasswordReset
);

public record VerifyOtpRequest(
    [Required] string MobileNumber,
    [Required] string OtpCode,
    string Purpose = "MemberLogin"
);

public record OperatorLoginRequest(
    [Required][EmailAddress] string Email,
    [Required] string Password
);

public record AuthTokenResponse(string Token, string UserType, int? CompanyId, string? RefreshToken, DateTime AccessTokenExpiresAt);

/// <summary>Returned after a successful member OTP verification β€” carries member identity.</summary>
public record MemberAuthResponse(
    string Token,
    int MemberId,
    string MobileNumber,
    string? FirstName,
    string? LastName,
    int TotalUsablePoints,
    int CompanyId,
    string? RefreshToken,
    DateTime AccessTokenExpiresAt
);

public record RefreshTokenRequest([
    Required] string RefreshToken);

/// <summary>
/// Optional body for member logout. When <see cref="RefreshToken"/> is supplied, only that
/// specific refresh token is revoked (see <see cref="IAuthService.LogoutMemberAsync"/> for
/// why revoking every session for the member is unsafe for a retried/offline logout).
/// </summary>
public record MemberLogoutRequest(string? RefreshToken);

/// <summary>Invite a new operator to a company (PlatformAdmin only).</summary>
public record InviteOperatorRequest(
    [Required][EmailAddress] string Email,
    [Required] string FirstName,
    [Required] string LastName,
    [Required] int CompanyId
);

public record OperatorDto(
    string Id,
    string Email,
    string? FirstName,
    string? LastName,
    string UserType,
    int? CompanyId,
    int? StoreId,
    string? StoreName,
    bool IsActive
);

/// <summary>PlatformAdmin creates an operator account directly (active immediately).</summary>
public record CreateOperatorRequest(
    [Required][EmailAddress] string Email,
    [Required] string FirstName,
    [Required] string LastName,
    [Required] int CompanyId,
    [Required][MinLength(8)] string Password
);

/// <summary>PlatformAdmin creates a CashierPos account for a specific store.</summary>
public record CreateCashierRequest(
    [Required][EmailAddress] string Email,
    [Required] string FirstName,
    [Required] string LastName,
    [Required] int CompanyId,
    [Required] int StoreId,
    [Required][MinLength(8)] string Password
);

/// <summary>
/// Outcome of deleting an operator / cashier. <c>KeptForHistory</c> is true when past records referenced
/// the account, so it was anonymised and locked instead of being removed.
/// </summary>
public record DeleteUserResponse(bool KeptForHistory);

/// <summary>Update name / email for an operator or cashier. Leave NewPassword null to keep the existing password.</summary>
public record UpdateUserRequest(
    [Required] string FirstName,
    [Required] string LastName,
    [Required][EmailAddress] string Email,
    [MinLength(8)] string? NewPassword
);

/// <summary>Used by the operator after clicking their invite / reset link.</summary>
public record SetPasswordRequest(
    [Required][EmailAddress] string Email,
    [Required] string Token,
    [Required][MinLength(8)] string NewPassword
);

/// <summary>Authenticated operator changes their own password.</summary>
public record ChangePasswordRequest(
    [Required] string CurrentPassword,
    [Required][MinLength(8)] string NewPassword
);

/// <summary>Trigger a password-reset email for an operator (sends reset token).</summary>
public record ForgotPasswordRequest(
    [Required][EmailAddress] string Email
);

//  Member 

public record MemberSummaryDto(
    int Id,
    string MobileNumber,
    string? FirstName,
    string? LastName,
    string? Email,
    int TotalUsablePoints,
    int LifeTimePoints,
    string? CategoryName,
    bool IsActive,
    DateTime RegDate,
    string? RegSource,
    string? StoreName,
    bool IsPendingDeletion,
    DateTime? DeletionScheduledFor
);

public record MemberDetailDto(
    int Id,
    string MobileNumber,
    string? FirstName,
    string? LastName,
    string? Email,
    DateTime? BirthDate,
    DateTime RegDate,
    string? RegSource,
    int? RegStoreId,
    string? StoreName,
    int? CategoryId,
    string? CategoryName,
    string? PhysicalCardNumber,
    string? ECardNumber,
    string? Address,
    string? City,
    string? PostCode,
    int TotalUsablePoints,
    int LifeTimePoints,
    int ExpiredPoints,
    bool ConsentSms,
    bool ConsentEmail,
    bool ConsentViber,
    bool IsActive,
    bool BypassDailyReceiptLimit,
    bool IsPendingDeletion,
    DateTime? DeletionScheduledFor,
    bool ProfileCompleted,
    Guid? QivosId = null
);

/// <summary>Operator/PlatformAdmin patches the per-member daily receipt limit override.</summary>
public record PatchMemberLimitOverrideRequest(bool BypassDailyReceiptLimit);

public record RegisterMemberRequest(
    [Required][RegularExpression(@"^69\d{8}$")] string MobileNumber,
    [Required] string OtpCode,
    string? FirstName,
    string? LastName,
    string? Email,
    DateTime? BirthDate,
    string? Address,
    string? City,
    string? PostCode,
    int? RegStoreId,
    string RegSource = "Web",
    bool ConsentSms = false,
    bool ConsentEmail = false,
    bool ConsentViber = false
);

public record UpdateMemberRequest(
    string? FirstName,
    string? LastName,
    string? Email,
    // BirthDate/Address/City/PostCode: null means "not included in this request" and leaves
    // the existing value untouched (same contract as the consent flags below). A screen that
    // only edits communication preferences must not silently wipe out address/birth-date data
    // it never displayed. There is currently no client flow that needs to explicitly clear
    // these fields; if one is added, it must send an empty string, not null.
    DateTime? BirthDate,
    string? Address,
    string? City,
    string? PostCode,
    // Nullable by design: a profile edit that does not mention a channel must leave that
    // channel's consent untouched. A non-nullable default of false would silently revoke
    // consent — and now permanently record that revocation — on every partial update.
    bool? ConsentSms = null,
    bool? ConsentEmail = null,
    bool? ConsentViber = null
);

/// <summary>
/// Operator/PlatformAdmin edit of the physical card and postal address.
/// Null means the field was omitted and must be left unchanged. An empty or
/// whitespace-only string clears the field. E-card is system-generated and is
/// not part of this request.
/// </summary>
public record UpdateMemberCardAddressRequest(
    string? PhysicalCardNumber,
    string? Address,
    string? City,
    string? PostCode
);

/// <summary>
/// One immutable consent decision for one channel, as recorded in the consent history.
/// <paramref name="PolicyVersion"/> is null when no policy applied at the time — notably for
/// decisions inherited from the legacy platform, which are not first-party consent evidence.
/// </summary>
public record MemberConsentEventDto(
    long Id,
    string Channel,
    bool Granted,
    DateTime OccurredAt,
    string Source,
    string ActorType,
    string? ActorUserId,
    string? PolicyDocumentSlug,
    string? PolicyVersion,
    string? Notes
);

// -- Profile Token -----------------------------------------------------------------------

/// <summary>
/// Returned by GET api/profile/{token} so the completion page can
/// pre-fill the form and show company branding.
/// </summary>
public record ProfileTokenInfoDto(
    Guid Token,
    int MemberId,
    int CompanyId,
    string CompanyName,
    string? ProgramName,
    string MobileNumber,
    string? FirstName,
    string? LastName,
    string? Email,
    DateTime? BirthDate,
    string? PostCode,
    string? City,
    string? Address,
    bool ProfileCompleted
);

/// <summary>Posted by the member on the /join/{token} page.</summary>
public record CompleteProfileRequest(
    [Required] string FirstName,
    [Required] string LastName,
    string? Email,
    DateTime? BirthDate,
    string? PostCode,
    string? City,
    string? Address,
    bool ConsentSms = false,
    bool ConsentEmail = false,
    bool ConsentViber = false
);

//  Store 

public record PostalCodeDto(string City, string Municipality, string RegionalUnit, string Region);

public record StoreDto(
    int Id,
    string BusinessName,
    string VatNumber,
    string ZipCode,
    string Address,
    string City,
    string Region,
    string Phone,
    string Email,
    string? Description,
    string? OwnerFirstName,
    string? OwnerLastName,
    double? Latitude,
    double? Longitude,
    bool IsActive,
    List<StoreGroupDto>? Groups = null
);

public record CreateStoreRequest(
    [Required] string BusinessName,
    [Required][RegularExpression(@"^\d{9}$")] string VatNumber,
    [Required][RegularExpression(@"^\d{5}$")] string ZipCode,
    [Required] string Address,
    [Required] string City,
    [Required] string Region,
    [Required][RegularExpression(@"^\d{10}$")] string Phone,
    [Required][EmailAddress] string Email,
    string? Description,
    string? OwnerFirstName,
    string? OwnerLastName,
    double? Latitude,
    double? Longitude
);

public record TaxMachineDto(
    string SerialNumber,
    int StoreId,
    string? StoreName,
    bool IsActive
);

public record CreateTaxMachineRequest(
    [Required] string SerialNumber
);

//  StoreGroup 

public record StoreGroupDto(
    int Id,
    int CompanyId,
    string Name,
    string? Description,
    bool IsActive,
    int StoreCount
);

public record CreateStoreGroupRequest(
    [Required] string Name,
    string? Description
);

public record UpdateStoreGroupRequest(
    [Required] string Name,
    string? Description,
    bool IsActive
);

public record AddStoreToGroupRequest(
    [Required] int StoreId
);

//  Receipt 

public record ReceiptDto(
    string Id,
    int MemberId,
    string? MemberMobile,
    string TaxMachineSerial,
    string? ProductCategoryName,
    decimal TotalValue,
    double Litres,
    string? FuelCode,
    string? Provider,
    int PointsAwarded,
    string ScannedBy,
    ScanSource ScanSource,
    int StoreId,
    DateTime ReceiptDateTime,
    string? QrUrl
);

public record ScanReceiptRequest(
    [Required] string QrUrl,
    [Required][RegularExpression(@"^69\d{8}$")] string MobileNumber,
    [Required] ScanSource ScanSource,
    [System.ComponentModel.DataAnnotations.Required] string IdempotencyKey,
    // Opt-in for clients that show a "waiting for AADE" state. Older apps omit it and keep
    // receiving the codes they already handle; see ReceiptService.ReceiptPendingAadeCode.
    bool SupportsPendingState = false
);

/// <summary>Values of <see cref="PendingReceiptDto.Status"/>, worked out on the server.</summary>
public static class PendingReceiptStatus
{
    /// <summary>AADE does not have the receipt yet; the retry job is still checking it.</summary>
    public const string Waiting = "Waiting";
    /// <summary>A receipt was created for this member; <see cref="PendingReceiptDto.PointsAwarded"/> is set.</summary>
    public const string Credited = "Credited";
    /// <summary>The retry limit was reached before AADE received the receipt.</summary>
    public const string GaveUp = "GaveUp";
    /// <summary>AADE received it but it was not credited; see <see cref="PendingReceiptDto.ReasonCode"/>.</summary>
    public const string Rejected = "Rejected";
}

/// <summary>
/// A receipt the member scanned before AADE had it (member-facing). Deliberately omits the
/// QR URL, retry count and internal error text.
/// </summary>
public record PendingReceiptDto(
    int Id,
    DateTime ScannedAt,
    string? StoreName,
    string Status,
    int? PointsAwarded,
    DateTime? ProcessedAt,
    string? ReasonCode
);

// Operator-facing company-wide receipt browser (web only; not used by the mobile app).

public record ReceiptBrowseDto(
    string Id,
    DateTime ReceiptDateTime,
    int StoreId,
    string? StoreName,
    int MemberId,
    string? MemberName,
    string? MemberMobile,
    string TaxMachineSerial,
    decimal TotalValue,
    int PointsAwarded,
    string? Provider,
    string? QrUrl,
    ScanSource ScanSource,
    DateTime CreatedAt,
    string? PointsRuleName
);

public record ReceiptBrowseSummaryDto(
    int Count,
    decimal TotalValue,
    long TotalPoints
);

public record ReceiptBrowseResult(
    PagedResult<ReceiptBrowseDto> Page,
    ReceiptBrowseSummaryDto? Summary
);

public record ReceiptLinesDto(
    string? DocumentType,
    /// <summary>Lines at scan time. null = capture was off. More than Lines.Count = deleted since.</summary>
    int? LineCount,
    /// <summary>None | Reconciled | Unreconciled</summary>
    string LinesStatus,
    List<ReceiptLineDto> Lines
);

public record ReceiptLineDto(
    int LineNumber,
    string? ProductName,
    decimal Quantity,
    string? UnitCode,
    decimal? NetAmount,
    decimal? VatPercent,
    decimal? VatAmount,
    decimal? GrossAmount
);

/// <summary>Counts only receipts scanned while line capture was on.</summary>
public record LineCoverageDto(string? Provider, int Receipts, int WithLines, int Reconciled);

public record CompanyProductDto(int Id, string Name, DateTime FirstSeen, int LineCount);

//  Transaction 

public record TransactionDto(
    int Id,
    string TransactionKind,
    int Points,
    decimal Value,
    string? Notes,
    DateTime CreatedAt,
    DateTime? ExpiresAt = null
);

public record ManualAdjustmentRequest(
    [Required] int MemberId,
    [Required][Range(-99999, 99999, ErrorMessage = "Points must be between -99999 and 99999")] int Points,
    [Required][StringLength(500, MinimumLength = 1)] string Notes
);

/// <summary>Generic paged envelope returned by paginated API endpoints.</summary>
public record PagedResult<T>(
    List<T> Items,
    int TotalCount,
    int Page,
    int PageSize)
{
    public bool HasMore => Page * PageSize < TotalCount;
}

//   MemberCategory 

public record MemberCategoryDto(
    int Id,
    int CompanyId,
    string Name,
    string? Description,
    string? BadgeIconUrl,
    int MinLifeTimePoints,
    /// <summary>0 = lifetime; &gt;0 = rolling window in months.</summary>
    int ValidationWindowMonths,
    int MemberCount,
    bool SendSmsOnTierUpgrade
);

public record SaveMemberCategoryRequest(
    [Required] string Name,
    string? Description,
    string? BadgeIconUrl,
    int MinLifeTimePoints = 0,
    /// <summary>0 = lifetime; &gt;0 = rolling window in months.</summary>
    int ValidationWindowMonths = 0,
    bool SendSmsOnTierUpgrade = false
);

public record TierNotificationRecipientDto(int Id, int MemberCategoryId, string Email, string? Name);

public record SaveTierNotificationRecipientRequest(
    [Required, EmailAddress, MaxLength(256)] string Email,
    [MaxLength(128)] string? Name
);

//  RewardScheme 

public record RewardSchemeDto(
    int Id,
    int CompanyId,
    string PointsCurrencyName,
    bool IsActive,
    decimal DefaultPointsPerEuro,
    decimal DefaultPointsPerLitre,
    decimal MinReceiptValueEuro,
    /// <summary>Max receipts per calendar day counted by receipt date. null = unlimited.</summary>
    int? MaxReceiptsPerDay,
    int MinPointsToRedeem,
    int RedeemStepPoints,
    string ExpiryPolicy,
    int? ExpiryMonths,
    bool AutoUpgradeTier,
    bool AutoDowngradeTier,
    string PointsRoundingMode,
    int AadeRetryMaxCount = 5,
    /// <summary>Explicit monetary cost of one point in euros. null = infer from reward-type economics.</summary>
    decimal? EuroPerPoint = null,
    /// <summary>Max days before the member's registration date a receipt can be dated. null = no restriction.</summary>
    int? MaxReceiptAgeDaysBeforeRegistration = null,
    /// <summary>Max number of days a receipt can be dated in the past relative to today. null = no restriction.</summary>
    int? MaxReceiptAgeDays = null,
    /// <summary>AADE-only: max same-day small receipts (below threshold) a member can scan. null = no restriction.</summary>
    int? AadeSmallReceiptMaxPerDay = null,
    decimal AadeSmallReceiptThresholdEuro = 10m,
    /// <summary>Off | WithoutDescriptions | Full</summary>
    string LineCaptureMode = "Off",
    int? ReceiptLineRetentionMonths = null
);

public record SaveRewardSchemeRequest(
    string PointsCurrencyName = "Points",
    bool IsActive = true,
    decimal DefaultPointsPerEuro = 1m,
    decimal DefaultPointsPerLitre = 1m,
    decimal MinReceiptValueEuro = 0m,
    int? MaxReceiptsPerDay = null,
    int MinPointsToRedeem = 100,
    int RedeemStepPoints = 50,
    string ExpiryPolicy = "None",
    int? ExpiryMonths = null,
    bool AutoUpgradeTier = true,
    bool AutoDowngradeTier = false,
    string PointsRoundingMode = "Down",
    int AadeRetryMaxCount = 5,
    decimal? EuroPerPoint = null,
    int? MaxReceiptAgeDaysBeforeRegistration = null,
    int? MaxReceiptAgeDays = null,
    int? AadeSmallReceiptMaxPerDay = null,
    decimal AadeSmallReceiptThresholdEuro = 10m,
    /// <summary>Off | WithoutDescriptions | Full. null = leave unchanged.</summary>
    string? LineCaptureMode = null,
    /// <summary>1-60. Required to enable capture. null = leave unchanged.</summary>
    int? ReceiptLineRetentionMonths = null
);

//  PointsRule 

public record PointsRuleDto(
    int Id,
    int CompanyId,
    string Name,
    string? Description,
    string TriggerType,
    int? ProductCategoryId,
    string? ProductCategoryName,
    int? MemberCategoryId,
    string? MemberCategoryName,
    decimal BasePointsPerUnit,
    decimal Multiplier,
    string? Unit,
    int BonusPoints,
    int Priority,
    DateTime? ValidFrom,
    DateTime? ValidTo,
    bool IsActive,
    int? SchemeId,
    List<string> FuelCodes,
    List<int> ExcludedStoreIds
);

public record SavePointsRuleRequest(
    [System.ComponentModel.DataAnnotations.Required] string Name,
    string? Description,
    [System.ComponentModel.DataAnnotations.Required] string TriggerType,
    int? ProductCategoryId,
    int? MemberCategoryId,
    decimal BasePointsPerUnit = 1m,
    decimal Multiplier = 1m,
    string? Unit = null,
    int BonusPoints = 0,
    int Priority = 0,
    DateTime? ValidFrom = null,
    DateTime? ValidTo = null,
    bool IsActive = true,
    int? SchemeId = null,
    List<string>? FuelCodes = null,
    /// <summary>
    /// Stores where the rule must not match. Null on update leaves the list unchanged.
    /// An empty list clears it so the rule applies to every store again.
    /// </summary>
    List<int>? ExcludedStoreIds = null
);

//  RewardType 

public record RewardTypeDto(
    int Id,
    int CompanyId,
    string Name,
    string? Description,
    int PointsCost,
    decimal Value,
    string? SvgIcon,
    int? MemberCategoryId,
    string? MemberCategoryName,
    bool IsActive,
    DateTime? ValidFrom,
    DateTime? ValidTo,
    string RewardKind,
    string? TermsAndConditions,
    int? MaxRedemptionsPerMember,
    int? MaxIssuedPerMember,
    string? ImageUrl,
    string? ThumbnailUrl,
    string? ShortDescription,
    string? BadgeLabel,
    bool SendSmsOnRedemption,
    // Admin-only cost economics; member-facing PublicController leaves these null.
    decimal? FundedCost = null,
    decimal? EstimatedCost = null,
    // True when RewardKind == "Coupon" && MemberCategoryId != null — the client must use the
    // /redemptions/challenge + /redemptions/confirm OTP flow instead of POST /redemptions directly.
    bool RequiresOtpConfirmation = false
);

/// <summary>
/// Groups a member category with its active, tier-scoped reward types so the
/// mobile Home screen can fetch everything in a single round trip instead of
/// firing one request per category.
/// </summary>
public record CategoryRewardsDto(
    int CategoryId,
    string CategoryName,
    List<RewardTypeDto> Rewards
);

public record SaveRewardTypeRequest(
    [System.ComponentModel.DataAnnotations.Required] string Name,
    string? Description,
    [System.ComponentModel.DataAnnotations.Required] int PointsCost,
    decimal Value = 0m,
    string? SvgIcon = null,
    int? MemberCategoryId = null,
    bool IsActive = true,
    DateTime? ValidFrom = null,
    DateTime? ValidTo = null,
    string RewardKind = "Discount",
    string? TermsAndConditions = null,
    int? MaxRedemptionsPerMember = null,
    int? MaxIssuedPerMember = null,
    string? ImageUrl = null,
    string? ThumbnailUrl = null,
    string? ShortDescription = null,
    string? BadgeLabel = null,
    bool SendSmsOnRedemption = false,
    decimal? FundedCost = null,
    decimal? EstimatedCost = null
);

//  Redemption 

public record RedemptionDto(
    int Id,
    int MemberId,
    string? MemberMobile,
    string? MemberFullName,
    int RewardTypeId,
    string RewardTypeName,
    int PointsSpent,
    decimal Value,
    string Status,
    string? CouponCode,
    DateTime? IssuedAt,
    DateTime? UsedAt,
    DateTime? ExpiresAt,
    string? RedeemedAtStoreName,
    int? RedeemedAtStoreId,
    DateTime CreatedAt,
    CouponTrackingDto? Tracking,
    // Snapshot of the reward's cost economics as they were at redemption time — never
    // recomputed from the (possibly since-edited) RewardType.
    decimal? FundedCost = null,
    decimal? EstimatedCost = null,
    // Store where the member signed up. Null when the member has no registration store.
    string? MemberRegStoreName = null
);

public record CouponTrackingDto(
    string CouponCode,
    string? ShopName,
    DateTime? ShippingDate,
    decimal? Price
);

public record UpsertCouponTrackingRequest(
    string? ShopName,
    DateTime? ShippingDate,
    decimal? Price,
    int? StoreId
);

public record CreateRedemptionRequest(
    [System.ComponentModel.DataAnnotations.Required] int MemberId,
    [System.ComponentModel.DataAnnotations.Required] int RewardTypeId,
    int? StoreId = null,
    [System.ComponentModel.DataAnnotations.Required] string IdempotencyKey = ""
);

public record UseRedemptionRequest(
    [System.ComponentModel.DataAnnotations.Required] int StoreId
);

//  Redemption OTP challenge/confirm (tiered coupons only) 

/// <summary>
/// Request to start a tax-audit-evidenced redemption of a tiered coupon (RewardType.RewardKind
/// == "Coupon" &amp;&amp; MemberCategoryId != null). Sends an OTP to the member's mobile and records
/// a RedemptionConfirmation evidence row. Does not deduct points or create a Redemption.
/// </summary>
public record ChallengeRedemptionRequest(
    [System.ComponentModel.DataAnnotations.Required] int MemberId,
    [System.ComponentModel.DataAnnotations.Required] int RewardTypeId
);

public record ChallengeRedemptionResponse(
    int ConfirmationId,
    string MobileNumber
);

/// <summary>
/// Completes a challenged tiered-coupon redemption: atomically consumes the OTP, then performs
/// the actual redemption (points deduction + Redemption row) and stamps the RedemptionConfirmation
/// evidence row as Confirmed.
/// </summary>
public record ConfirmRedemptionRequest(
    [System.ComponentModel.DataAnnotations.Required] int ConfirmationId,
    [System.ComponentModel.DataAnnotations.Required] string OtpCode,
    int? StoreId = null,
    [System.ComponentModel.DataAnnotations.Required] string IdempotencyKey = ""
);

/// <summary>
/// Tax-audit report payload for a single OTP-confirmed tiered-coupon redemption.
/// Assembled entirely from the immutable <c>RedemptionConfirmation</c> evidence row
/// (snapshotted at challenge/confirm time) plus the resulting Redemption's current
/// coupon lifecycle fields. Printable on the Web surface only.
/// </summary>
public record RedemptionAuditReportDto(
    int ConfirmationId,
    int CompanyId,
    string CompanyName,
    string? CompanyVatNumber,
    int MemberId,
    string MobileNumber,
    string? MemberFirstName,
    string? MemberLastName,
    int RewardTypeId,
    string RewardTypeName,
    string? TierName,
    int PointsBefore,
    int? PointsAfter,
    int PointsSpent,
    DateTime SmsSentAt,
    DateTime? ConfirmedAt,
    string Status,
    string? ProviderMessageId,
    int? RedemptionId,
    string? CouponCode,
    DateTime? IssuedAt,
    DateTime? UsedAt,
    DateTime? ExpiresAt,
    string? RedeemedAtStoreName,
    DateTime CreatedAt
);


//  Campaign 

// Removed duplicate CampaignDto - see campaign DTOs below

public record StoreStatsDto(
    int StoreId,
    int MembersRegistered,
    int TotalTransactions,
    int TotalPointsAwarded,
    int RewardsRedeemed,
    int TaxMachineCount
);

//  CompanyFuelCode 

public record CompanyFuelCodeDto(
    int Id,
    int CompanyId,
    string FuelCode,
    string? Description,
    int? StoreId = null,
    string? StoreName = null
);

public record SaveCompanyFuelCodeRequest(
    [Required] string FuelCode,
    string? Description = null,
    int? StoreId = null
);

//  BannedVat 

public record BannedVatDto(
    int Id,
    string VatNumber,
    string? Comment,
    DateTime CreatedAt,
    string? CreatedByUserId,
    int StoreId,
    string StoreName
);

public record CreateBannedVatRequest(
    [Required][RegularExpression(@"^\d{9}$", ErrorMessage = "VAT must be 9 digits")] string VatNumber,
    [Range(1, int.MaxValue)] int StoreId,
    string? Comment
);

//  Campaigns 

/// <summary>Campaign filter criteria for targeting members.</summary>
public record CampaignFilterDto
{
    // Store-Based Filters
    public List<int>? StoreIds { get; set; }
    public List<int>? StoreGroupIds { get; set; }
    public List<int>? ExcludeStoreIds { get; set; }
    public int? MinStoreVisits { get; set; }

    // Receipt-store filters: members who scanned receipts at the selected stores.
    // Unlike StoreIds, registration at a store does not count unless IncludeRegisteredAtStores is true.
    public List<int>? ReceiptStoreIds { get; set; }
    public int? MinReceiptsAtStores { get; set; }          // default 1
    public bool? RequireAllReceiptStores { get; set; }      // false/null = any selected store, true = each selected store
    public int? ReceiptStoresLastDays { get; set; }         // null = any time
    public bool? IncludeRegisteredAtStores { get; set; }
    public List<int>? ExcludeReceiptStoreIds { get; set; }  // ever scanned at any of these stores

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

/// <summary>Distinct active members with at least one receipt at a store (store picker hint).</summary>
public record CampaignStoreAudienceDto(int StoreId, int MemberCount);

/// <summary>Preview audience count and send plan before sending.</summary>
public record CampaignPreviewRequest(
    [Required] string Channel, // Sms | Email
    CampaignFilterDto? Filters,
    int PointsRuleId = 0,
    int ControlPercent = 10,
    string Kind = "Offer",
    // Offer target alternative to PointsRuleId (exactly one of the two for an Offer).
    int SpecialOfferId = 0,
    // Third alternative: a choice package (exactly one target for an Offer).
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
    [Required] string Name,
    [Required] string Channel, // Sms | Email
    [Required] string Content,
    string? Subject, // Required for Email, ignored for Sms
    CampaignFilterDto? Filters,
    DateTime? ScheduledAt, // null = send immediately (unless SaveAsDraft)
    int PointsRuleId = 0, // required for Offer; ignored for Announcement
    int ControlPercent = 10, // required 1-100 for Offer; ignored for Announcement
    string Kind = "Offer",
    bool SaveAsDraft = false,
    // Client-generated idempotency key. Guards against duplicate campaign creation from
    // a manual retry or double-submit of an uncertain send. Empty = no idempotency check.
    string? IdempotencyKey = null,
    // Offer target alternative to PointsRuleId (exactly one of the two for an Offer).
    int SpecialOfferId = 0,
    // Third alternative: a choice package (exactly one target for an Offer).
    int SpecialOfferPackageId = 0
);

/// <summary>Update a Draft or Scheduled campaign. ScheduledAt null reverts Scheduled to Draft.</summary>
public record UpdateCampaignRequest(
    [Required] string Name,
    [Required] string Channel,
    [Required] string Content,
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
    string Recipient,          // Phone or email
    string Status,             // Sent | Failed | Pending | ControlHoldout
    string? ErrorMessage,
    string? ProviderMessageId, // easysms.gr smsId — null for non-SMS channels
    DateTime? SentAt,
    DateTime CreatedAt,
    string? DeliveryStatus = null, // Delivered | Failed | Pending
    DateTime? DeliveredAt = null
);

/// <summary>Member's campaign participation history.</summary>
public record MemberCampaignDto(
    int CampaignId,
    string CampaignName,
    string Channel,
    string? Subject,
    string Status,       // Notification status: Sent | Failed | Pending
    DateTime? SentAt,
    DateTime CreatedAt
);

/// <summary>Measured lift/outcome summary for a campaign (read model for the dashboard).</summary>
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

/// <summary>One experiment group of a measured campaign. Absent until the evidence step has run.</summary>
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

/// <summary>
/// Live send-progress snapshot for a campaign, polled by the Blazor progress panel
/// while a background SMS/email dispatch job runs. Derived from campaign counters
/// and <c>NotificationLog</c> rows, so it is durable across job restarts.
/// </summary>
public record CampaignProgressDto(
    int CampaignId,
    string Status,            // Draft | Queued | Sending | Sent | Failed | Cancelled
    int TotalRecipients,      // treatment size (excludes ControlHoldout)
    int SentCount,            // accepted by provider
    int FailedCount,          // rejected + send-failed
    int ProcessedCount,       // SentCount + FailedCount
    bool IsComplete,          // status is a terminal state
    CampaignPreflightDto? Preflight = null
);

/// <summary>
/// Result of the zero-cost provider pre-flight (balance / IP-whitelist) performed
/// before a bulk SMS dispatch. <see cref="Services.CampaignService"/> surfaces this so the UI
/// can distinguish a provider/config failure from a partial send.
/// </summary>
public record CampaignPreflightDto(
    bool Ok,
    string Reason,            // Ok | CredentialsOrIp | ProviderError | InsufficientBalance
    decimal? Balance = null,
    string? Message = null
);

// ── Promotion (in-app Home cards; not messaging Campaign) ─────────────────────

/// <summary>
/// ActionType values: None | OpenReward | OpenRewards | OpenStores | OpenUrl
/// </summary>
public record PromotionDto(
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
    string? ActionUrl
);

public record SavePromotionRequest(
    [System.ComponentModel.DataAnnotations.Required] string Title,
    string? Subtitle = null,
    string? BadgeLabel = null,
    string? ImageUrl = null,
    string? ThumbnailUrl = null,
    int? MemberCategoryId = null,
    bool IsActive = true,
    DateTime? StartsAt = null,
    DateTime? EndsAt = null,
    int SortOrder = 0,
    string ActionType = "None",
    int? ActionRewardTypeId = null,
    string? ActionUrl = null
);

//  Special Offers

public record SpecialOfferDto(
    int Id,
    int CompanyId,
    string Name,
    string? Description,
    string ProductName,
    string? ProductDescription,
    decimal CashPrice,
    string TriggerType,
    decimal TriggerThreshold,
    int Priority,
    int? MaxUsesEver,
    int? UsesPerWindowCount,
    int? UsesPerWindowDays,
    int? MaxIssuesEver,
    int? MemberCategoryId,
    string? ImageUrl,
    string? ThumbnailUrl,
    string? TermsAndConditions,
    bool IsActive,
    DateTime? ValidFrom,
    DateTime? ValidTo,
    IEnumerable<string> FuelCodes,
    IEnumerable<SpecialOfferStoreDto> Stores,
    // Operator-only. null = unknown.
    decimal? UnitCost = null,
    // Choice package this offer is an option of (shared rule fields are then read-only).
    int? PackageId = null,
    string? PackageName = null,
    // Hours an issued coupon stays usable (capped by ValidTo). null = until ValidTo.
    int? CouponValidHours = null
);

public record SaveSpecialOfferRequest(
    [System.ComponentModel.DataAnnotations.Required] string Name,
    [System.ComponentModel.DataAnnotations.Required] string ProductName,
    decimal CashPrice,
    decimal TriggerThreshold,
    string? Description = null,
    string? ProductDescription = null,
    string TriggerType = "MinLitres",
    int Priority = 0,
    int? MaxUsesEver = null,
    int? UsesPerWindowCount = null,
    int? UsesPerWindowDays = null,
    int? MaxIssuesEver = null,
    int? MemberCategoryId = null,
    string? ImageUrl = null,
    string? ThumbnailUrl = null,
    string? TermsAndConditions = null,
    bool IsActive = true,
    DateTime? ValidFrom = null,
    DateTime? ValidTo = null,
    IEnumerable<string>? FuelCodes = null,
    decimal? UnitCost = null,
    // Create only: add the new offer as an option of this package (it inherits the shared rule
    // and stations). Ignored on update — use the package endpoints to regroup.
    int? PackageId = null,
    int? CouponValidHours = null
);

/// <summary>Participation + stock of one store in a special offer.</summary>
public record SpecialOfferStoreDto(
    int Id,
    int SpecialOfferId,
    int StoreId,
    string? StoreName,
    int Allocation,
    int RedeemedCount,
    int RemainingStock,
    int? MaxIssued,
    int IssueBuffer,
    int EffectiveMaxIssued,
    int LiveIssuedCount,
    bool IsActive
);

public record SaveSpecialOfferStoreRequest(
    [System.ComponentModel.DataAnnotations.Required] int StoreId,
    int Allocation,
    int? MaxIssued = null,
    int IssueBuffer = 0,
    bool IsActive = true
);

/// <summary>A single option the member may choose at POS.</summary>
public record SpecialOfferCouponDto(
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
    string? ProductDescription = null
);

/// <summary>The set of coupons a member may choose between at this store right now.</summary>
public record SpecialOfferCycleDto(
    string CycleKey,
    int MemberId,
    int StoreId,
    string QualifyingReceiptId,
    DateTime IssuedAt,
    DateTime? ExpiresAt,
    IEnumerable<SpecialOfferCouponDto> Options
);

/// <summary>
/// Member-facing view of an open cycle. Unlike <see cref="SpecialOfferCycleDto"/> (which is read
/// by POS, where the store is already known), this carries the store name because the phone has
/// no store context and the member needs to be told where to go.
/// </summary>
public record MemberSpecialOfferCycleDto(
    string CycleKey,
    int StoreId,
    string StoreName,
    string? StoreAddress,
    DateTime IssuedAt,
    DateTime? ExpiresAt,
    IEnumerable<SpecialOfferCouponDto> Options
);

public record UseSpecialOfferCouponRequest(
    [System.ComponentModel.DataAnnotations.Required] int StoreId,
    [System.ComponentModel.DataAnnotations.Required] string IdempotencyKey = ""
);

/// <summary>
/// Member-facing discovery view of a special offer the member could still unlock (a "catalog"
/// entry), as opposed to <see cref="MemberSpecialOfferCycleDto"/> which is an already-unlocked
/// coupon cycle. Returned only when the offer is active, in window, tier-eligible, has at least
/// one participating store with remaining stock, and the member is under their usage caps.
///
/// <see cref="TriggerType"/>/<see cref="TriggerThreshold"/> are raw so the client can render a
/// localized display string (e.g. "Fuel 30L+" or "Spend €50+") in the member's app language.
/// <see cref="StoreCount"/> tells the member how broadly it applies; <see cref="StoreName"/> is
/// populated only when the query is scoped to a single store.
/// </summary>
public record MemberSpecialOfferSummaryDto(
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
    string? TermsAndConditions = null
);

/// <summary>
/// A single "you almost qualified" teaser. Computed from the member's most recent
/// qualifying-type receipt within a short window whose value fell short of an active offer's
/// <see cref="MemberSpecialOfferSummaryDto.TriggerThreshold"/> by a small margin.
///
/// <see cref="Shortfall"/> is the remaining litres or euros needed. The client renders a
/// localized progress string (e.g. "6L more unlocks your €2 coffee") from the raw fields so it
/// honours the member's chosen app language.
/// </summary>
public record SpecialOfferNearMissDto(
    int OfferId,
    string Name,
    string ProductName,
    decimal CashPrice,
    string TriggerType,
    decimal TriggerThreshold,
    decimal Achieved,
    decimal Shortfall,
    string? ImageUrl,
    string? ThumbnailUrl
);

// ── Content Interactions (Promotion / SpecialOffer funnel: Impression/Click/Dismiss) ─────────

/// <summary>
/// One funnel event for a Promotion or SpecialOffer discovery card.
/// ContentType: "Promotion" | "SpecialOffer". EventType: "Impression" | "Click" | "Dismiss".
/// There is deliberately no "Conversion" value — conversions are read from the existing
/// authoritative records (<c>Redemption</c>, <c>SpecialOfferCoupon</c>), never duplicated here.
/// </summary>
public record RecordInteractionRequest(
    [System.ComponentModel.DataAnnotations.Required] string ContentType,
    [System.ComponentModel.DataAnnotations.Required] int ContentId,
    [System.ComponentModel.DataAnnotations.Required] string EventType,
    int? StoreId = null,
    DateTime? OccurredAt = null
);

public record RecordInteractionBatchRequest(
    [System.ComponentModel.DataAnnotations.Required] IReadOnlyList<RecordInteractionRequest> Interactions
);
