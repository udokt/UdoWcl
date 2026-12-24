namespace UdoWcl.Web.Models;

public record PointsRuleDialogRow(
    int Id, int CompanyId, string Name, string? Description, string TriggerType,
    int? ProductCategoryId, string? ProductCategoryName,
    int? MemberCategoryId, string? MemberCategoryName,
    decimal BasePointsPerUnit, decimal Multiplier, string? Unit, int BonusPoints,
    int Priority, DateTime? ValidFrom, DateTime? ValidTo, bool IsActive, int? SchemeId,
    List<string>? FuelCodes, List<int>? ExcludedStoreIds = null);

public record RewardTypeDialogRow(
    int Id, int CompanyId, string Name, string? Description,
    int PointsCost, decimal Value, string? SvgIcon,
    int? MemberCategoryId, string? MemberCategoryName,
    bool IsActive, DateTime? ValidFrom, DateTime? ValidTo,
    string RewardKind, string? TermsAndConditions, int? MaxRedemptionsPerMember,
    int? MaxIssuedPerMember,
    string? ImageUrl, string? ThumbnailUrl, string? ShortDescription, string? BadgeLabel,
    bool SendSmsOnRedemption,
    decimal? FundedCost = null, decimal? EstimatedCost = null);

public record MemberCategoryDialogRow(
    int Id, int CompanyId, string Name, string? Description,
    string? BadgeIconUrl, int MinLifeTimePoints, int ValidationWindowMonths, int MemberCount,
    bool SendSmsOnTierUpgrade);

public record FuelCodeDialogRow(
    int Id, int CompanyId, string FuelCode, string? Description,
    int? StoreId = null, string? StoreName = null);

public record PromotionDialogRow(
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
    string? ActionUrl);
