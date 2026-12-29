using System.Globalization;
using System.Text.RegularExpressions;
using HtmlAgilityPack;

namespace UdoWcl.ApiService.EngineNo9;

/// <summary>
/// Parses a receipt from the ESKAP (eskap.gr) e-invoice QR HTML page.
/// The page is static server-rendered HTML served directly on the ESKAP host, so the body
/// fetched during QR detection is parsed in place (no second request).
/// </summary>
public static class ProviderEskap
{
    private const string Provider = "eskap";

    /// <summary>Parses an already-fetched ESKAP receipt HTML page.</summary>
    public static ScanResult Parse(string html, Uri qrUri)
    {
        var htmlDoc = new HtmlDocument();
        htmlDoc.LoadHtml(html);
        var doc = htmlDoc.DocumentNode;

        // Issuer VAT — "Στοιχεία Εκδότη" card: <li><span class="fw-normal">Α.Φ.Μ.: </span><span class="fw-light">…</span></li>
        var issuerCard = FindCard(doc, "Στοιχεία Εκδότη");
        var vat = DigitsOnly(ValueAfterLabelSpan(issuerCard, "Α.Φ.Μ."));

        // Buyer VAT — "Στοιχεία Συναλλασσόμενου" card: table row <td>Α.Φ.Μ.:</td><td>…</td>. Absent on retail receipts.
        var counterpartyCard = FindCard(doc, "Στοιχεία Συναλλασσόμενου");
        var memberVat = DigitsOnly(ValueAfterLabelCell(counterpartyCard, "Α.Φ.Μ."));
        if (string.IsNullOrWhiteSpace(memberVat)) memberVat = null;

        // MARK — "Σήμανση" card: the fw-light <li> after the "Μοναδικός Αριθμός Καταχώρησης Παραστατικού" label <li>.
        var markCard = FindCard(doc, "Σήμανση");
        var transactionId = ValueAfterLabelListItem(markCard, "Μοναδικός Αριθμός Καταχώρησης Παραστατικού");

        // Date — "Στοιχεία Παραστατικού" card: "Ημερομηνία Έκδοσης" value (date-only). Treated as 00:00 Athens.
        var detailsCard = FindCard(doc, "Στοιχεία Παραστατικού");
        var dateText = ValueForPairedLabel(detailsCard, "Ημερομηνία Έκδοσης");
        var hasDate = DateTime.TryParseExact(
            dateText, "dd/MM/yyyy", CultureInfo.GetCultureInfo("el-GR"),
            DateTimeStyles.None, out var receiptDate);

        // Total — "Σύνολα Παραστατικού" card: "Συνολική Αξία" value. Scoped to this card so the lines
        // table column of the same name cannot be matched instead.
        var totalsCard = FindCard(doc, "Σύνολα Παραστατικού");
        var totalText = ValueForPairedLabel(totalsCard, "Συνολική Αξία");
        var totalValue = ParseEskapDecimal(totalText);

        // Lines — #materialTable; locate columns by header text so the optional discount column can't shift them.
        var lines = ParseLines(doc);
        var fuelCode = lines.FirstOrDefault(l => !string.IsNullOrWhiteSpace(l.Description))?.Description ?? string.Empty;

        // Document type — printed as a Greek title, not a myDATA code (e.g. "Τιμολόγιο Πώλησης").
        var docType = ValueForPairedLabel(detailsCard, "Είδος Παραστατικού");

        // Validation ----------------------------------------------------------
        // Mixed fuels are checked later by ReceiptFuelClassifier, which knows which lines are fuel.
        string? rejectReason = null;
        if (docType.Contains("Πιστωτικ", StringComparison.OrdinalIgnoreCase))
        {
            rejectReason = ReceiptDocumentTypes.InvalidDocumentType;
        }
        else if (string.IsNullOrWhiteSpace(vat)
            || string.IsNullOrWhiteSpace(transactionId)
            || !hasDate
            || lines.Count == 0)
        {
            rejectReason = "QrParseError";
        }
        else if (totalValue <= 0m)
        {
            rejectReason = "NonPositiveAmount";
        }

        return new ScanResult
        {
            Provider            = Provider,
            IsProviderSupported = true,
            RejectReason        = rejectReason,
            TransactionId       = transactionId,
            SerialNumber        = $"ESKAP_{vat}",
            VatNumber           = vat,
            MemberVatNumber     = memberVat,
            TotalValue          = totalValue,
            Litres              = lines.Sum(l => l.Quantity),
            FuelCode            = fuelCode,
            Lines               = lines,
            DocumentType        = docType.Length == 0 ? null : docType,
            ReceiptDateTime     = hasDate ? ReceiptTime.FromAthensLocal(receiptDate) : default,
            QrUrl               = qrUri.ToString()
        };
    }

