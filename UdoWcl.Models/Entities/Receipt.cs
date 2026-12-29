namespace UdoWcl.Models.Entities;

using UdoWcl.Models.Enums;

public class Receipt
{
    /// <summary>Transaction ID from the tax machine / QR</summary>
    public string Id { get; set; } = null!;
    public int MemberId { get; set; }
    public int StoreId { get; set; }
    public string TaxMachineSerial { get; set; } = null!;
    public int? ProductCategoryId { get; set; }
    public int? PointsRuleId { get; set; }
    public decimal TotalValue { get; set; }
    public double Litres { get; set; }
    public string? FuelCode { get; set; }
    public string? Provider { get; set; }
    public string? StoreVatNumber { get; set; }
    /// <summary>Buyer VAT from S1/einvoice receipts — null for AADE/Epsilon.</summary>
    public string? MemberVatNumber { get; set; }
    public string? QrUrl { get; set; }
    /// <summary>Operator | Member</summary>
    public string ScannedBy { get; set; } = "Operator";
    /// <summary>PosTerminal | AndroidApp | IosApp | WebOperator | WebMember</summary>
    public ScanSource ScanSource { get; set; } = ScanSource.PosTerminal;
    public int PointsAwarded { get; set; } = 0;
    public DateTime ReceiptDateTime { get; set; }
    /// <summary>myDATA code or printed title, as read from the provider. Null when not found.</summary>
    public string? DocumentType { get; set; }
    /// <summary>
    /// Lines the provider returned at scan time (0 = none, e.g. AADE). Null when line capture was off.
    /// Kept after the lines themselves are deleted by the retention job.
    /// </summary>
    public int? LineCount { get; set; }
    public ReceiptLinesStatus LinesStatus { get; set; } = ReceiptLinesStatus.None;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<ReceiptLine> Lines { get; set; } = [];
    public Member Member { get; set; } = null!;
    public Store Store { get; set; } = null!;
    public TaxMachine TaxMachine { get; set; } = null!;
    public ProductCategory? ProductCategory { get; set; }
    public PointsRule? PointsRule { get; set; }
}
