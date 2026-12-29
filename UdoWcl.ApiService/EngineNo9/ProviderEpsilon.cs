using System.Globalization;
using System.Xml;

namespace UdoWcl.ApiService.EngineNo9;

/// <summary>Parses a receipt from the Epsilon Net (UBL/XML) QR URL.</summary>
public static class ProviderEpsilon
{
    private const int MaxRedirects = 8;

    private const string UblCreditNoteTypeCode = "381";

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
        string serialPrefix = "EPSILON",
        IReadOnlyCollection<string>? branchVats = null)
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
        return Parse(xml, qrUri, providerTag, serialPrefix, branchVats);
    }

    /// <summary>
    /// Parses an already-fetched Epsilon-family UBL document. <paramref name="branchVats"/> lists the issuers
    /// whose serial carries a branch suffix (see <c>ReceiptProviderOptions.EpsilonBranchVats</c>).
    /// </summary>
    public static ScanResult Parse(
        string xml,
        Uri qrUri,
        string providerTag = "epsilonnet",
        string serialPrefix = "EPSILON",
        IReadOnlyCollection<string>? branchVats = null)
    {
        var doc = new XmlDocument { XmlResolver = null };
        using (var reader = XmlReader.Create(new StringReader(xml),
            new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
        {
            doc.Load(reader);
        }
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

        // Issuers whose branches share one VAT are told apart by the last two digits of the document series.
        // Epsilon-only special case; must not apply to other providers sharing this parser.
        if (providerTag == "epsilonnet" && vat.Length > 0 && branchVats?.Contains(vat) == true)
        {
            var lastTwo = ExtractLastTwoDigits(root);
            serial = $"{serialPrefix}_{vat}_{lastTwo}";
        }

        var dateNodes = root.SelectNodes("//*[name()='cbc:IssueDate']");
        var dateText  = dateNodes?[0]?.InnerText ?? string.Empty;
        var hasDate = DateTime.TryParseExact(dateText, "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var receiptDateTime);

        // The MARK is the cbc:ID of the AdditionalDocumentReference described as M.AR.K. It is absent until the
        // provider has transmitted the document to AADE. Never fall back to another cbc:ID: the next one in the
        // document is the literal "VAT", which would collide across every unsent receipt.
        var transactionId = root.SelectSingleNode(
            "//*[local-name()='AdditionalDocumentReference'][contains(*[local-name()='DocumentDescription'], 'M.AR.K')]/*[local-name()='ID']")
            ?.InnerText.Trim() ?? string.Empty;

        var valueNodes = root.SelectNodes("//*[name()='cbc:PayableAmount']");
        decimal.TryParse(valueNodes?[0]?.InnerText, NumberStyles.Any, CultureInfo.InvariantCulture, out var totalValue);

        var lines = root.SelectNodes("//*[local-name()='InvoiceLine']")!
            .Cast<XmlNode>()
            .Select(ParseLine)
            .ToList();

        var docType = ReadDocumentType(root);
        var isCreditNote = ReceiptDocumentTypes.IsCreditNote(docType)
            || root.LocalName == "CreditNote"
            || root.SelectSingleNode("./*[local-name()='InvoiceTypeCode']")?.InnerText.Trim() == UblCreditNoteTypeCode;

        string? rejectReason = null;
        if (isCreditNote)
            rejectReason = ReceiptDocumentTypes.InvalidDocumentType;
        else if (transactionId.Length == 0)
            rejectReason = "ReceiptNotSent";
        else if (vat.Length == 0 || !hasDate)
            rejectReason = "QrParseError";
        else if (totalValue <= 0m)
            rejectReason = "NonPositiveAmount";

        return new ScanResult
        {
            Provider            = providerTag,
            IsProviderSupported = true,
            TransactionId       = transactionId,
            SerialNumber        = serial,
            VatNumber           = vat,
            MemberVatNumber     = memberVat,
            TotalValue          = totalValue,
            Litres              = lines.FirstOrDefault()?.Quantity ?? 0d,
            FuelCode            = lines.FirstOrDefault()?.Description ?? string.Empty,
            Lines               = lines,
            DocumentType        = docType,
            ReceiptDateTime     = ReceiptTime.FromAthensLocal(receiptDateTime),
            QrUrl               = qrUri.ToString(),
            RejectReason        = rejectReason
        };
    }

    private static ScanLine ParseLine(XmlNode line)
    {
        var name = line.SelectSingleNode("./*[local-name()='Item']/*[local-name()='Name']")?.InnerText.Trim() ?? string.Empty;
        double.TryParse(line.SelectSingleNode("./*[local-name()='InvoicedQuantity']")?.InnerText,
            NumberStyles.Any, CultureInfo.InvariantCulture, out var quantity);

        // UBL line amounts are net and carry only a VAT percentage; VAT amounts exist per document, not per line.
        var net = ScanLine.ParseAmount(line.SelectSingleNode("./*[local-name()='LineExtensionAmount']")?.InnerText);
        var percent = ScanLine.ParsePercent(line.SelectSingleNode(
            "./*[local-name()='Item']/*[local-name()='ClassifiedTaxCategory']/*[local-name()='Percent']")?.InnerText);
        var vat = net is { } n && percent is { } p ? decimal.Round(n * p / 100m, 4) : (decimal?)null;

        return new ScanLine(name, quantity)
        {
            Unit        = line.SelectSingleNode("./*[local-name()='InvoicedQuantity']/@unitCode")?.Value,
            NetAmount   = net,
            VatPercent  = percent,
            VatAmount   = vat,
            GrossAmount = net + vat
        };
    }

    // The document ID is "vat|date|branch|myDATA type|series|number". InvoiceTypeCode is 380 for both invoices
    // and retail receipts, so it cannot be used to tell the types apart.
    private static string? ReadDocumentType(XmlElement root)
    {
        var parts = (root.SelectSingleNode("./*[local-name()='ID']")?.InnerText ?? string.Empty).Split('|');
        var code = parts.Length > 3 ? parts[3].Trim() : string.Empty;
        return code.Length == 0 ? null : code;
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
