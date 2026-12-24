using System.ComponentModel.DataAnnotations;

namespace UdoWcl.ApiService.DTOs;

// Choice packages ("one purchase unlocks several options, the member picks one").
// Operator-only: none of these types are ever sent to the mobile apps.

public record SpecialOfferPackageDto(
    int Id,
    int CompanyId,
    string Name,
    string? Description,
    string TriggerType,
    decimal TriggerThreshold,
    IEnumerable<string> FuelCodes,
    int? MaxUsesEver,
    int? UsesPerWindowCount,
    int? UsesPerWindowDays,
    int? MaxIssuesEver,
    int? MemberCategoryId,
    bool IsActive,
    DateTime? ValidFrom,
    DateTime? ValidTo,
    IEnumerable<SpecialOfferPackageOptionDto> Options,
    IEnumerable<SpecialOfferPackageStationDto> Stations,
    // Options whose copy of the shared rule or station set no longer matches the package.
    // Should always be empty (the API keeps them in sync); a campaign refuses to target a
    // package that has drift.
    IEnumerable<string> Drift,
    // Hours an issued coupon stays usable (capped by ValidTo). null = until ValidTo.
    int? CouponValidHours = null
);

public record SpecialOfferPackageOptionDto(
    int SpecialOfferId,
    string Name,
    string ProductName,
    decimal CashPrice,
    decimal? UnitCost,
    int Priority
);

/// <summary>One station of a package with every option's stock and switch at that station.</summary>
public record SpecialOfferPackageStationDto(
    int StoreId,
    string? StoreName,
    IEnumerable<SpecialOfferPackageStationOptionDto> Options,
    // Every option can be issued here right now (switched on and not sold out).
    bool FullChoice
);

public record SpecialOfferPackageStationOptionDto(
    int SpecialOfferId,
    int Allocation,
    int RedeemedCount,
    int RemainingStock,
    int? MaxIssued,
    int IssueBuffer,
    int LiveIssuedCount,
    bool IsActive,
    // Switched on and below the issue cap, i.e. a qualifying purchase here would offer it.
    bool Available
);

public record SaveSpecialOfferPackageRequest(
    [Required] string Name,
    decimal TriggerThreshold,
    string? Description = null,
    string TriggerType = "MinLitres",
    IEnumerable<string>? FuelCodes = null,
    int? MaxUsesEver = null,
    int? UsesPerWindowCount = null,
    int? UsesPerWindowDays = null,
    int? MaxIssuesEver = null,
    int? MemberCategoryId = null,
    bool IsActive = true,
    DateTime? ValidFrom = null,
    DateTime? ValidTo = null,
    // Create only: existing offers to group. They take this shared rule; their own product,
    // price, cost and per-station stock are kept.
    IEnumerable<int>? OfferIds = null,
    int? CouponValidHours = null
);

public record AddSpecialOfferPackageOptionsRequest([Required] IEnumerable<int> OfferIds);

/// <summary>
/// Adds a station to every option of the package, or updates it. Options not listed keep
/// their existing row; options with no row get one switched off with zero stock.
/// </summary>
public record SaveSpecialOfferPackageStationRequest(
    [Required] int StoreId,
    IEnumerable<SaveSpecialOfferPackageStationOptionRequest>? Options = null
);

public record SaveSpecialOfferPackageStationOptionRequest(
    int SpecialOfferId,
    int Allocation,
    int? MaxIssued = null,
    int IssueBuffer = 0,
    bool IsActive = true
);
