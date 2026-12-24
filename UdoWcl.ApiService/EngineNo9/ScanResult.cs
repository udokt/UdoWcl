namespace UdoWcl.ApiService.EngineNo9;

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
    public double Litres { get; init; }
    public string? FuelCode { get; init; }
    /// <summary>Receipt date/time converted from the provider's Greek wall-clock time to UTC.</summary>
    public DateTime ReceiptDateTime { get; init; }
    public string QrUrl { get; init; } = string.Empty;

    /// <summary>True when the receipt exists but has not yet been forwarded to AADE.</summary>
    public bool NotSentToAade { get; init; }

    /// <summary>False when the QR host does not match any known provider.</summary>
    public bool IsProviderSupported { get; init; }

    /// <summary>
    /// Set by a supported provider when the receipt was parsed but is ineligible (e.g. a credit/zero
    /// document or a mixed-fuel invoice). Carries the rejection reason code so the caller can log the
    /// attempt distinctly instead of reporting a generic "ProviderNotSupported".
    /// </summary>
    public string? RejectReason { get; init; }
}
