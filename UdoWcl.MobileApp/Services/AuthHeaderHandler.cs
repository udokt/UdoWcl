using System.Net.Http.Headers;
using Microsoft.Extensions.Logging;

namespace UdoWcl.MobileApp.Services;

public class AuthHeaderHandler(TokenService tokenService, ILogger<AuthHeaderHandler> log) : DelegatingHandler
{
    internal static bool IsAnonymousEndpoint(Uri? uri)
    {
        if (uri is null) return false;
        var path = uri.AbsolutePath;
        // Allowlist: OTP, member-exists, member login/refresh, anonymous register,
        // version, legal, postal codes
        return path.Contains("/api/auth/otp/", StringComparison.OrdinalIgnoreCase)
            || path.Contains("/api/auth/member-exists", StringComparison.OrdinalIgnoreCase)
            || path.Contains("/api/auth/member/login", StringComparison.OrdinalIgnoreCase)
            || path.Contains("/api/auth/member/refresh", StringComparison.OrdinalIgnoreCase)
            || IsAnonymousMemberRegister(path)
            || path.Contains("/api/version/", StringComparison.OrdinalIgnoreCase)
            || path.Contains("/api/legal/", StringComparison.OrdinalIgnoreCase)
            || path.Contains("/api/postal-codes/", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// POST /api/companies/{id}/members is anonymous registration.
    /// Nested member routes (by-mobile, {id}, etc.) remain authenticated.
    /// </summary>
    private static bool IsAnonymousMemberRegister(string path)
    {
        // Expect: /api/companies/{int}/members  (optional trailing slash)
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments.Length == 4
            && segments[0].Equals("api", StringComparison.OrdinalIgnoreCase)
            && segments[1].Equals("companies", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(segments[2], out _)
            && segments[3].Equals("members", StringComparison.OrdinalIgnoreCase);
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            if (!IsAnonymousEndpoint(request.RequestUri))
            {
                var token = await tokenService.GetTokenAsync();
                if (!string.IsNullOrEmpty(token))
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                }
            }
        }
        catch (Exception ex)
        {
            log.LogDebug(ex, "Failed attaching auth header; proceeding unauthenticated.");
        }

        return await base.SendAsync(request, cancellationToken);
    }
}
