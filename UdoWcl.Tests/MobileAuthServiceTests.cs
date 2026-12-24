using UdoWcl.MobileApp.Services;
using UdoWcl.Tests.Fakes;

namespace UdoWcl.Tests;

public class MobileAuthServiceTests
{
    private const string Mobile = "6912345678";

    private static MemberAuthResult AuthResult() =>
        new("access-token", 42, Mobile, "Test", "Member", 50, 1, "refresh-token", DateTime.UtcNow.AddHours(1));

    private static AuthService CreateSut(
        FakeMemberAuthApi api,
        FakeTokenService tokens,
        Func<string, CancellationToken, Task<RefreshOutcome>>? refreshCore = null)
    {
        var refresher = new MemberTokenRefresher(
            tokens,
            refreshCore ?? ((_, _) => Task.FromResult(RefreshOutcome.Failed(RefreshFailureKind.Rejected))));
        return new AuthService(api, tokens, refresher);
    }

    [Fact]
    public async Task SendOtpAsync_UsesMemberLogin_WhenMemberExists()
    {
        var api = new FakeMemberAuthApi { ExistsResult = ApiResult<bool>.Success(true) };
        var sut = CreateSut(api, new FakeTokenService());

        var (success, error, purpose) = await sut.SendOtpAsync(Mobile);

        Assert.True(success);
        Assert.Null(error);
        Assert.Equal("MemberLogin", purpose);
        Assert.Equal(1, api.SendOtpCalls);
        Assert.Equal("MemberLogin", api.LastSendOtpPurpose);
    }

    [Fact]
    public async Task SendOtpAsync_UsesMemberRegister_WhenMemberDoesNotExist()
    {
        var api = new FakeMemberAuthApi { ExistsResult = ApiResult<bool>.Success(false) };
        var sut = CreateSut(api, new FakeTokenService());

        var (success, _, purpose) = await sut.SendOtpAsync(Mobile);

        Assert.True(success);
        Assert.Equal("MemberRegister", purpose);
        Assert.Equal("MemberRegister", api.LastSendOtpPurpose);
    }

    [Fact]
    public async Task SendOtpAsync_FailsClosed_WhenExistenceCheckFails()
    {
        var api = new FakeMemberAuthApi { ExistsResult = ApiResult<bool>.Failure("timeout") };
        var sut = CreateSut(api, new FakeTokenService());

        var (success, error, purpose) = await sut.SendOtpAsync(Mobile);

        Assert.False(success);
        Assert.Equal("timeout", error);
        Assert.Equal("MemberLogin", purpose);
        Assert.Equal(0, api.SendOtpCalls);
    }

    [Fact]
    public async Task VerifyOtpAndLoginAsync_DoesNotLogin_WhenPurposeIsRegister()
    {
        var api = new FakeMemberAuthApi();
        var tokens = new FakeTokenService();
        var sut = CreateSut(api, tokens);

        var (success, error, isNew) = await sut.VerifyOtpAndLoginAsync(Mobile, "123456", "MemberRegister");

        Assert.True(success);
        Assert.Null(error);
        Assert.True(isNew);
        Assert.Equal(0, api.LoginCalls);
        Assert.Null(tokens.AccessToken);
    }

    [Fact]
    public async Task VerifyOtpAndLoginAsync_PersistsTokens_OnSuccessfulLogin()
    {
        var api = new FakeMemberAuthApi { LoginResult = ApiResult<MemberAuthResult>.Success(AuthResult()) };
        var tokens = new FakeTokenService();
        var sut = CreateSut(api, tokens);

        var (success, error, isNew) = await sut.VerifyOtpAndLoginAsync(Mobile, "123456", "MemberLogin");

        Assert.True(success);
        Assert.Null(error);
        Assert.False(isNew);
        Assert.Equal("access-token", tokens.AccessToken);
        Assert.Equal("refresh-token", tokens.RefreshToken);
        Assert.NotNull(tokens.MemberInfo);
        Assert.Equal(42, tokens.MemberInfo!.MemberId);
    }

    [Fact]
    public async Task VerifyOtpAndLoginAsync_DropsPendingLogout_FromEarlierOfflineLogout()
    {
        var api = new FakeMemberAuthApi { LoginResult = ApiResult<MemberAuthResult>.Success(AuthResult()) };
        var tokens = new FakeTokenService();
        await tokens.SetPendingLogoutAsync("old-access", "old-refresh");
        var sut = CreateSut(api, tokens);

        var (success, _, _) = await sut.VerifyOtpAndLoginAsync(Mobile, "123456", "MemberLogin");

        Assert.True(success);
        Assert.Null(tokens.PendingLogout);
        Assert.Equal("refresh-token", tokens.RefreshToken);
    }

    [Fact]
    public async Task VerifyOtpAndLoginAsync_ReturnsError_WhenOtpInvalid()
    {
        var api = new FakeMemberAuthApi { VerifyOtpResult = ApiResult<string>.Failure("InvalidOrExpiredOtp") };
        var sut = CreateSut(api, new FakeTokenService());

        var (success, error, isNew) = await sut.VerifyOtpAndLoginAsync(Mobile, "000000", "MemberLogin");

        Assert.False(success);
        Assert.Equal("InvalidOrExpiredOtp", error);
        Assert.False(isNew);
        Assert.Equal(0, api.LoginCalls);
    }

