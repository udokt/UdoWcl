namespace UdoWcl.ApiService.EngineNo9;

/// <summary>
/// The receipt provider could not be reached (connect failure, timeout, open circuit), as
/// opposed to a QR or receipt the provider answered for but that could not be used. The scan
/// is worth retrying later; the member's QR code is not at fault.
/// </summary>
public sealed class ReceiptProviderUnavailableException(Uri uri, Exception innerException)
    : Exception($"Receipt provider '{uri.Host}' is unavailable: {innerException.Message}", innerException)
{
    /// <summary>The request URI that could not be fetched (may be a redirect hop).</summary>
    public Uri Uri { get; } = uri;

    public bool IsAade => ProviderAade.IsAadeHost(Uri);
}
