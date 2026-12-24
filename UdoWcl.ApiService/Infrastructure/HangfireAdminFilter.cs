using System.Net.Http.Headers;
using System.Text;
using Hangfire.Dashboard;

namespace UdoWcl.ApiService.Infrastructure;

/// <summary>
/// Hangfire dashboard auth:
///   Development — loopback requests pass through without credentials.
///   Otherwise    — HTTP Basic Auth; credentials come from Hangfire:User / Hangfire:Password config.
///                  With either value missing nobody gets in (there is no default password).
/// </summary>
public class HangfireAdminFilter(IWebHostEnvironment env, IConfiguration config) : IDashboardAuthorizationFilter
{
    public bool Authorize(DashboardContext context)
    {
        var http = context.GetHttpContext();

        // Allow loopback in development without credentials
        if (env.IsDevelopment() && http.Connection.RemoteIpAddress is { } ip
            && System.Net.IPAddress.IsLoopback(ip))
            return true;

        // HTTP Basic Auth for all other cases
        var authHeader = http.Request.Headers.Authorization.FirstOrDefault();
        if (authHeader is null || !authHeader.StartsWith("Basic "))
        {
            Challenge(http);
            return false;
        }

        try
        {
            var encoded    = authHeader["Basic ".Length..].Trim();
            var decoded    = Encoding.UTF8.GetString(Convert.FromBase64String(encoded));
            var colonIndex = decoded.IndexOf(':');
            if (colonIndex < 0) { Challenge(http); return false; }

            var user     = decoded[..colonIndex];
            var password = decoded[(colonIndex + 1)..];

            var expectedUser = config["Hangfire:User"];
            var expectedPass = config["Hangfire:Password"];

            if (!string.IsNullOrEmpty(expectedUser) && !string.IsNullOrEmpty(expectedPass)
                && user == expectedUser && password == expectedPass)
                return true;
        }
        catch
        {
            // malformed header — fall through to challenge
        }

        Challenge(http);
        return false;
    }

    private static void Challenge(HttpContext http)
    {
        http.Response.StatusCode = 401;
        http.Response.Headers.WWWAuthenticate = "Basic realm=\"Hangfire Dashboard\"";
    }
}

