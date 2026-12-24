using System.Net;
using System.Text;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Logging;
using UdoWcl.MobileApp.Messages;

namespace UdoWcl.MobileApp.Services;

/// <summary>
/// Retries a request once after refreshing the member access token on 401.
/// Refresh calls intentionally use a separate named HttpClient ("AuthRefresh")
/// that does NOT include this handler, so a 401 from the refresh endpoint can
/// never re-enter this handler and deadlock the static SemaphoreSlim.
/// A refresh is a logout only when the server rejects the refresh token (401/403).
/// Timeouts and 5xx keep the stored session and surface a retryable error.
/// </summary>
public class AuthTokenRefreshHandler(
    ITokenService tokenService,
    MemberTokenRefresher refresher,
    ILogger<AuthTokenRefreshHandler> log) : DelegatingHandler
{
    internal const string SessionRefreshUnavailableCode = "SessionRefreshUnavailable";

    // Tags a 401 response that this handler has already reacted to (forced logout +
    // broadcast UnauthorizedMessage) so downstream code (UdoWclMobileApiClient.ParseAsync)
    // doesn't broadcast a second, duplicate UnauthorizedMessage for the same failure.
    internal static readonly HttpRequestOptionsKey<bool> UnauthorizedHandledKey = new("UdoWcl.UnauthorizedHandled");

    // Tags a 401 whose refresh failed for a transient reason. Tokens are kept.
    // ParseAsync must not treat that 401 as a dead session.
    internal static readonly HttpRequestOptionsKey<bool> TransientAuthFailureKey = new("UdoWcl.TransientAuthFailure");

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var response = await base.SendAsync(request, cancellationToken);
        if (response.StatusCode != HttpStatusCode.Unauthorized)
            return response;

        // Never attempt refresh / force-logout for anonymous auth endpoints.
        // A wrong OTP on login/register or otp/verify must not wipe a stored session
        // or broadcast UnauthorizedMessage (e.g. user still on login screen).
        if (IsAuthEndpoint(request.RequestUri) || AuthHeaderHandler.IsAnonymousEndpoint(request.RequestUri))
            return response;

        // All refresh coordination (including the "did someone else already refresh
        // while we waited?" fast path and read-refresh-persist atomicity) lives behind
        // MemberTokenRefresher's single global gate, shared with AuthService's
        // startup RestoreSessionAsync call — this handler no longer takes its own
        // separate lock, which previously allowed a startup refresh and a 401-triggered
        // refresh to race each other using two different refresh token values.
        var refreshResult = await refresher.RefreshAsync(GetBearerToken(request), cancellationToken);
        if (!refreshResult.IsSuccess)
        {
            if (refreshResult.Failure == RefreshFailureKind.Rejected)
            {
                await ForceLogoutAsync();
                request.Options.Set(UnauthorizedHandledKey, true);
                return response;
            }

            // Timeout, DNS, or 5xx: the refresh token may still be valid. Do not clear it
            // and do not broadcast UnauthorizedMessage. Mark the request so ParseAsync
            // cannot treat the original 401 as a dead session, and return a retryable error.
            log.LogInformation("Member refresh unavailable; keeping the stored session.");
            request.Options.Set(TransientAuthFailureKey, true);
            return CreateRetryableResponse(request, response);
        }

        // No need to update any typed client instance: Authorization header is attached per-request
        // by AuthHeaderHandler reading TokenService (single source of truth).

        var cloned = await CloneHttpRequestMessageAsync(request);
        cloned.Headers.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", refreshResult.Result!.Token);
        var clonedResponse = await base.SendAsync(cloned, cancellationToken);
        response.Dispose(); // superseded by clonedResponse — avoid leaking the original 401
        return clonedResponse;
    }

    private static HttpResponseMessage CreateRetryableResponse(HttpRequestMessage request, HttpResponseMessage original)
    {
        var retryable = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
        {
            RequestMessage = request,
            ReasonPhrase = "Session refresh unavailable",
            Content = new StringContent(
                "{\"success\":false,\"errorMessage\":\"" + SessionRefreshUnavailableCode + "\"}",
                Encoding.UTF8,
                "application/json")
        };
        original.Dispose();
        return retryable;
    }

    private async Task ForceLogoutAsync()
    {
        try
        {
            await tokenService.ClearAllAsync();
        }
        catch (Exception ex)
        {
            log.LogDebug(ex, "Failed clearing tokens after refresh failure.");
        }

        try
        {
            WeakReferenceMessenger.Default.Send(new UnauthorizedMessage());
        }
        catch (Exception ex)
        {
            log.LogDebug(ex, "Failed sending UnauthorizedMessage after refresh failure.");
        }
    }

    private static bool IsAuthEndpoint(Uri? uri)
    {
        if (uri is null) return false;
        var path = uri.AbsolutePath;
        return path.Contains("/api/auth/", StringComparison.OrdinalIgnoreCase);
    }

    private static string? GetBearerToken(HttpRequestMessage request)
    {
        var auth = request.Headers.Authorization;
        if (auth is null) return null;
        if (!string.Equals(auth.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase)) return null;
        return auth.Parameter;
    }

    private static async Task<HttpRequestMessage> CloneHttpRequestMessageAsync(HttpRequestMessage req)
    {
        var clone = new HttpRequestMessage(req.Method, req.RequestUri);
        foreach (var h in req.Headers)
            clone.Headers.TryAddWithoutValidation(h.Key, h.Value);

        if (req.Content != null)
        {
            var ms = new MemoryStream();
            await req.Content.CopyToAsync(ms);
            ms.Position = 0;
            var content = new StreamContent(ms);
            if (req.Content.Headers != null)
            {
                foreach (var h in req.Content.Headers)
                    content.Headers.Add(h.Key, h.Value);
            }
            clone.Content = content;
        }

        return clone;
    }
}
