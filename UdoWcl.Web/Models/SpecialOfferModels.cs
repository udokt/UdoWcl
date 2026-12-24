namespace UdoWcl.Web.Models;

/// <summary>Read model for a special offer, mirroring <c>SpecialOfferDto</c> on the API.</summary>
public record SpecialOfferRow(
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
    List<string> FuelCodes,
    List<SpecialOfferStoreRow> Stores,
    // What one unit of the product costs the company (operator-only; never shown in the app).
    decimal? UnitCost = null,
    // Set when the offer is an option of a choice package that owns its shared rule.
    int? PackageId = null,
    string? PackageName = null,
    // Hours an issued coupon stays usable (capped by ValidTo). null = until ValidTo.
    int? CouponValidHours = null);

/// <summary>Participation + stock of one store in a special offer.</summary>
public record SpecialOfferStoreRow(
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
    bool IsActive);

/// <summary>A single coupon option issued in a cycle.</summary>
public record SpecialOfferCouponRow(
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
    string? ProductDescription = null);

/// <summary>The set of coupons a member may choose between at a store right now.</summary>
public record SpecialOfferCycleRow(
    string CycleKey,
    int MemberId,
    int StoreId,
    string QualifyingReceiptId,
    DateTime IssuedAt,
    DateTime? ExpiresAt,
    List<SpecialOfferCouponRow> Options);

/// <summary>
/// Dialog content for creating/editing a special offer. <paramref name="PackageId"/> creates the
/// new offer directly as an option of that package.
/// </summary>
public record SpecialOfferDialogRow(int CompanyId, SpecialOfferRow? Offer, int? PackageId = null, string? PackageName = null);

/// <summary>
/// Dialog content for managing per-store stock of a special offer. Stations of a package option
/// are managed by the package, so only stock and the on/off switch can be edited.
/// </summary>
public record SpecialOfferStoresDialogRow(int CompanyId, int SpecialOfferId, string OfferName, bool ManagedByPackage = false);

// ── Choice packages (mirror SpecialOfferPackageDtos on the API) ──

public record SpecialOfferPackageRow(
    int Id,
    int CompanyId,
    string Name,
    string? Description,
    string TriggerType,
    decimal TriggerThreshold,
    List<string> FuelCodes,
    int? MaxUsesEver,
    int? UsesPerWindowCount,
    int? UsesPerWindowDays,
    int? MaxIssuesEver,
    int? MemberCategoryId,
    bool IsActive,
    DateTime? ValidFrom,
    DateTime? ValidTo,
    List<SpecialOfferPackageOptionRow> Options,
    List<SpecialOfferPackageStationRow> Stations,
    List<string> Drift,
    int? CouponValidHours = null);

public record SpecialOfferPackageOptionRow(
    int SpecialOfferId, string Name, string ProductName, decimal CashPrice, decimal? UnitCost, int Priority);

public record SpecialOfferPackageStationRow(
    int StoreId, string? StoreName, List<SpecialOfferPackageStationOptionRow> Options, bool FullChoice);

public record SpecialOfferPackageStationOptionRow(
    int SpecialOfferId,
    int Allocation,
    int RedeemedCount,
    int RemainingStock,
    int? MaxIssued,
    int IssueBuffer,
    int LiveIssuedCount,
    bool IsActive,
    bool Available);

/// <summary>Dialog content for creating/editing a package (null = new).</summary>
public record SpecialOfferPackageDialogRow(int CompanyId, SpecialOfferPackageRow? Package, List<SpecialOfferRow> Offers);

/// <summary>Dialog content for the per-station stock and on/off grid of a package.</summary>
public record SpecialOfferPackageStationsDialogRow(int CompanyId, int PackageId);

public record SpecialOfferPackageReportModel(
    int PackageId,
    string Name,
    string Status,
    bool IsActive,
    DateTime? ValidFrom,
    DateTime? ValidTo,
    DateOnly From,
    DateOnly To,
    SpecialOfferPackageReportTotalsModel Totals,
    List<SpecialOfferPackageOptionReportModel> Options,
    List<SpecialOfferPackageStationReportModel> Stations);

