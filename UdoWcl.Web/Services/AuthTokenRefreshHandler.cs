using System.Net;
using UdoWcl.Web.Auth;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace UdoWcl.Web.Services;

// NOTE: JwtAuthStateProvider is intentionally NOT injected directly into this handler's
// constructor. This handler is attached to UdoWclApiClient's HttpClient pipeline via
// AddHttpMessageHandler<AuthTokenRefreshHandler>(), and JwtAuthStateProvider itself depends
// on UdoWclApiClient. A direct constructor dependency here would create a circular DI graph
// (JwtAuthStateProvider -> UdoWclApiClient -> AuthTokenRefreshHandler -> JwtAuthStateProvider)
// which throws a reentrant "ValueFactory attempted to access the Value property of this
// instance" exception from the ServiceProvider. Resolving it lazily via IServiceProvider
// inside SendAsync defers the lookup until after the outer resolution has completed.
public class AuthTokenRefreshHandler(HttpClient http, ITokenRefresher refresher, IServiceProvider services, ILogger<AuthTokenRefreshHandler> log)
    : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var response = await base.SendAsync(request, cancellationToken);
        if (response.StatusCode != HttpStatusCode.Unauthorized)
            return response;

        // Never attempt refresh for auth endpoints themselves (login/refresh/otp/logout).
        if (IsAuthEndpoint(request.RequestUri))
            return response;

        // Attempt a single refresh (TokenRefresher uses a separate HttpClient with no handler).
        var newToken = await refresher.TryRefreshAsync();
        if (string.IsNullOrWhiteSpace(newToken))
        {
            // Failed refresh — mark logged out (resolved lazily to avoid a constructor-time DI cycle)
            try
            {
                var authProvider = services.GetRequiredService<JwtAuthStateProvider>();
                await authProvider.MarkLoggedOutAsync();
            }
            catch { }
            return response;
        }

        // Retry original request with new token
        var cloned = await CloneHttpRequestMessageAsync(request);
        cloned.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", newToken);
        return await base.SendAsync(cloned, cancellationToken);
    }

    private static bool IsAuthEndpoint(Uri? uri)
    {
        if (uri is null) return false;
        return uri.AbsolutePath.Contains("/api/auth/", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<HttpRequestMessage> CloneHttpRequestMessageAsync(HttpRequestMessage req)
    {
        var clone = new HttpRequestMessage(req.Method, req.RequestUri);
        // Copy headers
        foreach (var h in req.Headers)
            clone.Headers.TryAddWithoutValidation(h.Key, h.Value);

        if (req.Content != null)
        {
            var ms = new MemoryStream();
            await req.Content.CopyToAsync(ms);
            ms.Position = 0;
            var content = new StreamContent(ms);
            if (req.Content.Headers != null)
                foreach (var h in req.Content.Headers)
                    content.Headers.Add(h.Key, h.Value);
            clone.Content = content;
        }

        return clone;
    }
}
