namespace UdoWcl.ApiService.DTOs;

// Special-offer monitoring (operator reporting). All figures are computed exclusively by
// SpecialOfferReportService — see that class for the metric definitions. Dates are UTC
// except the From/To range bounds, which are Europe/Athens calendar dates (inclusive).

/// <summary>One row of the operator's special-offer list: status + headline usage for the range.</summary>
public record SpecialOfferReportSummaryDto(
    int OfferId,
    string Name,
    string ProductName,
    // Inactive | Scheduled | Ended | OutOfStock | Live
    string Status,
    int Issued,
    int Used,
    // null when fewer than the minimum number of coupons have a known outcome.
    decimal? TakeUpPercent,
    decimal CashCollected,
    int StockLeft,
    // null when recent usage is too low to project.
    int? DaysOfCover,
    bool IsLowStock,
    int ParticipatingStores);

/// <summary>Full monitoring view of one offer for the requested date range.</summary>
public record SpecialOfferReportDto(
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
    SpecialOfferReportTotalsDto Totals,
    List<SpecialOfferDailyPointDto> Daily,
    List<SpecialOfferStoreReportDto> Stores,
    List<SpecialOfferCashierReportDto> Cashiers);

/// <summary>
/// Headline figures. <see cref="Issued"/>, <see cref="Expired"/>, <see cref="PickedAnother"/>,
/// <see cref="Voided"/>, <see cref="StillOpen"/> and <see cref="CohortUsed"/> describe coupons
/// ISSUED in the range; <see cref="Used"/>, <see cref="UniqueMembers"/> and
/// <see cref="CashCollected"/> describe coupons USED in the range — so Used may exceed Issued.
/// </summary>
public record SpecialOfferReportTotalsDto(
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
    // Sum of the unit-cost snapshots of coupons USED in the range (known costs only).
    decimal ProductCost = 0,
    // Coupons USED in the range whose unit cost was unknown at issue.
    int CostUnknownCount = 0);

/// <summary>Coupons issued / used on one Europe/Athens calendar day.</summary>
public record SpecialOfferDailyPointDto(DateOnly Date, int Issued, int Used);

public record SpecialOfferStoreReportDto(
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

public record SpecialOfferCashierReportDto(string? UserId, string Name, int Used);

// ── Choice packages ──────────────────────────────────────────────────────────────
// Measured per qualifying purchase ("cycle"), never per option coupon: one purchase that
// unlocked three options is one opportunity, and picking any option is one success.
// Every figure describes cycles ISSUED in the range (and what became of them).

public record SpecialOfferPackageReportDto(
    int PackageId,
    string Name,
    // Inactive | Scheduled | Ended | OutOfStock | Live
    string Status,
    bool IsActive,
    DateTime? ValidFrom,
    DateTime? ValidTo,
    DateOnly From,
    DateOnly To,
    SpecialOfferPackageReportTotalsDto Totals,
    List<SpecialOfferPackageOptionReportDto> Options,
    List<SpecialOfferPackageStationReportDto> Stations);

public record SpecialOfferPackageReportTotalsDto(
    int Cycles,
    // The member picked one of the package's options.
    int UsedCycles,
    int ExpiredCycles,
    // The member used a competing, non-package offer from the same purchase instead.
    int LostToOtherOfferCycles,
    // Receipt reversed / cancelled by an operator: excluded from every rate.
    int VoidedCycles,
    int OpenCycles,
    // Used ÷ (Used + Expired) cycles; null below the minimum number of outcomes.
    decimal? TakeUpPercent,
    // Cycles in which every current option was offered (none switched off or sold out).
    int FullChoiceCycles,
    decimal? FullChoicePercent,
    int UniqueMembers,
    decimal CashCollected,
    // Known unit costs of the options picked.
    decimal ProductCost,
    // Picked options whose unit cost was unknown at issue.
    int CostUnknownCount,
    // ProductCost − CashCollected (what the deal cost the company); null while any cost is unknown.
    decimal? NetCost,
    int StockLeft);

public record SpecialOfferPackageOptionReportDto(
    int SpecialOfferId,
    string Name,
    string ProductName,
    decimal CashPrice,
    decimal? UnitCost,
    // Cycles in which this option was offered.
    int Offered,
    // Cycles in which the member picked this option.
    int Chosen,
    // Chosen ÷ all used cycles; null when no cycle was used.
    decimal? ChoiceSharePercent,
    decimal CashCollected,
    decimal ProductCost,
    int CostUnknownCount,
    int StockLeft,
    // Package stations where this option cannot be issued right now (switched off or sold out).
    int StationsUnavailableNow,
    // false when the offer has since been removed from the package (history is kept).
    bool IsCurrentOption);

public record SpecialOfferPackageStationReportDto(
    int StoreId,
    string StoreName,
    int Cycles,
    int UsedCycles,
    int FullChoiceCycles,
    decimal? TakeUpPercent,
    // Options that cannot be issued here right now (switched off or sold out).
    int OptionsUnavailableNow);

/// <summary>
/// Filter for the coupon search ("Who used it") and its CSV export. Bound from the query
/// string for search and from the JSON body for export.
/// </summary>
public record SpecialOfferCouponSearchFilter
{
    public int? OfferId { get; init; }
    public int? StoreId { get; init; }
    /// <summary>Issued | Used | Expired | Cancelled. Issued/Expired use the effective status.</summary>
    public string? Status { get; init; }
    /// <summary>SiblingUsed | ReceiptReversed | AdminCancelled</summary>
    public string? CancelReason { get; init; }
    /// <summary>Which timestamp From/To apply to: Issued (default) or Used.</summary>
    public string? DateField { get; init; }
    /// <summary>Europe/Athens calendar date, inclusive.</summary>
    public DateOnly? From { get; init; }
    /// <summary>Europe/Athens calendar date, inclusive.</summary>
    public DateOnly? To { get; init; }
    /// <summary>Matches mobile number, surname (case-insensitive) or the qualifying receipt id.</summary>
    public string? Search { get; init; }
}

public record SpecialOfferCouponSearchRowDto(
    int Id,
    int SpecialOfferId,
    string OfferName,
    string ProductName,
    decimal CashPrice,
    // Effective status: an Issued coupon past its expiry is reported as Expired.
    string Status,
    string? CancelReason,
    DateTime IssuedAt,
    DateTime? UsedAt,
    DateTime? ExpiresAt,
    int StoreId,
    string StoreName,
    int MemberId,
    string? MemberName,
    // Full mobile number (operators are allowed to see it). null for deleted members.
    string? MobileNumber,
    bool IsDeletedMember,
    string? CashierName,
    string QualifyingReceiptId);