public record SpecialOfferPackageReportTotalsModel(
    int Cycles,
    int UsedCycles,
    int ExpiredCycles,
    int LostToOtherOfferCycles,
    int VoidedCycles,
    int OpenCycles,
    decimal? TakeUpPercent,
    int FullChoiceCycles,
    decimal? FullChoicePercent,
    int UniqueMembers,
    decimal CashCollected,
    decimal ProductCost,
    int CostUnknownCount,
    decimal? NetCost,
    int StockLeft);

public record SpecialOfferPackageOptionReportModel(
    int SpecialOfferId,
    string Name,
    string ProductName,
    decimal CashPrice,
    decimal? UnitCost,
    int Offered,
    int Chosen,
    decimal? ChoiceSharePercent,
    decimal CashCollected,
    decimal ProductCost,
    int CostUnknownCount,
    int StockLeft,
    int StationsUnavailableNow,
    bool IsCurrentOption);

public record SpecialOfferPackageStationReportModel(
    int StoreId,
    string StoreName,
    int Cycles,
    int UsedCycles,
    int FullChoiceCycles,
    decimal? TakeUpPercent,
    int OptionsUnavailableNow);

// ── Monitoring (mirrors SpecialOfferReportDtos on the API; figures are computed there) ──

public record SpecialOfferReportSummaryRow(
    int OfferId,
    string Name,
    string ProductName,
    string Status,
    int Issued,
    int Used,
    decimal? TakeUpPercent,
    decimal CashCollected,
    int StockLeft,
    int? DaysOfCover,
    bool IsLowStock,
    int ParticipatingStores);

public record SpecialOfferReportModel(
    int OfferId,
    string Name,
    string ProductName,
    decimal CashPrice,
    string Status,
    bool IsActive,
    DateTime? ValidFrom,
    DateTime? ValidTo,
    DateOnly From,
    DateOnly To,
    SpecialOfferReportTotalsModel Totals,
    List<SpecialOfferDailyPointModel> Daily,
    List<SpecialOfferStoreReportModel> Stores,
    List<SpecialOfferCashierReportModel> Cashiers);

public record SpecialOfferReportTotalsModel(
    int Issued,
    int Used,
    int CohortUsed,
    int Expired,
    int PickedAnother,
    int Voided,
    int StillOpen,
    decimal? TakeUpPercent,
    int UniqueMembers,
    decimal CashCollected,
    int StockLeft,
    int? DaysOfCover,
    bool IsLowStock,
    decimal ProductCost = 0,
    int CostUnknownCount = 0);

public record SpecialOfferDailyPointModel(DateOnly Date, int Issued, int Used);

public record SpecialOfferStoreReportModel(
    int StoreId,
    string StoreName,
    bool IsActive,
    int Allocation,
    int Redeemed,
    int Remaining,
    int Issued,
    int Used,
    decimal? TakeUpPercent,
    DateTime? LastUsedAt,
    bool IsLowStock);

public record SpecialOfferCashierReportModel(string? UserId, string Name, int Used);

/// <summary>Filter for the coupon search and CSV export (Athens calendar dates, inclusive).</summary>
public record SpecialOfferCouponSearchFilterModel
{
    public int? OfferId { get; init; }
    public int? StoreId { get; init; }
    public string? Status { get; init; }
    public string? CancelReason { get; init; }
    public string? DateField { get; init; }
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
    public string? Search { get; init; }
}

public record SpecialOfferCouponSearchRow(
    int Id,
    int SpecialOfferId,
    string OfferName,
    string ProductName,
    decimal CashPrice,
    string Status,
    string? CancelReason,
    DateTime IssuedAt,
    DateTime? UsedAt,
    DateTime? ExpiresAt,
    int StoreId,
    string StoreName,
    int MemberId,
    string? MemberName,
    string? MobileNumber,
    bool IsDeletedMember,
    string? CashierName,
    string QualifyingReceiptId);

public record SpecialOfferCouponSearchPage(
    List<SpecialOfferCouponSearchRow> Items, int TotalCount, int Page, int PageSize);
