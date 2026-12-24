using Microsoft.Extensions.Logging;

namespace UdoWcl.MobileApp.Services;

/// <summary>
/// Completes a member logout that failed to reach the server (offline, timeout, 5xx) at
/// the time the user signed out. <see cref="AuthService.LogoutAsync"/> always clears local
/// credentials immediately, but if the server call itself failed, the refresh token it
/// captured is persisted (<see cref="TokenService.SetPendingLogoutAsync"/>) so this service
/// can retry the server-side revocation later — otherwise "logout" would only be a local
/// UI state change and the refresh token would remain usable against the API indefinitely.
/// </summary>
/// <remarks>
/// Call <see cref="TryRetryAsync"/> on app start and whenever connectivity is restored.
/// Uses the un-intercepted "AuthRefresh" named client (no <see cref="AuthHeaderHandler"/>/
/// <see cref="AuthTokenRefreshHandler"/>) so retrying a stale logout can never attach the
/// CURRENT (possibly different, already re-logged-in) session's token, and can never
/// re-enter the refresh/401 handling pipeline.
/// </remarks>
public partial class PendingLogoutRetryService
{
    private readonly ITokenService _tokenService;
    private readonly MemberTokenRefresher _refresher;
    private readonly ILogger<PendingLogoutRetryService> _log;
    private readonly Func<string, string?, CancellationToken, Task<LogoutAttempt>> _logout;
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>
    /// Test constructor: injects the logout HTTP call so unit tests never need MAUI HTTP/JSON.
    /// </summary>
    internal PendingLogoutRetryService(
        ITokenService tokenService,
        MemberTokenRefresher refresher,
        ILogger<PendingLogoutRetryService> log,
        Func<string, string?, CancellationToken, Task<LogoutAttempt>> logout)
    {
        _tokenService = tokenService;
        _refresher = refresher;
        _log = log;
        _logout = logout;
    }

    public async Task TryRetryAsync(CancellationToken cancellationToken = default)
    {
        if (!await _gate.WaitAsync(0, cancellationToken))
            return; // a retry is already in flight
        try
        {
            var pending = await _tokenService.GetPendingLogoutAsync();
            if (pending is null)
                return;

            var accessToken = pending.Value.AccessToken;
            var refreshToken = pending.Value.RefreshToken;

            // A newer login owns this device. Never refresh the captured token: rotation
            // replay is treated as theft and revokes every session for the member.
            if (await HasNewerSessionAsync())
            {
                await FinishSupersededLogoutAsync(accessToken, refreshToken, cancellationToken);
                return;
            }

            var attempt = await _logout(accessToken, refreshToken, cancellationToken);
            if (attempt.Succeeded)
            {
                _tokenService.ClearPendingLogout();
                return;
            }

            if (string.IsNullOrEmpty(refreshToken))
                return;

            // Login can complete while the logout call is in flight.
            if (await HasNewerSessionAsync())
            {
                await FinishSupersededLogoutAsync(accessToken, refreshToken, cancellationToken);
                return;
            }

            var refreshed = await _refresher.RefreshWithoutPersistAsync(refreshToken, cancellationToken);
            if (refreshed.Failure == RefreshFailureKind.Rejected)
            {
                // Captured refresh token is dead. Retrying it cannot complete logout,
                // and presenting it again would be treated as token theft.
                _tokenService.ClearPendingLogout();
                return;
            }

            if (!refreshed.IsSuccess || refreshed.Result is null)
                return;

            // Refresh already consumed the captured token. Logout must revoke the
            // rotated replacement, not the hash that was just revoked.
            var rotatedAccess = refreshed.Result.Token;
            var rotatedRefresh = refreshed.Result.RefreshToken;
            var rotatedAttempt = await _logout(rotatedAccess, rotatedRefresh, cancellationToken);
            if (rotatedAttempt.Succeeded)
            {
                _tokenService.ClearPendingLogout();
                return;
            }

            if (!string.IsNullOrEmpty(rotatedRefresh))
                await _tokenService.SetPendingLogoutAsync(rotatedAccess, rotatedRefresh);
        }
        catch (Exception ex)
        {
            // Still offline/unreachable — leave the pending entry for the next trigger.
            _log.LogDebug(ex, "Pending member logout retry failed; will retry later.");
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// A live session exists, so this retry must not rotate the captured refresh token.
    /// A still-valid captured access token can revoke only that token. If it is already
    /// rejected, drop the pending entry rather than refresh it later.
    /// </summary>
    private async Task FinishSupersededLogoutAsync(
        string accessToken, string? refreshToken, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(refreshToken))
        {
            _tokenService.ClearPendingLogout();
            return;
        }

        var attempt = await _logout(accessToken, refreshToken, cancellationToken);
        if (attempt.Succeeded || attempt.Unauthorized)
            _tokenService.ClearPendingLogout();
    }

    private async Task<bool> HasNewerSessionAsync() =>
        !string.IsNullOrEmpty(await _tokenService.GetTokenAsync());

    internal readonly record struct LogoutAttempt(bool Succeeded, bool Unauthorized)
    {
        public static LogoutAttempt Success { get; } = new(true, false);
        public static LogoutAttempt Rejected { get; } = new(false, true);
        public static LogoutAttempt Failed { get; } = new(false, false);
    }
}
