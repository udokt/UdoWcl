using System.Globalization;
using System.Xml;

namespace UdoWcl.ApiService.EngineNo9;

/// <summary>Parses a receipt from the Epsilon Net (UBL/XML) QR URL.</summary>
public static class ProviderEpsilon
{
    private const int MaxRedirects = 8;

    /// <summary>
    /// Fetches and parses the Epsilon Net receipt for the already-validated
    /// <paramref name="qrUri"/> (the final, redirect-resolved URI from QR detection —
    /// never the caller-supplied raw string). The underlying XML document lives at a
    /// second endpoint on the same host; that endpoint is derived from the validated
    /// <paramref name="qrUri"/>'s own host, and the fetch is restricted to stay on that
    /// exact host, so it can never be redirected to attacker-controlled content.
    /// </summary>
    public static async Task<ScanResult> ParseAsync(
        Uri qrUri,
        HttpClient httpClient,
        CancellationToken ct = default,
        string providerTag = "epsilonnet",
        string serialPrefix = "EPSILON")
    {
        var lastSegment = qrUri.Segments.Length > 0 ? qrUri.Segments[^1].TrimEnd('/') : string.Empty;
        var colonIdx = lastSegment.IndexOf(':');
        if (colonIdx >= 0) lastSegment = lastSegment[..colonIdx];
        var uid = FormatUid(lastSegment);
        var xmlUri = new Uri($"https://{qrUri.Host}/filedocument/getfile?fileType=4&documentId={uid}");

        var fetched = await SecureFetch
            .GetAsync(httpClient, xmlUri, u => u.Host == qrUri.Host, MaxRedirects, ct)
            .ConfigureAwait(false);

        if (fetched is null)
            return new ScanResult { IsProviderSupported = false };

        var (_, xml) = fetched.Value;
        return Parse(xml, qrUri, providerTag, serialPrefix);
    }

    /// <summary>Parses an already-fetched Epsilon-family UBL document.</summary>
    public static ScanResult Parse(
        string xml,
        Uri qrUri,
        string providerTag = "epsilonnet",
        string serialPrefix = "EPSILON")
    {
        var doc = new XmlDocument();
        doc.LoadXml(xml);
        var root = doc.DocumentElement!;

        // Issuer VAT — first CompanyID, strip a 2-character country prefix. Unchanged.
        var vatNodes = root.SelectNodes("//*[name()='cbc:CompanyID']");
        var vat = vatNodes?[0]?.InnerText is { Length: > 2 } v ? v[2..] : string.Empty;

        // Buyer VAT — scoped to the customer party so a missing customer cannot
        // be confused with the supplier. Strip only an EL prefix; keep leading zeros.
        var customerVat = root.SelectSingleNode(
            "//*[local-name()='AccountingCustomerParty']//*[local-name()='CompanyID']")?.InnerText;
        var memberVat = NormalizeCustomerVat(customerVat);

        var serial = $"{serialPrefix}_{vat}";

        // Some companies have multiple branches — use last two digits of branch ID.
        // Epsilon-only special case; must not apply to other providers sharing this parser.
        if (providerTag == "epsilonnet" && vat == "800383672")
        {
            var lastTwo = ExtractLastTwoDigits(root);
            serial = $"{serialPrefix}_{vat}_{lastTwo}";
        }

        var dateNodes = root.SelectNodes("//*[name()='cbc:IssueDate']");
        var dateText  = dateNodes?[0]?.InnerText ?? string.Empty;
        DateTime.TryParseExact(dateText, "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var receiptDateTime);

        // The MARK is the cbc:ID of the AdditionalDocumentReference described as M.AR.K. It is absent until the
        // provider has transmitted the document to AADE. Never fall back to another cbc:ID: the next one in the
        // document is the literal "VAT", which would collide across every unsent receipt.
        var transactionId = root.SelectSingleNode(
            "//*[local-name()='AdditionalDocumentReference'][contains(*[local-name()='DocumentDescription'], 'M.AR.K')]/*[local-name()='ID']")
            ?.InnerText.Trim() ?? string.Empty;

        var valueNodes = root.SelectNodes("//*[name()='cbc:PayableAmount']");
        decimal.TryParse(valueNodes?[0]?.InnerText, NumberStyles.Any, CultureInfo.InvariantCulture, out var totalValue);

        var lineNodes = root.SelectNodes("//*[name()='cac:InvoiceLine']");
        var fuelCode  = lineNodes?[0]?.ChildNodes[3]?.ChildNodes[0]?.InnerText ?? string.Empty;

        var qtyNodes = root.SelectNodes("//*[name()='cbc:InvoicedQuantity']");
        double.TryParse(qtyNodes?[0]?.ChildNodes[0]?.InnerText, NumberStyles.Any, CultureInfo.InvariantCulture, out var litres);

        return new ScanResult
        {
            Provider            = providerTag,
            IsProviderSupported = true,
            TransactionId       = transactionId,
            SerialNumber        = serial,
            VatNumber           = vat,
            MemberVatNumber     = memberVat,
            TotalValue          = totalValue,
            Litres              = litres,
            FuelCode            = fuelCode,
            ReceiptDateTime     = ReceiptTime.FromAthensLocal(receiptDateTime),
            QrUrl               = qrUri.ToString(),
            RejectReason        = transactionId.Length == 0 ? "ReceiptNotSent" : null
        };
    }

    private static string? NormalizeCustomerVat(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var value = raw.Trim();
        if (value.StartsWith("EL", StringComparison.OrdinalIgnoreCase))
            value = value[2..].Trim();

        return value.Length == 0 ? null : value;
    }

    private static string FormatUid(string input)
    {
        if (string.IsNullOrEmpty(input) || input.Length < 24)
            return input;

        var formatted = input
            .Insert(8,  "-")
            .Insert(13, "-")
            .Insert(18, "-")
            .Insert(23, "-");

        var colonIdx = formatted.IndexOf(':');
        if (colonIdx >= 0) formatted = formatted[..colonIdx];

        //int lastDash = formatted.LastIndexOf('-');
        //if (lastDash >= 0 && formatted.Length > lastDash + 4)
        //    formatted = formatted.Remove(formatted.Length - 4, 4);

        return formatted;
    }

    private static string ExtractLastTwoDigits(XmlElement root)
    {
        var idNode    = root.SelectSingleNode("./*[local-name()='ID']");
        var invoiceId = idNode?.InnerText ?? string.Empty;
        var parts     = invoiceId.Split('|');
        var branch    = parts.Length > 4 ? parts[4] : string.Empty;

        Span<char> last = stackalloc char[2];
        int found = 0;
        for (int i = branch.Length - 1; i >= 0 && found < 2; i--)
            if (char.IsDigit(branch[i]))
                last[found++] = branch[i];

        if (found == 0) return "00";
        if (found == 1) return $"0{last[0]}";
        return new string([last[1], last[0]]);
    }
}
