namespace UdoWcl.MobileApp.Helpers;

/// <summary>
/// Validates server-supplied URLs before handing them to <see cref="Browser"/>/<see cref="Launcher"/>.
/// API responses (promotions, version/store-update checks) are untrusted at this boundary — TLS only
/// guarantees the bytes weren't tampered with in transit, not that the URL value itself is safe to open.
/// Only https URLs whose host matches an explicit allowlist are launched.
/// </summary>
public static class SafeUrlLauncher
{
    // Business-owned domains permitted for promotion/marketing "OpenUrl" actions.
    private static readonly string[] PromotionAllowedHosts =
    {
        "udo.gr",
        "api.udo.gr",
        "www.udo.gr",
    };

    // Official app store hosts permitted for store-update links.
    private static readonly string[] StoreAllowedHosts =
    {
        "apps.apple.com",
        "itunes.apple.com",
        "play.google.com",
    };

    public static Task<bool> OpenPromotionUrlAsync(string? url, BrowserLaunchMode mode = BrowserLaunchMode.SystemPreferred) =>
        OpenIfAllowedAsync(url, PromotionAllowedHosts, mode);

    public static Task<bool> OpenStoreUrlAsync(string? url) =>
        OpenIfAllowedAsync(url, StoreAllowedHosts, BrowserLaunchMode.External);

    private static async Task<bool> OpenIfAllowedAsync(string? url, string[] allowedHosts, BrowserLaunchMode mode)
    {
        if (!IsAllowed(url, allowedHosts, out var uri))
            return false;

        try
        {
            await Browser.Default.OpenAsync(uri, mode);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsAllowed(string? url, string[] allowedHosts, out Uri uri)
    {
        uri = null!;
        if (string.IsNullOrWhiteSpace(url))
            return false;

        if (!Uri.TryCreate(url, UriKind.Absolute, out var parsed))
            return false;

        if (!string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            return false;

        var host = parsed.Host;
        var isAllowedHost = allowedHosts.Any(h => string.Equals(host, h, StringComparison.OrdinalIgnoreCase));
        if (!isAllowedHost)
            return false;

        uri = parsed;
        return true;
    }
}
