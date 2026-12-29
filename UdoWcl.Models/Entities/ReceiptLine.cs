namespace UdoWcl.Models.Entities;

/// <summary>
/// One product line of a receipt. Written only by <c>ReceiptLineCapture</c> and only when the company's
/// <see cref="RewardScheme.LineCaptureMode"/> allows it. Amounts are null when the provider does not give them.
/// </summary>
public class ReceiptLine
{
    public long Id { get; set; }
    public string ReceiptId { get; set; } = null!;
    /// <summary>1-based position on the receipt.</summary>
    public int LineNumber { get; set; }
    /// <summary>Null when product names are not stored, the line has no name, or the name could not be saved.</summary>
    public int? ProductId { get; set; }
    public decimal Quantity { get; set; }
    /// <summary>Unit exactly as the provider reports it. Not comparable between providers.</summary>
    public string? UnitCode { get; set; }
    public decimal? NetAmount { get; set; }
    public decimal? VatPercent { get; set; }
    public decimal? VatAmount { get; set; }
    /// <summary>Net plus VAT, unrounded (4 decimals).</summary>
    public decimal? GrossAmount { get; set; }

    public Receipt Receipt { get; set; } = null!;
    public CompanyProduct? Product { get; set; }
}
