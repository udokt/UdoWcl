using System.Net;

namespace UdoWcl.MobileApp.Services;

public partial class MemberTokenRefresher
{
    private readonly ITokenService _tokenService;
    private readonly Func<string, CancellationToken, Task<RefreshOutcome>> _refreshCore;

    // Single GLOBAL gate for the entire read-refresh-persist cycle. Every caller in the
    // app (AuthService.RestoreSessionAsync at startup AND AuthTokenRefreshHandler on a
    // 401) goes through this same lock, so a startup refresh and a mid-session 401
    // refresh can never race each other with two different (one stale, one current)
    // refresh token values — there is only ever one refresh token value observed for
    // the entire duration a refresh is executing.
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>
    /// Test constructor: injects the refresh HTTP call so unit tests never need MAUI
    /// <see cref="IHttpClientFactory"/> / source-generated JSON.
    /// </summary>
    internal MemberTokenRefresher(ITokenService tokenService, Func<string, CancellationToken, Task<RefreshOutcome>> refreshCore)
    {
        _tokenService = tokenService;
        _refreshCore = refreshCore;
    }

    /// <summary>
    /// Refreshes the member session. Always reads the CURRENT refresh token from
    /// <see cref="ITokenService"/> under the global gate (never trusts a token value a
    /// caller captured earlier, which may already be stale/rotated by the time the
    /// gate is acquired) and persists the rotated tokens itself before returning, so
    /// callers never have to write tokens back individually.
    /// </summary>
    /// <param name="knownStaleAccessToken">
    /// The access token the caller observed fail (e.g. the Authorization header on the
    /// request that got a 401), if any. Used only as a fast-path: if another caller
    /// already refreshed while we waited for the gate, the stored access token will
    /// have moved on from this value and we skip hitting the network again.
    /// </param>
    public async Task<RefreshOutcome> RefreshAsync(string? knownStaleAccessToken = null, CancellationToken cancellationToken = default)
    {
        // CancellationToken.None while holding the gate: the shared refresh cycle must
        // not be cancelled by whichever caller happens to abandon its own request
        // first — doing so could leave the gate held by a cancelled task's cleanup or
        // leave the refresh token consumed server-side with nothing persisted locally.
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (knownStaleAccessToken is not null)
            {
                var currentAccess = await _tokenService.GetTokenAsync();
                if (!string.IsNullOrEmpty(currentAccess) &&
                    !string.Equals(knownStaleAccessToken, currentAccess, StringComparison.Ordinal))
                {
                    var currentRefresh = await _tokenService.GetRefreshTokenAsync();
                    return RefreshOutcome.Succeeded(new MemberAuthResult(currentAccess, 0, string.Empty, null, null, 0, 0, currentRefresh, DateTime.MinValue));
                }
            }

            var refreshToken = await _tokenService.GetRefreshTokenAsync();
            if (string.IsNullOrEmpty(refreshToken))
                return RefreshOutcome.Failed(RefreshFailureKind.Rejected);

            var outcome = await _refreshCore(refreshToken, CancellationToken.None);
            if (outcome.IsSuccess)
            {
                await _tokenService.SetTokenAsync(outcome.Result!.Token);
                if (!string.IsNullOrEmpty(outcome.Result.RefreshToken))
                    await _tokenService.SetRefreshTokenAsync(outcome.Result.RefreshToken);
            }

            return outcome;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Performs a standalone refresh call for a captured refresh token WITHOUT reading
    /// or writing the live session tokens in <see cref="ITokenService"/>. Used by
    /// <see cref="PendingLogoutRetryService"/> to obtain a fresh access token for a
    /// captured (and already locally-cleared) logout session, so retrying the pending
    /// server-side logout never touches/overwrites whatever session the user is
    /// currently (possibly already re-)logged in with.
    /// </summary>
    public Task<RefreshOutcome> RefreshWithoutPersistAsync(string refreshToken, CancellationToken cancellationToken = default) =>
        _refreshCore(refreshToken, cancellationToken);

    /// <summary>
    /// 401/403 are a dead refresh token. Every other status, including 5xx, is retryable.
    /// </summary>
    internal static RefreshFailureKind ClassifyHttpStatus(HttpStatusCode statusCode) =>
        statusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
            ? RefreshFailureKind.Rejected
            : RefreshFailureKind.Transient;
}
