using UdoWcl.MobileApp.Services;

namespace UdoWcl.Tests.Fakes;

public class FakeMemberAuthApi : IMemberAuthApi
{
    public ApiResult<bool> ExistsResult { get; set; } = ApiResult<bool>.Success(true);
    public ApiResult<string> SendOtpResult { get; set; } = ApiResult<string>.Success("ok");
    public ApiResult<string> VerifyOtpResult { get; set; } = ApiResult<string>.Success("ok");
    public ApiResult<MemberAuthResult> LoginResult { get; set; } = ApiResult<MemberAuthResult>.Failure("not-configured");
    public ApiResult<MemberAuthResult> RegisterResult { get; set; } = ApiResult<MemberAuthResult>.Failure("not-configured");
    public ApiResult<object> LogoutResult { get; set; } = ApiResult<object>.Success(new object());
    public Exception? LogoutThrows { get; set; }

    public int SendOtpCalls { get; private set; }
    public int LoginCalls { get; private set; }
    public int RegisterCalls { get; private set; }
    public int LogoutCalls { get; private set; }
    public string? LastSendOtpPurpose { get; private set; }
    public RegisterMemberBody? LastRegisterBody { get; private set; }

    public Task<ApiResult<bool>> CheckMemberExistsAsync(int companyId, string mobileNumber, CancellationToken ct = default) =>
        Task.FromResult(ExistsResult);

    public Task<ApiResult<string>> SendOtpAsync(string mobileNumber, string purpose = "MemberLogin", CancellationToken ct = default)
    {
        SendOtpCalls++;
        LastSendOtpPurpose = purpose;
        return Task.FromResult(SendOtpResult);
    }

    public Task<ApiResult<string>> VerifyOtpAsync(string mobileNumber, string otpCode, string purpose = "MemberLogin", CancellationToken ct = default) =>
        Task.FromResult(VerifyOtpResult);

    public Task<ApiResult<MemberAuthResult>> MemberLoginAsync(int companyId, string mobileNumber, string otpCode, CancellationToken ct = default)
    {
        LoginCalls++;
        return Task.FromResult(LoginResult);
    }

    public Task<ApiResult<MemberAuthResult>> RegisterMemberAsync(int companyId, RegisterMemberBody body, CancellationToken ct = default)
    {
        RegisterCalls++;
        LastRegisterBody = body;
        return Task.FromResult(RegisterResult);
    }

    public string? LastLogoutRefreshToken { get; private set; }

    public Task<ApiResult<object>> MemberLogoutAsync(string? refreshToken = null, CancellationToken ct = default)
    {
        LogoutCalls++;
        LastLogoutRefreshToken = refreshToken;
        if (LogoutThrows is not null)
            throw LogoutThrows;
        return Task.FromResult(LogoutResult);
    }
}
