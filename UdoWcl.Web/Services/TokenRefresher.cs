using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Microsoft.Extensions.Logging;

namespace UdoWcl.Web.Services;

// NOTE: UdoWclApiClient is intentionally NOT injected directly into this service's
// constructor. TokenRefresher is consumed by AuthTokenRefreshHandler, which is attached to
// UdoWclApiClient's own HttpClient pipeline via AddHttpMessageHandler<AuthTokenRefreshHandler>().
// A direct constructor dependency on UdoWclApiClient here would create a circular DI graph
// (UdoWclApiClient -> AuthTokenRefreshHandler -> ITokenRefresher -> TokenRefresher -> UdoWclApiClient)
// which throws a reentrant "ValueFactory attempted to access the Value property of this
// instance" exception from the ServiceProvider. Resolving it lazily via IServiceProvider
// inside TryRefreshAsync defers the lookup until after the outer resolution has completed.
public class TokenRefresher(IJSRuntime js, IServiceProvider services, ILogger<TokenRefresher> log) : ITokenRefresher
{
    private static readonly SemaphoreSlim _lock = new(1,1);

    public async Task<string?> TryRefreshAsync()
    {
        await _lock.WaitAsync();
        try
        {
            var apiClient = services.GetRequiredService<UdoWclApiClient>();

            string? refresh;
            try
            {
                refresh = await js.InvokeAsync<string?>("udowclAuth.getRefreshToken");
            }
            catch (InvalidOperationException)
            {
                // JS interop isn't available yet (e.g. static/prerendering pass, or the
                // handler fired before the interactive circuit was established). There's
                // nothing we can do here — treat it as "no refresh token available".
                log.LogDebug("TryRefreshAsync: JS interop unavailable (prerendering); skipping refresh.");
                return null;
            }
            catch (JSException)
            {
                return null;
            }

            if (string.IsNullOrWhiteSpace(refresh)) return null;

            // We don't know client type; attempt operator refresh first, then member as fallback
            HttpResponseMessage resp;
            try { resp = await apiClient.RefreshOperatorAsync(new { RefreshToken = refresh }); }
            catch { resp = null!; }

            if (resp is not null && resp.IsSuccessStatusCode)
            {
                var json = await resp.Content.ReadAsStringAsync();
                try
                {
                    using var doc = JsonDocument.Parse(json);
                    var data = doc.RootElement.GetProperty("data");
                    var newToken = data.GetProperty("token").GetString();
                    var newRefresh = data.TryGetProperty("refreshToken", out var rt) ? rt.GetString() : null;
                    if (!string.IsNullOrWhiteSpace(newToken))
                    {
                        await js.InvokeVoidAsync("udowclAuth.setTokens", newToken, newRefresh);
                        apiClient.SetToken(newToken);
                        return newToken;
                    }
                }
                catch { /* fallthrough to member attempt */ }
            }

            // Try member refresh
            HttpResponseMessage? resp2 = null;
            try { resp2 = await apiClient.RefreshMemberAsync(new { RefreshToken = refresh }); }
            catch (Exception ex) { log.LogDebug(ex, "Member token refresh request failed."); resp2 = null; }
            if (resp2 is not null && resp2.IsSuccessStatusCode)
            {
                var json = await resp2.Content.ReadAsStringAsync();
                try
                {
                    using var doc = JsonDocument.Parse(json);
                    var data = doc.RootElement.GetProperty("data");
                    var newToken = data.GetProperty("token").GetString();
                    var newRefresh = data.TryGetProperty("refreshToken", out var rt) ? rt.GetString() : null;
                    if (!string.IsNullOrWhiteSpace(newToken))
                    {
                        await js.InvokeVoidAsync("udowclAuth.setTokens", newToken, newRefresh);
                        apiClient.SetToken(newToken);
                        return newToken;
                    }
                }
                catch { }
            }

            return null;
        }
        finally { _lock.Release(); }
    }
}
