using UdoWcl.MobileApp.Services;

namespace UdoWcl.Tests.Fakes;

public class FakeTokenService : ITokenService
{
    private readonly object _gate = new();

    public string? AccessToken { get; set; }
    public string? RefreshToken { get; set; }
    public MemberInfo? MemberInfo { get; set; }
    public (string AccessToken, string? RefreshToken)? PendingLogout { get; set; }
    public bool? LoggedInOverride { get; set; }
    public int ClearAllCount { get; private set; }

    public Task SetTokenAsync(string token)
    {
        lock (_gate) AccessToken = token;
        return Task.CompletedTask;
    }

    public Task SetRefreshTokenAsync(string refresh)
    {
        lock (_gate) RefreshToken = refresh;
        return Task.CompletedTask;
    }

    public Task<string?> GetTokenAsync()
    {
        lock (_gate) return Task.FromResult(AccessToken);
    }

    public Task<string?> GetRefreshTokenAsync()
    {
        lock (_gate) return Task.FromResult(RefreshToken);
    }

    public Task SetMemberInfoAsync(MemberInfo info)
    {
        lock (_gate) MemberInfo = info;
        return Task.CompletedTask;
    }

    public Task<MemberInfo?> GetMemberInfoAsync()
    {
        lock (_gate) return Task.FromResult(MemberInfo);
    }

    public Task<bool> IsLoggedInAsync()
    {
        lock (_gate)
        {
            if (LoggedInOverride is { } overrideValue)
                return Task.FromResult(overrideValue);
            return Task.FromResult(!string.IsNullOrEmpty(AccessToken));
        }
    }

    public Task ClearAllAsync()
    {
        lock (_gate)
        {
            AccessToken = null;
            RefreshToken = null;
            MemberInfo = null;
            ClearAllCount++;
        }
        return Task.CompletedTask;
    }

    public Task SetPendingLogoutAsync(string accessToken, string? refreshToken)
    {
        lock (_gate) PendingLogout = (accessToken, refreshToken);
        return Task.CompletedTask;
    }

    public Task<(string AccessToken, string? RefreshToken)?> GetPendingLogoutAsync()
    {
        lock (_gate) return Task.FromResult(PendingLogout);
    }

    public void ClearPendingLogout()
    {
        lock (_gate) PendingLogout = null;
    }
}
