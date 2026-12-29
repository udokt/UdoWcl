using System.Globalization;
using System.Text.RegularExpressions;
using HtmlAgilityPack;

namespace UdoWcl.ApiService.EngineNo9;

/// <summary>Parses a receipt from the SoftOne (S1 ECOS) e-invoice QR HTML page (tax view tab).</summary>
public static class ProviderS1
{
    /// <summary>Parses an already-fetched S1 receipt HTML page.</summary>
    public static ScanResult Parse(string html, Uri qrUri)
    {
        var htmlDoc = new HtmlDocument();
        htmlDoc.LoadHtml(html);

        // Scope to the tax view tab (sparkle-tab-panel no-print)
        var root = htmlDoc.DocumentNode
            .SelectSingleNode("//div[contains(@class,'sparkle-tab-panel') and contains(@class,'no-print')]");

        // VAT — issuer VAT from "Στοιχεία Εκδότη" Party table (no EL prefix)
        var vat = root?
            .SelectSingleNode(".//h3[normalize-space()='Στοιχεία Εκδότη']/ancestor::table[contains(@class,'Party')]//tr[td[1][normalize-space()='ΑΦΜ']]/td[2]")?
            .InnerText.Trim() ?? string.Empty;

        // Member VAT — buyer VAT from "Στοιχεία Πελάτη" Party table
        var memberVat = root?
            .SelectSingleNode(".//h3[normalize-space()='Στοιχεία Πελάτη']/ancestor::table[contains(@class,'Party')]//tr[td[1][normalize-space()='ΑΦΜ']]/td[2]")?
            .InnerText.Trim();
        if (string.IsNullOrWhiteSpace(memberVat)) memberVat = null;

        // Total gross value — "Συνολική Αξία" row in InvoiceSummary table
        var totalValue = ParseGreekDecimal(
            root?.SelectSingleNode(".//table[contains(@class,'InvoiceSummary')]//tr[td[1][normalize-space()='Συνολική Αξία']]/td[2]")?
                .InnerText ?? string.Empty);

        // Lines — each invoice line is its own table of label/value rows
        var lines = root?
            .SelectNodes(".//div[contains(@class,'InvoiceLines')]//table")?
            .Select(ParseLine)
            .ToList() ?? [];

        // Transaction ID — Μοναδικός Αριθμός Καταχώρησης Παραστατικού
        var transactionId = root?
            .SelectSingleNode(".//tr[td[1][normalize-space()='Μοναδικός Αριθμός Καταχώρησης Παραστατικού']]/td[2]")?
            .InnerText.Trim() ?? string.Empty;

        // Document type (Είδος Παραστατικού) — sales/service invoices and retail receipts only, never credit notes
        var docType = HtmlEntity.DeEntitize(root?
            .SelectSingleNode(".//tr[td[1][normalize-space()='Είδος Παραστατικού']]/td[2]")?
            .InnerText ?? string.Empty).Trim();

        // Date/time — handles Greek AM/PM
        var dateText = root?
            .SelectSingleNode(".//div[contains(@class,'InvoiceHeader')]//tr[td[1][normalize-space()='Ημερομηνία Έκδοσης']]/td[2]")?
            .InnerText ?? string.Empty;
        dateText = HtmlEntity.DeEntitize(dateText)
            .Replace("\u00A0", " ").Replace("\u202F", " ").Trim();
        dateText = Regex.Replace(dateText, @"\s+", " ");

        var el      = CultureInfo.GetCultureInfo("el-GR");
        var formats = new[]
        {
            "d/M/yyyy H:mm:ss tt",  "d/M/yyyy h:mm:ss tt",
            "dd/M/yyyy H:mm:ss tt", "dd/M/yyyy h:mm:ss tt",
            "dd/MM/yyyy H:mm:ss tt","dd/MM/yyyy h:mm:ss tt",
            "d/M/yyyy H:mm tt",     "d/M/yyyy h:mm tt",
            "dd/M/yyyy H:mm tt",    "dd/M/yyyy h:mm tt",
            "dd/MM/yyyy H:mm tt",   "dd/MM/yyyy h:mm tt"
        };

        var hasDate = DateTime.TryParseExact(dateText, formats, el, DateTimeStyles.None, out var receiptDateTime)
                   || DateTime.TryParse(dateText, el, DateTimeStyles.None, out receiptDateTime);

        string? rejectReason = null;
        if (!ReceiptDocumentTypes.IsSale(docType))
            rejectReason = ReceiptDocumentTypes.InvalidDocumentType;
        else if (string.IsNullOrWhiteSpace(vat) || string.IsNullOrWhiteSpace(transactionId) || !hasDate)
            rejectReason = "QrParseError";
        else if (totalValue <= 0m)
            rejectReason = "NonPositiveAmount";

        return new ScanResult
        {
            Provider            = "s1ecos",
            IsProviderSupported = true,
            RejectReason        = rejectReason,
            TransactionId       = transactionId,
            SerialNumber        = $"SOFTONE_{vat}",
            VatNumber           = vat,
            MemberVatNumber     = memberVat,
            TotalValue          = totalValue,
            Litres              = lines.Sum(l => l.Quantity),
            FuelCode            = lines.FirstOrDefault()?.Description ?? string.Empty,
            Lines               = lines,
            DocumentType        = docType.Length == 0 ? null : docType,
            ReceiptDateTime     = ReceiptTime.FromAthensLocal(receiptDateTime),
            QrUrl               = qrUri.ToString()
        };
    }

    private static ScanLine ParseLine(HtmlNode table)
    {
        string? Value(string label) =>
            table.SelectSingleNode($".//tr[td[1][normalize-space()='{label}']]/td[2]")?.InnerText;
        decimal? Amount(string label) =>
            ScanLine.ParseAmount(NormalizeGreekNumber(Value(label) ?? string.Empty).Replace("€", string.Empty).Trim());

        var unit = HtmlEntity.DeEntitize(Value("Είδος Ποσότητας") ?? string.Empty).Trim();
        var net = Amount("Καθαρή Αξία");
        var vat = Amount("Ποσό ΦΠΑ");

        return new ScanLine(
            CleanDescription(Value("Περιγραφή Είδους")),
            ParseGreekNumber(Value("Ποσότητα") ?? string.Empty))
        {
            Unit        = unit.Length == 0 ? null : unit,
            NetAmount   = net,
            VatAmount   = vat,
            GrossAmount = net + vat
        };
    }

    // The page double-encodes text like "0,002%<s<=0,1%s max"; browsers show only the part before the
    // first '<', so keep exactly that visible part.
    private static string CleanDescription(string? raw)
    {
        var text = HtmlEntity.DeEntitize(HtmlEntity.DeEntitize(raw?.Trim() ?? string.Empty));
        var lt = text.IndexOf('<');
        if (lt >= 0) text = text[..lt];
        return text.Trim();
    }

    private static double ParseGreekNumber(string s)
    {
        s = NormalizeGreekNumber(s);
        return double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? d : 0d;
    }

    private static decimal ParseGreekDecimal(string s)
    {
        s = NormalizeGreekNumber(s);
        return decimal.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? d : 0m;
    }

    private static string NormalizeGreekNumber(string s) =>
        HtmlEntity.DeEntitize(s).Trim().Replace(".", "").Replace(",", ".");
}
