namespace UdoWcl.MobileApp.Services;

/// <summary>
/// Test-only stand-in. The real <c>AuthHeaderHandler</c> depends on MAUI
/// <c>TokenService</c> and cannot be compiled into the net10.0 test assembly.
/// <see cref="AuthTokenRefreshHandler"/> only needs the static anonymous-route check.
/// </summary>
public class AuthHeaderHandler
{
    public static bool IsAnonymousEndpoint(Uri? uri) =>
        uri is not null && uri.AbsolutePath.Contains("/api/auth/", StringComparison.OrdinalIgnoreCase);
}
