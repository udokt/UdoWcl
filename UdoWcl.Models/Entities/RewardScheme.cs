using UdoWcl.Models.Entities.Base;
using UdoWcl.Models.Enums;

namespace UdoWcl.Models.Entities;

/// <summary>Company-level configuration for the loyalty reward programme.</summary>
public class RewardScheme : BaseEntity
{
    public int Id { get; set; }
    public int CompanyId { get; set; }

    // ──── Branding ────────────────────────────────────────────────────────────────────────
    /// <summary>Display name for points currency, e.g. "Points", "Stars", "Λίτρα".</summary>
    public string PointsCurrencyName { get; set; } = "Points";
    public bool IsActive { get; set; } = true;

    // ──── Earning defaults (overridden per PointsRule) ──────────────────────────────────────
    public decimal DefaultPointsPerEuro   { get; set; } = 1m;
    public decimal DefaultPointsPerLitre  { get; set; } = 1m;
    /// <summary>Minimum receipt value in euros required to earn points.</summary>
    public decimal MinReceiptValueEuro { get; set; } = 0m;
    /// <summary>Maximum number of receipts per calendar day (by receipt date) a member can submit. null = unlimited.</summary>
    public int? MaxReceiptsPerDay { get; set; }
    /// <summary>Maximum number of days before a member's registration date that a receipt is still allowed to be scanned. null = no restriction.</summary>
    public int? MaxReceiptAgeDaysBeforeRegistration { get; set; }
    /// <summary>Maximum number of days a receipt can be dated in the past relative to today. null = no restriction.</summary>
    public int? MaxReceiptAgeDays { get; set; }

    // ──── AADE small-receipt same-day cap ─────────────────────────────────────────────────
    /// <summary>
    /// For AADE-provider receipts only: maximum number of same-day (by ReceiptDateTime.Date)
    /// receipts with TotalValue below <see cref="AadeSmallReceiptThresholdEuro"/> a member can scan.
    /// null = no restriction.
    /// </summary>
    public int? AadeSmallReceiptMaxPerDay { get; set; }
    /// <summary>Euro threshold (exclusive upper bound) below which a receipt counts as "small" for the AADE same-day cap. Default 10.</summary>
    public decimal AadeSmallReceiptThresholdEuro { get; set; } = 10m;

    // ──── Redemption ────────────────────────────────────────────────────────────────────────
    public int MinPointsToRedeem  { get; set; } = 100;
    /// <summary>Redemptions must be a multiple of this value.</summary>
    public int RedeemStepPoints   { get; set; } = 50;

    /// <summary>
    /// Explicit monetary value of one point in euros, used to cost points awarded by campaigns
    /// when measuring lift. null = unset, in which case the value is inferred from active
    /// reward-type redemption economics (avg Value / PointsCost).
    /// </summary>
    public decimal? EuroPerPoint { get; set; }

    // ──── Expiry ────────────────────────────────────────────────────────────────────────────
    /// <summary>Rolling | Anniversary | None</summary>
    public string ExpiryPolicy { get; set; } = "None";
    /// <summary>Months before points expire. null = never expires.</summary>
    public int? ExpiryMonths { get; set; }

    // ──── Tier management ───────────────────────────────────────────────────────────────────
    public bool AutoUpgradeTier   { get; set; } = true;
    public bool AutoDowngradeTier { get; set; } = false;

    // ──── Rounding ──────────────────────────────────────────────────────────────────────────
    /// <summary>How calculated points are rounded. "Down" = floor (default), "Up" = ceiling.</summary>
    public string PointsRoundingMode { get; set; } = "Down";

    // ──── AADE Verification ──────────────────────────────────────────────────────────────────────────────
    /// <summary>Maximum number of times the AADE retry job will re-check a pending receipt before marking it Failed.</summary>
    public int AadeRetryMaxCount { get; set; } = 5;

    // ──── Receipt lines ─────────────────────────────────────────────────────────────────────
    /// <summary>What is stored about receipt lines. Off for sensitive trades such as pharmacies.</summary>
    public LineCaptureMode LineCaptureMode { get; set; } = LineCaptureMode.Off;
    /// <summary>
    /// Months a receipt's lines are kept, counted from the receipt date. Required before capture can be
    /// enabled, and still applied after it is turned off.
    /// </summary>
    public int? ReceiptLineRetentionMonths { get; set; }

    public Company Company { get; set; } = null!;
}
