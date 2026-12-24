namespace UdoWcl.Web.Models;

/// <summary>
/// Printable tax-audit evidence for a single OTP-confirmed tiered-coupon redemption.
/// Mirrors UdoWcl.ApiService.DTOs.RedemptionAuditReportDto.
/// </summary>
public class RedemptionAuditReportModel
{
    public int ConfirmationId { get; set; }
    public int CompanyId { get; set; }
    public string CompanyName { get; set; } = string.Empty;
    public string? CompanyVatNumber { get; set; }
    public int MemberId { get; set; }
    public string MobileNumber { get; set; } = string.Empty;
    public string? MemberFirstName { get; set; }
    public string? MemberLastName { get; set; }
    public int RewardTypeId { get; set; }
    public string RewardTypeName { get; set; } = string.Empty;
    public string? TierName { get; set; }
    public int PointsBefore { get; set; }
    public int? PointsAfter { get; set; }
    public int PointsSpent { get; set; }
    public DateTime SmsSentAt { get; set; }
    public DateTime? ConfirmedAt { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? ProviderMessageId { get; set; }
    public int? RedemptionId { get; set; }
    public string? CouponCode { get; set; }
    public DateTime? IssuedAt { get; set; }
    public DateTime? UsedAt { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public string? RedeemedAtStoreName { get; set; }
    public DateTime CreatedAt { get; set; }
}
