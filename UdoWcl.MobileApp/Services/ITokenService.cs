namespace UdoWcl.MobileApp.Services;

/// <summary>
/// Session token storage used by login, refresh, and logout.
/// </summary>
public interface ITokenService
{
    Task SetTokenAsync(string token);
    Task SetRefreshTokenAsync(string refresh);
    Task<string?> GetTokenAsync();
    Task<string?> GetRefreshTokenAsync();
    Task SetMemberInfoAsync(MemberInfo info);
    Task<MemberInfo?> GetMemberInfoAsync();
    Task<bool> IsLoggedInAsync();
    Task ClearAllAsync();
    Task SetPendingLogoutAsync(string accessToken, string? refreshToken);
    Task<(string AccessToken, string? RefreshToken)?> GetPendingLogoutAsync();
    void ClearPendingLogout();
}