    /// <summary>Finds the bordered card whose header <c>span.fw-semibold</c> text equals <paramref name="title"/>.</summary>
    private static HtmlNode? FindCard(HtmlNode doc, string title)
    {
        var header = doc.SelectNodes("//span[contains(@class,'fw-semibold')]")
            ?.FirstOrDefault(n => string.Equals(
                HtmlEntity.DeEntitize(n.InnerText).Trim(), title, StringComparison.Ordinal));

        // The card is the nearest ancestor div carrying the Bootstrap "border" class.
        return header?.Ancestors("div")
            .FirstOrDefault(a => a.GetClasses().Contains("border"));
    }

    /// <summary>Value of a <c>&lt;li&gt;&lt;span class="fw-normal"&gt;label&lt;/span&gt;&lt;span class="fw-light"&gt;value&lt;/span&gt;&lt;/li&gt;</c> pair.</summary>
    private static string ValueAfterLabelSpan(HtmlNode? card, string label)
    {
        if (card is null) return string.Empty;
        var li = card.SelectNodes(".//li")
            ?.FirstOrDefault(n => HtmlEntity.DeEntitize(n.InnerText).Contains(label, StringComparison.Ordinal));
        var value = li?.SelectSingleNode(".//span[contains(@class,'fw-light')]");
        return value is null ? string.Empty : HtmlEntity.DeEntitize(value.InnerText).Trim();
    }

    /// <summary>Value of a two-cell table row whose first cell contains <paramref name="label"/>.</summary>
    private static string ValueAfterLabelCell(HtmlNode? card, string label)
    {
        if (card is null) return string.Empty;
        var row = card.SelectNodes(".//tr")
            ?.FirstOrDefault(r =>
            {
                var first = r.SelectSingleNode("./td[1]");
                return first is not null
                    && HtmlEntity.DeEntitize(first.InnerText).Contains(label, StringComparison.Ordinal);
            });
        var value = row?.SelectSingleNode("./td[2]");
        return value is null ? string.Empty : HtmlEntity.DeEntitize(value.InnerText).Trim();
    }

    /// <summary>Value of the <c>li.fw-light</c> immediately following the label <c>li</c> (used by the Σήμανση card).</summary>
    private static string ValueAfterLabelListItem(HtmlNode? card, string label)
    {
        if (card is null) return string.Empty;
        var items = card.SelectNodes(".//li");
        if (items is null) return string.Empty;

        for (var i = 0; i < items.Count - 1; i++)
        {
            if (HtmlEntity.DeEntitize(items[i].InnerText).Trim()
                    .Equals(label, StringComparison.Ordinal))
            {
                return HtmlEntity.DeEntitize(items[i + 1].InnerText).Trim();
            }
        }
        return string.Empty;
    }

    /// <summary>
    /// Value for a label rendered as two parallel lists (<c>ul.labels</c> / <c>ul.values</c>) inside a card.
    /// Matches the label by index and returns the value list item at the same position.
    /// </summary>
    private static string ValueForPairedLabel(HtmlNode? card, string label)
    {
        if (card is null) return string.Empty;

        // Explicit labels/values lists (Στοιχεία Παραστατικού card).
        var labelList = card.SelectSingleNode(".//ul[contains(@class,'labels')]");
        var valueList = card.SelectSingleNode(".//ul[contains(@class,'values')]");

        // Fallback: two sibling <ul>s where the first holds labels and the second the values
        // (Σύνολα Παραστατικού card). Pick the two that carry <li> children.
        if (labelList is null || valueList is null)
        {
            var lists = card.SelectNodes(".//ul")
                ?.Where(u => u.SelectNodes("./li") is not null)
                .ToList();
            if (lists is { Count: >= 2 })
            {
                labelList = lists[0];
                valueList = lists[1];
            }
        }

        var labels = labelList?.SelectNodes("./li");
        var values = valueList?.SelectNodes("./li");
        if (labels is null || values is null) return string.Empty;

        for (var i = 0; i < labels.Count && i < values.Count; i++)
        {
            var text = HtmlEntity.DeEntitize(labels[i].InnerText).Trim().TrimEnd(':').Trim();
            if (text.Equals(label, StringComparison.Ordinal))
                return HtmlEntity.DeEntitize(values[i].InnerText).Trim();
        }
        return string.Empty;
    }