    [Fact]
    public async Task RegisterAndLoginAsync_PersistsTokens_OnSuccess()
    {
        var api = new FakeMemberAuthApi { RegisterResult = ApiResult<MemberAuthResult>.Success(AuthResult()) };
        var tokens = new FakeTokenService();
        var sut = CreateSut(api, tokens);

        var (success, error) = await sut.RegisterAndLoginAsync(
            Mobile, "123456", "Test", "Member", "t@example.com",
            new DateTime(1990, 1, 1), "Addr", "Athens", "11111", consentMarketing: true);

        Assert.True(success);
        Assert.Null(error);
        Assert.Equal(1, api.RegisterCalls);
        Assert.True(api.LastRegisterBody!.ConsentSms);
        Assert.Equal("access-token", tokens.AccessToken);
    }

    [Fact]
    public async Task LogoutAsync_ClearsSession_AndDoesNotQueuePending_WhenServerSucceeds()
    {
        var api = new FakeMemberAuthApi();
        var tokens = new FakeTokenService { AccessToken = "a", RefreshToken = "r" };
        var sut = CreateSut(api, tokens);

        await sut.LogoutAsync();

        Assert.Equal(1, api.LogoutCalls);
        Assert.Null(tokens.AccessToken);
        Assert.Null(tokens.PendingLogout);
        Assert.Equal(1, tokens.ClearAllCount);
    }

    [Fact]
    public async Task LogoutAsync_QueuesPendingLogout_WhenServerCallFails()
    {
        var api = new FakeMemberAuthApi { LogoutThrows = new HttpRequestException("offline") };
        var tokens = new FakeTokenService { AccessToken = "a", RefreshToken = "r" };
        var sut = CreateSut(api, tokens);

        await sut.LogoutAsync();

        Assert.NotNull(tokens.PendingLogout);
        Assert.Equal("a", tokens.PendingLogout!.Value.AccessToken);
        Assert.Equal("r", tokens.PendingLogout.Value.RefreshToken);
        Assert.Null(tokens.AccessToken);
        Assert.Equal(1, tokens.ClearAllCount);
    }

    [Fact]
    public async Task RestoreSessionAsync_ReturnsFalse_WhenNoAccessToken()
    {
        var sut = CreateSut(new FakeMemberAuthApi(), new FakeTokenService());

        Assert.False(await sut.RestoreSessionAsync());
    }

    [Fact]
    public async Task RestoreSessionAsync_ReturnsTrue_WhenAccessTokenStillValid()
    {
        var tokens = new FakeTokenService { AccessToken = "valid", LoggedInOverride = true };
        var refreshCalls = 0;
        var sut = CreateSut(new FakeMemberAuthApi(), tokens, (_, _) =>
        {
            refreshCalls++;
            return Task.FromResult(RefreshOutcome.Succeeded(AuthResult()));
        });

        Assert.True(await sut.RestoreSessionAsync());
        Assert.Equal(0, refreshCalls);
    }

    [Fact]
    public async Task RestoreSessionAsync_Refreshes_WhenAccessTokenExpired()
    {
        var tokens = new FakeTokenService
        {
            AccessToken = "expired",
            RefreshToken = "refresh",
            LoggedInOverride = false
        };
        var sut = CreateSut(new FakeMemberAuthApi(), tokens, (_, _) =>
            Task.FromResult(RefreshOutcome.Succeeded(AuthResult())));

        Assert.True(await sut.RestoreSessionAsync());
        Assert.Equal("access-token", tokens.AccessToken);
        Assert.Equal("refresh-token", tokens.RefreshToken);
    }

    [Fact]
    public async Task RestoreSessionAsync_KeepsSession_WhenRefreshIsTransient()
    {
        var tokens = new FakeTokenService
        {
            AccessToken = "expired",
            RefreshToken = "refresh",
            LoggedInOverride = false
        };
        var sut = CreateSut(new FakeMemberAuthApi(), tokens, (_, _) =>
            Task.FromResult(RefreshOutcome.Failed(RefreshFailureKind.Transient)));

        Assert.True(await sut.RestoreSessionAsync());
        Assert.Equal("expired", tokens.AccessToken);
        Assert.Equal("refresh", tokens.RefreshToken);
        Assert.Equal(0, tokens.ClearAllCount);
    }

    [Fact]
    public async Task RestoreSessionAsync_ClearsSession_WhenRefreshIsRejected()
    {
        var tokens = new FakeTokenService
        {
            AccessToken = "expired",
            RefreshToken = "refresh",
            LoggedInOverride = false
        };
        var sut = CreateSut(new FakeMemberAuthApi(), tokens, (_, _) =>
            Task.FromResult(RefreshOutcome.Failed(RefreshFailureKind.Rejected)));

        Assert.False(await sut.RestoreSessionAsync());
        Assert.Null(tokens.AccessToken);
        Assert.Null(tokens.RefreshToken);
        Assert.Equal(1, tokens.ClearAllCount);
    }
}
