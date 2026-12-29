namespace UdoWcl.ApiService.EngineNo9;

/// <summary>One product line as printed on the receipt.</summary>
public record ScanLine(string Description, double Quantity);

/// <summary>Parsed receipt data returned by any provider.</summary>
public class ScanResult
{
    public string Provider { get; init; } = string.Empty;
    public string TransactionId { get; init; } = string.Empty;
    public string SerialNumber { get; init; } = string.Empty;
    public string VatNumber { get; init; } = string.Empty;
    /// <summary>VAT number of the receipt buyer. Set by S1, Eskap, and Epsilon-family providers. Null on retail receipts, including AADE.</summary>
    public string? MemberVatNumber { get; init; }
    public decimal TotalValue { get; init; }
    /// <summary>Quantity read without knowing which lines are fuel. Use <c>ReceiptFuelClassifier</c> for the litres to process.</summary>
    public double Litres { get; init; }
    /// <summary>First line's description. Use <c>ReceiptFuelClassifier</c> for the fuel code to process.</summary>
    public string? FuelCode { get; init; }
    /// <summary>Product lines. Empty for AADE, which does not publish them.</summary>
    public IReadOnlyList<ScanLine> Lines { get; init; } = [];
    /// <summary>myDATA code (e.g. "11.1") for S1 and Epsilon-family providers, the printed Greek title for ESKAP. Null when not found.</summary>
    public string? DocumentType { get; init; }
    /// <summary>Receipt date/time converted from the provider's Greek wall-clock time to UTC.</summary>
    public DateTime ReceiptDateTime { get; init; }
    public string QrUrl { get; init; } = string.Empty;

    /// <summary>True when the receipt exists but has not yet been forwarded to AADE.</summary>
    public bool NotSentToAade { get; init; }

    /// <summary>False when the QR host does not match any known provider.</summary>
    public bool IsProviderSupported { get; init; }

    /// <summary>
    /// Set by a supported provider when the receipt was parsed but is ineligible (e.g. a credit note, a
    /// zero total or missing mandatory data). Carries the rejection reason code so the caller can log the
    /// attempt distinctly instead of reporting a generic "ProviderNotSupported".
    /// </summary>
    public string? RejectReason { get; init; }
}
