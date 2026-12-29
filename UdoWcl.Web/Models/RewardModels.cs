namespace UdoWcl.Web.Models;

public record TierNotificationRecipientRow(int Id, int MemberCategoryId, string Email, string? Name);

public record TierNotificationRecipientsDialogModel(int CompanyId, int MemberCategoryId, string MemberCategoryName);

public class RewardSchemeModel
{
    public string PointsCurrencyName    { get; set; } = "Points";
    public bool   IsActive              { get; set; } = true;
    public decimal DefaultPointsPerEuro  { get; set; } = 1m;
    public decimal DefaultPointsPerLitre { get; set; } = 1m;
    public decimal MinReceiptValueEuro  { get; set; } = 0m;
    public int?   MaxReceiptsPerDay     { get; set; }
    public int?   MaxReceiptAgeDaysBeforeRegistration { get; set; }
    public int?   MaxReceiptAgeDays     { get; set; }
    public int?   AadeSmallReceiptMaxPerDay      { get; set; }
    public decimal AadeSmallReceiptThresholdEuro { get; set; } = 10m;
    public int    MinPointsToRedeem     { get; set; } = 100;
    public int    RedeemStepPoints      { get; set; } = 50;
    public decimal? EuroPerPoint        { get; set; }
    public string ExpiryPolicy          { get; set; } = "None";
    public int?   ExpiryMonths          { get; set; }
    public bool   AutoUpgradeTier       { get; set; } = true;
    public bool   AutoDowngradeTier     { get; set; } = false;
    public string PointsRoundingMode    { get; set; } = "Down";
    public int    AadeRetryMaxCount     { get; set; } = 5;
    public string LineCaptureMode       { get; set; } = "Off";
    public int?   ReceiptLineRetentionMonths { get; set; }
}

public class PointsRuleModel
{
    public int     Id                 { get; set; }
    public string  Name               { get; set; } = string.Empty;
    public string? Description        { get; set; }
    public string  TriggerType        { get; set; } = "PerEuro";
    public int?    ProductCategoryId  { get; set; }
    public int?    MemberCategoryId   { get; set; }
    public decimal BasePointsPerUnit  { get; set; } = 1m;
    public decimal Multiplier         { get; set; } = 1m;
    public string? Unit               { get; set; }
    public int     BonusPoints        { get; set; } = 0;
    public int     Priority           { get; set; } = 0;
    public DateTime? ValidFrom        { get; set; }
    public DateTime? ValidTo          { get; set; }
    public bool    IsActive           { get; set; } = true;
}

public class MemberCategoryModel
{
    public int     Id                 { get; set; }
    public string  Name               { get; set; } = string.Empty;
    public string? Description        { get; set; }
    public string? BadgeIconUrl       { get; set; }
    public int     MinLifeTimePoints  { get; set; } = 0;
}

public class RewardTypeModel
{
    public int     Id                        { get; set; }
    public string  Name                      { get; set; } = string.Empty;
    public string? Description               { get; set; }
    public int     PointsCost                { get; set; } = 100;
    public decimal Value                     { get; set; } = 0m;
    public decimal? FundedCost               { get; set; }
    public decimal? EstimatedCost            { get; set; }
    public int?    MemberCategoryId          { get; set; }
    public bool    IsActive                  { get; set; } = true;
    public DateTime? ValidFrom               { get; set; }
    public DateTime? ValidTo                 { get; set; }
    public string  RewardKind                { get; set; } = "Discount";
    public string? TermsAndConditions        { get; set; }
    public int?    MaxRedemptionsPerMember   { get; set; }
    public string? ImageUrl                  { get; set; }
    public string? ShortDescription          { get; set; }
    public string? BadgeLabel                { get; set; }
}
