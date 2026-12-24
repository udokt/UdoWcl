using System.Collections.Generic;
using System.Threading.Tasks;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Services;

namespace UdoWcl.Tests.Fakes;

/// <summary>Minimal IAuthService stub for tests that only need PointsEngine's OTP calls to succeed.</summary>
public class FakeAuthService : IAuthService
{
    public List<(string Mobile, string Purpose)> SentOtps { get; } = new();
    public bool SucceedSend { get; set; } = true;
    public bool SucceedConsume { get; set; } = true;

    public Task SendOtpAsync(string mobileNumber, string purpose)
    {
        SentOtps.Add((mobileNumber, purpose));
        if (!SucceedSend) throw new UdoWcl.ApiService.Common.OtpDeliveryFailedException(mobileNumber);
        return Task.CompletedTask;
    }

    public Task<(bool valid, string? error)> VerifyOtpAsync(string mobileNumber, string otpCode, string purpose) =>
        Task.FromResult<(bool, string?)>((SucceedConsume, SucceedConsume ? null : "InvalidOrExpiredOtp"));

    public Task<(bool valid, string? error)> ConsumeOtpAsync(string mobileNumber, string otpCode, string purpose) =>
        Task.FromResult<(bool, string?)>((SucceedConsume, SucceedConsume ? null : "InvalidOrExpiredOtp"));

    public Task<(MemberAuthResponse? data, string? error)> MemberLoginAsync(int companyId, string mobileNumber, string otpCode) =>
        throw new System.NotSupportedException();

    public Task<MemberAuthResponse?> IssueMemberTokensAsync(int memberId) =>
        throw new System.NotSupportedException();

    public Task<MemberAuthResponse?> RefreshMemberTokenAsync(string refreshToken) =>
        throw new System.NotSupportedException();

    public Task LogoutMemberAsync(int memberId, string? refreshToken = null) =>
        throw new System.NotSupportedException();

    public Task<bool> MemberExistsAsync(int companyId, string mobileNumber) =>
        throw new System.NotSupportedException();

    public Task<AuthTokenResponse?> OperatorLoginAsync(OperatorLoginRequest request) =>
        throw new System.NotSupportedException();

    public Task<AuthTokenResponse?> RefreshOperatorTokenAsync(string refreshToken) =>
        throw new System.NotSupportedException();

    public Task LogoutOperatorAsync(string userId) =>
        throw new System.NotSupportedException();

    public Task<(bool success, string? error, string? setPasswordToken)> InviteOperatorAsync(InviteOperatorRequest request) =>
        throw new System.NotSupportedException();

    public Task<(bool success, string? error, OperatorDto? dto)> CreateOperatorDirectAsync(CreateOperatorRequest request) =>
        throw new System.NotSupportedException();

    public Task<(bool success, string? error, OperatorDto? dto)> CreateCashierDirectAsync(CreateCashierRequest request) =>
        throw new System.NotSupportedException();

    public Task<StaffDeleteResult> DeleteStaffUserAsync(string userId) =>
        throw new System.NotSupportedException();

    public Task<(bool success, string? resetToken)> ForgotPasswordAsync(string email) =>
        throw new System.NotSupportedException();

    public Task<(bool success, string? error)> SetPasswordAsync(SetPasswordRequest request) =>
        throw new System.NotSupportedException();

    public Task<(bool success, string? error)> ChangePasswordAsync(string userId, ChangePasswordRequest request) =>
        throw new System.NotSupportedException();
}
