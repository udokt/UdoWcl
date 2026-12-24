namespace UdoWcl.MobileApp.Services;

public partial class AuthService(IMemberAuthApi api, ITokenService tokenService, MemberTokenRefresher refresher)
{
    public const int CompanyId = 1; // Change per deployment

    public async Task<(bool Success, string? Error, string Purpose)> SendOtpAsync(string mobileNumber)
    {
        var existsResult = await api.CheckMemberExistsAsync(CompanyId, mobileNumber);
        // Fail closed: if existence cannot be verified, do not guess purpose.
        // Guessing MemberRegister for an existing member (or vice versa) breaks OTP consume rules.
        if (!existsResult.IsSuccess)
            return (false, existsResult.Error ?? "MemberExistsCheckFailed", "MemberLogin");

        var purpose = existsResult.Data ? "MemberLogin" : "MemberRegister";
        var result = await api.SendOtpAsync(mobileNumber, purpose);
        return result.IsSuccess ? (true, null, purpose) : (false, result.Error, purpose);
    }

    public async Task<(bool Success, string? Error, bool IsNewMember)> VerifyOtpAndLoginAsync(
        string mobileNumber, string otpCode, string purpose)
    {
        // Read-only pre-check for UX. Consequential OTP consume happens in login/register.
        var verifyResult = await api.VerifyOtpAsync(mobileNumber, otpCode, purpose);
        if (!verifyResult.IsSuccess)
            return (false, verifyResult.Error, false);

        // New members: OTP purpose is MemberRegister. Do not call MemberLogin
        // (that consumes MemberLogin). Proceed to registration form instead.
        if (string.Equals(purpose, "MemberRegister", StringComparison.Ordinal))
            return (true, null, true);

        // Existing members: consume MemberLogin OTP and issue JWT.
        var loginResult = await api.MemberLoginAsync(CompanyId, mobileNumber, otpCode);
        if (loginResult.IsSuccess && loginResult.Data is not null)
        {
            await PersistAuthAsync(loginResult.Data);
            return (true, null, false);
        }

        return (false, loginResult.Error, false);
    }

    public async Task<(bool Success, string? Error)> RegisterAndLoginAsync(
        string mobileNumber, string otpCode,
        string? firstName, string? lastName, string? email,
        DateTime? dateOfBirth,
        string? address, string? city, string? postCode,
        bool consentMarketing)
    {
        // Atomic server path: consumes MemberRegister OTP once and returns JWT + refresh.
        var reg = await api.RegisterMemberAsync(CompanyId,
            new RegisterMemberBody(mobileNumber, otpCode, firstName, lastName, email,
                BirthDate: dateOfBirth,
                Address: address,
                City: city,
                PostCode: postCode,
                ConsentSms: consentMarketing,
                ConsentEmail: consentMarketing,
                ConsentViber: consentMarketing));
        if (!reg.IsSuccess || reg.Data is null)
            return (false, reg.Error ?? "RegisterFailed");

        await PersistAuthAsync(reg.Data);
        return (true, null);
    }

    private async Task PersistAuthAsync(MemberAuthResult d)
    {
        await tokenService.SetTokenAsync(d.Token);
        if (!string.IsNullOrEmpty(d.RefreshToken))
            await tokenService.SetRefreshTokenAsync(d.RefreshToken);
        await tokenService.SetMemberInfoAsync(new MemberInfo(
            d.MemberId, d.MobileNumber, d.FirstName, d.LastName,
            d.CompanyId, d.TotalUsablePoints));

        // Drop a queued offline logout before its retry can run. The retry must not
        // refresh that captured token once this session exists (MOB-003).
        tokenService.ClearPendingLogout();
    }

    public async Task LogoutAsync()
    {
        // Capture the exact tokens in use for this session before anything is cleared,
        // so a failed server call below can still be retried later with the right values.
        var accessToken = await tokenService.GetTokenAsync();
        var refreshToken = await tokenService.GetRefreshTokenAsync();

        var serverLoggedOut = false;
        try
        {
            // Sending the exact refresh token this session used means the server revokes
            // only that token, never every active session for the member (MOB-003).
            var result = await api.MemberLogoutAsync(refreshToken);
            serverLoggedOut = result.IsSuccess;
        }
        catch (Exception ex)
        {
            // Network-level failure (offline/timeout) — MemberLogoutAsync did not
            // even complete a request/response round trip.
            CaptureLogoutException(ex);
        }

        if (!serverLoggedOut && !string.IsNullOrEmpty(accessToken))
        {
            // Logout never reached the server (or the server rejected/errored on it): the
            // refresh token this session used remains valid indefinitely unless revoked.
            // Persist it for PendingLogoutRetryService to complete on next app start /
            // connectivity-restored, so "logout" stays a real security boundary rather
            // than only a local UI state change.
            await tokenService.SetPendingLogoutAsync(accessToken, refreshToken);
        }

        await tokenService.ClearAllAsync();
    }

    public async Task<bool> RestoreSessionAsync()
    {
        var token = await tokenService.GetTokenAsync();
        if (string.IsNullOrEmpty(token)) return false;
        // If token is still valid, restore
        if (await tokenService.IsLoggedInAsync())
        {
            return true;
        }

        // Otherwise refresh via the shared refresher, which goes through the same
        // global gate used by AuthTokenRefreshHandler on a 401 (so this startup
        // refresh can never race a mid-session refresh with two different token
        // values) and persists the rotated tokens itself.
        var refreshResult = await refresher.RefreshAsync(token);
        if (refreshResult.IsSuccess)
            return true;

        // A blip must not dump the member onto the OTP screen. The access token is
        // expired, but the refresh token is still stored and the next API call can retry.
        if (refreshResult.Failure == RefreshFailureKind.Transient)
            return true;

        await tokenService.ClearAllAsync();
        return false;
    }

    static partial void CaptureLogoutException(Exception ex);
}
