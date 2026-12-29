namespace UdoWcl.ApiService.EngineNo9;

/// <summary>myDATA document-type rules shared by the receipt providers.</summary>
public static class ReceiptDocumentTypes
{
    public const string InvalidDocumentType = "InvalidDocumentType";

    /// <summary>5.1/5.2 = credit invoices, 11.4 = retail credit note.</summary>
    public static bool IsCreditNote(string? code) => code is "5.1" or "5.2" or "11.4";

    /// <summary>Sales invoices (1.x), service invoices (2.x) and retail receipts, excluding the retail credit note (11.4).</summary>
    public static bool IsSale(string? code) =>
        code is "11.1" or "11.2" or "11.3" or "11.5"
        || (code?.StartsWith("1.", StringComparison.Ordinal) ?? false)
        || (code?.StartsWith("2.", StringComparison.Ordinal) ?? false);
}
