using System.Text.Json;

namespace UdoWcl.MobileApp.Helpers;

/// <summary>
/// JWT access-token expiry checks with no MAUI / SecureStorage dependency.
/// </summary>
public static class JwtAccessToken
{
    /// <summary>
    /// Treat the token as expired this many seconds before <c>exp</c> to avoid
    /// edge-case 401s from clock skew.
    /// </summary>
    public const int ClockSkewSeconds = 30;

    public static bool IsExpired(string token, DateTimeOffset? utcNow = null)
    {
        try
        {
            var parts = token.Split('.');
            if (parts.Length != 3) return true;
            var payload = parts[1];
            // Base64URL -> Base64
            payload = payload.Replace('-', '+').Replace('_', '/');
            // Pad
            var pad = payload.Length % 4;
            if (pad > 0) payload = payload.PadRight(payload.Length + (4 - pad), '=');
            var bytes = Convert.FromBase64String(payload);
            var doc = JsonDocument.Parse(bytes);
            if (doc.RootElement.TryGetProperty("exp", out var exp))
            {
                var expiry = DateTimeOffset.FromUnixTimeSeconds(exp.GetInt64());
                return expiry < (utcNow ?? DateTimeOffset.UtcNow).AddSeconds(ClockSkewSeconds);
            }
            // No exp claim — fail closed: treat as expired
            return true;
        }
        catch
        {
        }
        // Malformed token — treat as expired
        return true;
    }
}