    /// <summary>Reads the lines table, returning each line's description and quantity.</summary>
    private static List<ScanLine> ParseLines(HtmlNode doc)
    {
        var table = doc.SelectSingleNode("//table[@id='materialTable']");
        var lines = new List<ScanLine>();
        if (table is null) return lines;

        var headers = table.SelectNodes(".//thead//th");
        if (headers is null) return lines;

        var columns = headers.Select(h => HtmlEntity.DeEntitize(h.InnerText).Trim()).ToList();
        int descCol = columns.LastIndexOf("Περιγραφή"), qtyCol = columns.LastIndexOf("Ποσότητα");
        if (descCol < 0 || qtyCol < 0) return lines;

        int unitCol = columns.IndexOf("Μ.Μ."), netCol = columns.IndexOf("Καθαρή Αξία"),
            percentCol = columns.IndexOf("% Φ.Π.Α."), vatCol = columns.IndexOf("Αξία Φ.Π.Α."),
            grossCol = columns.IndexOf("Συνολική Αξία");

        var rows = table.SelectNodes(".//tbody/tr");
        if (rows is null) return lines;

        foreach (var row in rows)
        {
            var cells = row.SelectNodes("./td");
            if (cells is null || cells.Count <= Math.Max(descCol, qtyCol)) continue;

            var desc = HtmlEntity.DeEntitize(cells[descCol].InnerText);
            desc = Regex.Replace(desc, @"\s+", " ").Trim();

            string? Cell(int col) => col >= 0 && col < cells.Count ? cells[col].InnerText : null;
            var unit = HtmlEntity.DeEntitize(Cell(unitCol) ?? string.Empty).Trim();

            lines.Add(new ScanLine(desc, ParseEskapDouble(cells[qtyCol].InnerText))
            {
                Unit        = unit.Length == 0 ? null : unit,
                NetAmount   = ScanLine.ParseAmount(Normalize(Cell(netCol) ?? string.Empty)),
                VatPercent  = ScanLine.ParsePercent(Normalize(Cell(percentCol) ?? string.Empty).Replace("%", string.Empty)),
                VatAmount   = ScanLine.ParseAmount(Normalize(Cell(vatCol) ?? string.Empty)),
                GrossAmount = ScanLine.ParseAmount(Normalize(Cell(grossCol) ?? string.Empty))
            });
        }
        return lines;
    }

    /// <summary>
    /// Parses a number from the ESKAP page, which mixes formats: quantities/unit prices use a dot
    /// decimal (<c>142.32</c>, <c>1.70</c>) while monetary totals use a comma decimal
    /// (<c>241,94€</c>, <c>1.234,56€</c>). A comma therefore marks a Greek-formatted value whose
    /// dots are thousands separators; its absence marks an invariant dot-decimal value.
    /// Neither the S1 nor the Epsilon helper handles both, so this parser is ESKAP-specific.
    /// </summary>
    private static string Normalize(string s)
    {
        s = HtmlEntity.DeEntitize(s)
            .Replace("€", string.Empty)
            .Replace("&euro;", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Trim();
        s = Regex.Replace(s, @"\s+", string.Empty);

        if (s.Contains(','))
            s = s.Replace(".", string.Empty).Replace(',', '.');
        return s;
    }

    private static decimal ParseEskapDecimal(string s) =>
        decimal.TryParse(Normalize(s), NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? d : 0m;

    private static double ParseEskapDouble(string s) =>
        double.TryParse(Normalize(s), NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? d : 0d;

    private static string DigitsOnly(string s) =>
        string.IsNullOrEmpty(s) ? s : new string(s.Where(char.IsDigit).ToArray());
}
