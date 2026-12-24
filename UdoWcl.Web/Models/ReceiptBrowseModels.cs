namespace UdoWcl.Web.Models;

// ── Receipt browser (operator/admin web view) ──────────────────────────────
// Mirrors ReceiptBrowseDto / ReceiptBrowseSummaryDto / ReceiptBrowseResult from the API.

public class ReceiptBrowseModel
{
    public string Id { get; set; } = string.Empty;
    public DateTime ReceiptDateTime { get; set; }
    public int StoreId { get; set; }
    public string? StoreName { get; set; }
    public int MemberId { get; set; }
    public string? MemberName { get; set; }
    public string? MemberMobile { get; set; }
    public string TaxMachineSerial { get; set; } = string.Empty;
    public decimal TotalValue { get; set; }
    public int PointsAwarded { get; set; }
    public string? Provider { get; set; }
    public string? QrUrl { get; set; }
    public int ScanSource { get; set; }
    public DateTime CreatedAt { get; set; }
    public string? PointsRuleName { get; set; }

    public string MemberDisplay =>
        string.IsNullOrWhiteSpace(MemberName) ? (MemberMobile ?? $"#{MemberId}") : MemberName!;

    public string MaskedMobile =>
        string.IsNullOrWhiteSpace(MemberMobile) || MemberMobile!.Length < 4
            ? (MemberMobile ?? string.Empty)
            : $"{MemberMobile[..3]}***{MemberMobile[^3..]}";
}

public record ReceiptDetailDialogRow(int CompanyId, ReceiptBrowseModel Receipt);

public class ReceiptBrowseSummaryModel
{
    public int Count { get; set; }
    public decimal TotalValue { get; set; }
    public long TotalPoints { get; set; }
}

public class ReceiptBrowseResultModel
{
    public PagedResultModel<ReceiptBrowseModel> Page { get; set; } = new();
    public ReceiptBrowseSummaryModel? Summary { get; set; }
}
