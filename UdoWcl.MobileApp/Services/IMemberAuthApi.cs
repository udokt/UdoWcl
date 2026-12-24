namespace UdoWcl.MobileApp.Services;

/// <summary>
/// Member OTP login/register/logout API surface used by <see cref="AuthService"/>.
/// </summary>
public interface IMemberAuthApi
{
    Task<ApiResult<bool>> CheckMemberExistsAsync(int companyId, string mobileNumber, CancellationToken ct = default);
    Task<ApiResult<string>> SendOtpAsync(string mobileNumber, string purpose = "MemberLogin", CancellationToken ct = default);
    Task<ApiResult<string>> VerifyOtpAsync(string mobileNumber, string otpCode, string purpose = "MemberLogin", CancellationToken ct = default);
    Task<ApiResult<MemberAuthResult>> MemberLoginAsync(int companyId, string mobileNumber, string otpCode, CancellationToken ct = default);
    Task<ApiResult<MemberAuthResult>> RegisterMemberAsync(int companyId, RegisterMemberBody body, CancellationToken ct = default);
    Task<ApiResult<object>> MemberLogoutAsync(string? refreshToken = null, CancellationToken ct = default);
}
