using System.Net;
using Polly;

namespace UdoWcl.ApiService.EngineNo9;

/// <summary>
/// Follows HTTP redirects manually (the named HttpClient has automatic redirects
/// disabled) so every hop can be validated before it is trusted. This closes the
/// gap where provider detection and content parsing could see two different
/// responses for the same nominal URL (TOCTOU) — the body returned here is the
/// exact one fetched from the exact final URI that was validated, and both are
/// then used together by the caller instead of re-fetching.
/// </summary>
internal static class SecureFetch
{
    /// <summary>
    /// GETs <paramref name="startUri"/>, following redirects up to <paramref name="maxRedirects"/>
    /// times. Every hop (including the start) must be HTTPS — no protocol downgrade — and must
    /// satisfy <paramref name="isAllowedHost"/>. Returns <c>null</c> if validation fails, the
    /// response is not successful, or too many redirects occur.
    /// </summary>
    /// <exception cref="ReceiptProviderUnavailableException">
    /// The provider could not be reached (connect failure, timeout, open circuit). Cancellation
    /// requested through <paramref name="ct"/> is rethrown unchanged.
    /// </exception>
    public static async Task<(Uri FinalUri, string Body)?> GetAsync(
        HttpClient client,
        Uri startUri,
        Func<Uri, bool> isAllowedHost,
        int maxRedirects,
        CancellationToken ct)
    {
        var current = startUri;
        var hops = 0;

        while (true)
        {
            if (current.Scheme != Uri.UriSchemeHttps || !isAllowedHost(current))
                return null;

            using var request = new HttpRequestMessage(HttpMethod.Get, current);
            HttpResponseMessage response;
            try
            {
                response = await client
                    .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (IsTransportFailure(ex, ct))
            {
                throw new ReceiptProviderUnavailableException(current, ex);
            }

            if (IsRedirect(response.StatusCode))
            {
                var location = response.Headers.Location;
                response.Dispose();

                if (location is null || ++hops > maxRedirects)
                    return null;

                current = location.IsAbsoluteUri ? location : new Uri(current, location);
                continue;
            }

            using (response)
            {
                if (!response.IsSuccessStatusCode)
                    return null;

                string body;
                try
                {
                    body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (IsTransportFailure(ex, ct))
                {
                    throw new ReceiptProviderUnavailableException(current, ex);
                }
                return (current, body);
            }
        }
    }

    // ExecutionRejectedException covers Polly's attempt/total timeouts, an open circuit and the
    // rate limiter. A cancellation the caller did not request is a timeout (HttpClient.Timeout or
    // SocketsHttpHandler.ConnectTimeout).
    private static bool IsTransportFailure(Exception ex, CancellationToken ct) => ex switch
    {
        HttpRequestException or IOException or ExecutionRejectedException => true,
        OperationCanceledException => !ct.IsCancellationRequested,
        _ => false
    };

    private static bool IsRedirect(HttpStatusCode code) => code is
        HttpStatusCode.MovedPermanently or
        HttpStatusCode.Found or
        HttpStatusCode.SeeOther or
        HttpStatusCode.TemporaryRedirect or
        HttpStatusCode.PermanentRedirect;
}
