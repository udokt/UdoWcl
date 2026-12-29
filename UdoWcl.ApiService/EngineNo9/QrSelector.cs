using Microsoft.Extensions.Options;
using UdoWcl.ApiService.Options;

namespace UdoWcl.ApiService.EngineNo9;

/// <summary>
/// Resolves the receipt provider from a QR URL then delegates parsing to the
/// appropriate provider.  Uses a shared <see cref="HttpClient"/> (DI-injected)
/// to follow redirects and detect the final host without downloading the body.
/// </summary>
public class QrSelector(
    IHttpClientFactory httpClientFactory,
    IOptions<ReceiptProviderOptions>? options = null,
    ILogger<QrSelector>? logger = null)
{
    public const string HttpClientName = "QrSelector";

    private const int MaxRedirects = 8;

    private readonly ReceiptProviderOptions providerOptions = options?.Value ?? new ReceiptProviderOptions();

    /// <summary>
    /// Detects the provider from <paramref name="qrUrl"/>, parses the receipt
    /// and returns a <see cref="ScanResult"/>.
    /// </summary>
    public virtual async Task<ScanResult> SelectAsync(string qrUrl, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(qrUrl) ||
            !Uri.TryCreate(qrUrl, UriKind.Absolute, out var parsedUri) ||
            parsedUri.Scheme != Uri.UriSchemeHttps)
        {
            return new ScanResult { IsProviderSupported = false };
        }

        var client = httpClientFactory.CreateClient(HttpClientName);

        // Follow redirects ourselves (auto-redirect is disabled on this HttpClient — see
        // Program.cs) so every hop is guaranteed HTTPS and the body we parse below is the
        // exact same content that was inspected to determine the final host. Re-fetching
        // qrUrl a second time for parsing would let an attacker-controlled URL return
        // different content on the second (parsing) request than on the first (detection)
        // request, fabricating receipt data that never went through provider validation.
        var fetched = await SecureFetch
            .GetAsync(client, parsedUri, static _ => true, MaxRedirects, ct)
            .ConfigureAwait(false);

        if (fetched is null)
            return new ScanResult { IsProviderSupported = false };

        var (finalUri, body) = fetched.Value;

        var hostParts = finalUri.Host.Split('.');
        var provider  = hostParts.Length >= 2 ? hostParts[^2] : string.Empty;

        return provider switch
        {
            "aade"       => ProviderAade.Parse(body, finalUri),
            // Epsilon's data-file UID is embedded in the QR's original path (e.g. "/fd/{uid}:branch"),
            // not the human-facing "/DocViewer/{uid}" page the redirect lands on, so the original,
            // pre-redirect URI is what must be parsed. That's only safe to trust because we've just
            // confirmed (via SecureFetch above) that every hop up to and including the final one was
            // HTTPS; requiring the final host to match the original host closes the gap where an
            // attacker-controlled origin could redirect through a real "epsilonnet" host to pass
            // detection while keeping control of the URL actually used to fetch receipt data.
            "epsilonnet" when parsedUri.Host == finalUri.Host
                         => await ParseEpsilonAsync(parsedUri, client, "epsilonnet", "EPSILON", ct).ConfigureAwait(false),
            "epsilonnet" => new ScanResult { IsProviderSupported = false },
            // Parochos runs the identical Epsilon Net UBL/XML platform on a different domain;
            // the same host-equality guard applies (ProviderEpsilon parses the pre-redirect URI).
            // Tagged distinctly ("parochos") with its own serial namespace ("PAROCHOS_").
            "parochos" when parsedUri.Host == finalUri.Host
                         => await ParseEpsilonAsync(parsedUri, client, "parochos", "PAROCHOS", ct).ConfigureAwait(false),
            "parochos"   => new ScanResult { IsProviderSupported = false },
            "s1ecos"     => ProviderS1.Parse(body, finalUri),
            // ESKAP serves the invoice HTML directly on its own host (no cross-host redirect for
            // parsing), so the already-fetched body is parsed in place, exactly like AADE and S1.
            "eskap"      => ProviderEskap.Parse(body, finalUri),
            _            => new ScanResult { IsProviderSupported = false }
        };
    }

    private async Task<ScanResult> ParseEpsilonAsync(
        Uri qrUri, HttpClient client, string providerTag, string serialPrefix, CancellationToken ct)
    {
        var scan = await ProviderEpsilon
            .ParseAsync(qrUri, client, ct, providerTag, serialPrefix, providerOptions.EpsilonBranchVats)
            .ConfigureAwait(false);

        // Accepted on purpose: only recognised credit notes are refused, so an unfamiliar ID layout
        // must not block genuine receipts. The warning is how such a layout gets noticed.
        if (scan is { IsProviderSupported: true, RejectReason: null, DocumentType: null })
            logger?.LogWarning("{Provider} receipt {TransactionId} has no readable document type; accepted as a sale",
                providerTag, scan.TransactionId);

        return scan;
    }
}
