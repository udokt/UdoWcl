using System.Globalization;
using HtmlAgilityPack;

namespace UdoWcl.ApiService.EngineNo9;

/// <summary>Parses a receipt from the Greek AADE (myDATA) QR URL.</summary>
public static class ProviderAade
{
    private const int MaxRedirects = 8;

    // Shown in td[17] ("ΔΕΝ ΕΚΔΟΘΗΚΕ ΑΚΟΜΗ") while AADE has the receipt but has not finished
    // issuing it. Matched after spaces are removed, the same way the ID part is built.
    private const string NotIssuedYetMarker = "ΔΕΝΕΚΔΟΘΗΚΕΑΚΟΜΗ";

    /// <summary>Same host rule as <see cref="QrSelector"/>: the second-level label is "aade".</summary>
    public static bool IsAadeHost(Uri uri)
    {
        var hostParts = uri.Host.Split('.');
        return hostParts.Length >= 2 && hostParts[^2] == "aade";
    }

    /// <summary>
    /// Fetches <paramref name="qrUrl"/> (following redirects, HTTPS-only at every hop),
    /// verifies the final host is actually an AADE host, and parses the response body.
    /// Used by callers that only have a raw URL (e.g. the AADE retry job re-checking a
    /// previously queued receipt) — the fetch and the host validation always happen
    /// together against the same response, never a URL supplied without revalidation.
    /// </summary>
    public static async Task<ScanResult> FetchAndParseAsync(string qrUrl, HttpClient httpClient, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(qrUrl) ||
            !Uri.TryCreate(qrUrl, UriKind.Absolute, out var parsedUri) ||
            parsedUri.Scheme != Uri.UriSchemeHttps)
        {
            return new ScanResult { IsProviderSupported = false };
        }

        var fetched = await SecureFetch
            .GetAsync(httpClient, parsedUri, static _ => true, MaxRedirects, ct)
            .ConfigureAwait(false);

        if (fetched is null)
            return new ScanResult { IsProviderSupported = false };

        var (finalUri, body) = fetched.Value;
        var hostParts = finalUri.Host.Split('.');
        var provider  = hostParts.Length >= 2 ? hostParts[^2] : string.Empty;

        return provider == "aade"
            ? Parse(body, finalUri)
            : new ScanResult { IsProviderSupported = false };
    }

    /// <summary>Parses an already-fetched AADE receipt HTML page.</summary>
    public static ScanResult Parse(string html, Uri qrUri)
    {
        var htmlDoc = new HtmlDocument();
        htmlDoc.LoadHtml(html);

        // Detect "not sent to AADE" warning box
        var warningNode = htmlDoc.DocumentNode
            .SelectSingleNode("//div[@class='callout warning box-warning lead']");

        if (warningNode is not null)
        {
            // Receipt exists but not yet forwarded — extract serial from the <strong> tags
            var strongNodes = htmlDoc.DocumentNode.SelectNodes("//strong")?.ToArray()
                              ?? Array.Empty<HtmlNode>();
            var serial = strongNodes.Length > 2 ? strongNodes[2].InnerHtml : string.Empty;

            return new ScanResult
            {
                Provider         = "aade",
                IsProviderSupported = true,
                NotSentToAade    = true,
                SerialNumber     = serial,
                QrUrl            = qrUri.ToString()
            };
        }

        var nodes   = htmlDoc.DocumentNode.SelectNodes("//strong")?.ToArray()
                      ?? Array.Empty<HtmlNode>();
        var nodesTD = htmlDoc.DocumentNode.SelectNodes("//td")?.ToArray()
                      ?? Array.Empty<HtmlNode>();

        // Build transaction ID from td indices (same formula as old solution).
        // A half-issued receipt carries the not-issued-yet marker in td[17]; it is stripped so
        // the ID matches the one built once AADE finishes issuing it. Otherwise a rescan or
        // AadeRetryJob would not recognise the receipt and would award it a second time.
        var transactionId = nodesTD.Length > 25
            ? $"{nodesTD[9].InnerHtml}.{nodesTD[19].InnerHtml}.{nodesTD[7].InnerHtml}" +
              $".{nodesTD[17].InnerHtml.Replace(" ", "").Replace(NotIssuedYetMarker, "")}.{nodesTD[25].InnerHtml}"
            : string.Empty;

        var totalValueStr = nodes.Length > 1
            ? nodes[1].InnerHtml[..^5]   // strip last 5 chars (" &euro;" suffix)
            : "0";
        decimal.TryParse(totalValueStr, NumberStyles.Any, CultureInfo.InvariantCulture, out var totalValue);

        var serialNumber = nodesTD.Length > 9  ? nodesTD[9].InnerHtml  : string.Empty;
        var vatNumber    = nodesTD.Length > 11 ? nodesTD[11].InnerHtml : string.Empty;
        var fuelCode     = nodesTD.Length > 49 ? nodesTD[49].InnerHtml : string.Empty;

        var litresStr = nodesTD.Length > 51 ? nodesTD[51].InnerHtml : "0";
        double.TryParse(litresStr, NumberStyles.Any, CultureInfo.InvariantCulture, out var litres);

        var dateStr = nodesTD.Length > 5 ? nodesTD[5].InnerHtml : string.Empty;
        DateTime.TryParse(dateStr, out var receiptDateTime);

        return new ScanResult
        {
            Provider            = "aade",
            IsProviderSupported = true,
            NotSentToAade       = false,
            TransactionId       = transactionId,
            SerialNumber        = serialNumber,
            VatNumber           = vatNumber,
            TotalValue          = totalValue,
            Litres              = litres,
            FuelCode            = fuelCode,
            ReceiptDateTime     = ReceiptTime.FromAthensLocal(receiptDateTime),
            QrUrl               = qrUri.ToString()
        };
    }
}
