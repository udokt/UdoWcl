using System.Text.Json;
using UdoWcl.MobileApp.Helpers;

namespace UdoWcl.MobileApp.Services;

public class TokenService : ITokenService
{
    private const string TokenKey        = "udowcl_auth_token";
    private const string MemberInfoKey   = "udowcl_member_info";
    private const string RefreshTokenKey = "udowcl_refresh_token";

    // Captured access/refresh token pair for a member logout that failed to reach the
    // server (offline, timeout, 5xx). Kept in SecureStorage (sensitive) separately from
    // the live session keys above so PendingLogoutRetryService can complete the
    // server-side revocation later without needing the user to still be "logged in"
    // locally (ClearAllAsync already ran on the local session by the time this is read).
    private const string PendingLogoutAccessTokenKey  = "udowcl_pending_logout_access_token";
    private const string PendingLogoutRefreshTokenKey = "udowcl_pending_logout_refresh_token";

    // Reward catalog / home snapshot are not sensitive — stored as plain JSON files
    // instead of Keychain/KeyStore to avoid I/O overhead on every Home load.
    private static readonly string RewardCacheFile =
        Path.Combine(FileSystem.AppDataDirectory, "udowcl_reward_cache.json");
    private static readonly string HomeScreenCacheFile =
        Path.Combine(FileSystem.AppDataDirectory, "udowcl_home_screen_cache.json");

    // Preferences key used as a "this install has been initialised" sentinel.
    // Preferences (NSUserDefaults on iOS) are wiped on uninstall, unlike the
    // Keychain that SecureStorage uses — so a missing flag means fresh install.
    private const string InstallFlagKey  = "udowcl_installed";

    /// <summary>
    /// Must be called once at startup before any session-restore logic.
    /// Detects a re-install on iOS (Keychain survives uninstall) and clears
    /// stale credentials so the user is prompted to log in again.
    /// </summary>
    public async Task EnsureFreshInstallAsync()
    {
        if (Preferences.ContainsKey(InstallFlagKey))
            return; // normal launch — nothing to do

        // First launch after (re)install: clear any leftover Keychain data
        await ClearAllAsync();
        Preferences.Set(InstallFlagKey, true);
    }

    public async Task SetTokenAsync(string token) =>
        await SecureStorage.SetAsync(TokenKey, token);

    public async Task SetRefreshTokenAsync(string refresh) =>
        await SecureStorage.SetAsync(RefreshTokenKey, refresh);

    public async Task<string?> GetTokenAsync() =>
        await SecureStorage.GetAsync(TokenKey);

    public async Task<string?> GetRefreshTokenAsync() =>
        await SecureStorage.GetAsync(RefreshTokenKey);

    public void RemoveToken() =>
        SecureStorage.Remove(TokenKey);

    public async Task SetMemberInfoAsync(MemberInfo info) =>
        await SecureStorage.SetAsync(MemberInfoKey, JsonSerializer.Serialize(info, AppJsonContext.Default.MemberInfo));

    public async Task<MemberInfo?> GetMemberInfoAsync()
    {
        var json = await SecureStorage.GetAsync(MemberInfoKey);
        return string.IsNullOrEmpty(json) ? null : JsonSerializer.Deserialize(json, AppJsonContext.Default.MemberInfo);
    }

    public void RemoveMemberInfo() =>
        SecureStorage.Remove(MemberInfoKey);

    public async Task SetRewardCacheAsync(List<RewardTypeCache> rewards)
    {
        var json = JsonSerializer.Serialize(rewards, AppJsonContext.Default.ListRewardTypeCache);
        await File.WriteAllTextAsync(RewardCacheFile, json);
    }

    public async Task<List<RewardTypeCache>> GetRewardCacheAsync()
    {
        if (!File.Exists(RewardCacheFile))
            return [];
        try
        {
            var json = await File.ReadAllTextAsync(RewardCacheFile);
            return string.IsNullOrEmpty(json)
                ? []
                : JsonSerializer.Deserialize(json, AppJsonContext.Default.ListRewardTypeCache) ?? [];
        }
        catch
        {
            // Corrupted cache — delete and return empty so the caller re-fetches.
            RemoveRewardCache();
            return [];
        }
    }

    public void RemoveRewardCache()
    {
        if (File.Exists(RewardCacheFile))
            File.Delete(RewardCacheFile);
    }

    public async Task SetHomeScreenCacheAsync(HomeScreenCache cache)
    {
        var json = JsonSerializer.Serialize(cache, AppJsonContext.Default.HomeScreenCache);
        await File.WriteAllTextAsync(HomeScreenCacheFile, json);
    }

    public async Task<HomeScreenCache?> GetHomeScreenCacheAsync()
    {
        if (!File.Exists(HomeScreenCacheFile))
            return null;
        try
        {
            var json = await File.ReadAllTextAsync(HomeScreenCacheFile);
            return string.IsNullOrEmpty(json)
                ? null
                : JsonSerializer.Deserialize(json, AppJsonContext.Default.HomeScreenCache);
        }
        catch
        {
            RemoveHomeScreenCache();
            return null;
        }
    }

    public void RemoveHomeScreenCache()
    {
        if (File.Exists(HomeScreenCacheFile))
            File.Delete(HomeScreenCacheFile);
    }

    public async Task<bool> IsLoggedInAsync()
    {
        var token = await GetTokenAsync();
        return !string.IsNullOrEmpty(token) && !JwtAccessToken.IsExpired(token);
    }

    public async Task ClearAllAsync()
    {
        RemoveToken();
        RemoveMemberInfo();
        RemoveRewardCache();
        RemoveHomeScreenCache();
        RemoveRefreshToken();
        await Task.CompletedTask;
    }

    public void RemoveRefreshToken() =>
        SecureStorage.Remove(RefreshTokenKey);

    /// <summary>
    /// Records the exact access/refresh token pair in use at logout time so a failed
    /// server-side logout call (offline/timeout/5xx) can be retried later — otherwise
    /// the refresh token would stay valid server-side indefinitely even though the
    /// user believes they logged out.
    /// </summary>
    public async Task SetPendingLogoutAsync(string accessToken, string? refreshToken)
    {
        await SecureStorage.SetAsync(PendingLogoutAccessTokenKey, accessToken);
        if (!string.IsNullOrEmpty(refreshToken))
            await SecureStorage.SetAsync(PendingLogoutRefreshTokenKey, refreshToken);
    }

    public async Task<(string AccessToken, string? RefreshToken)?> GetPendingLogoutAsync()
    {
        var accessToken = await SecureStorage.GetAsync(PendingLogoutAccessTokenKey);
        if (string.IsNullOrEmpty(accessToken))
            return null;
        var refreshToken = await SecureStorage.GetAsync(PendingLogoutRefreshTokenKey);
        return (accessToken, refreshToken);
    }

    public void ClearPendingLogout()
    {
        SecureStorage.Remove(PendingLogoutAccessTokenKey);
        SecureStorage.Remove(PendingLogoutRefreshTokenKey);
    }
}

public record RewardTypeCache(
    int Id,
    string Name,
    string? ShortDescription,
    int PointsCost,
    string? ImageUrl,
    string? BadgeLabel,
    string RewardKind,
    int? MemberCategoryId,
    bool IsActive,
    string? MemberCategoryName = null,   // optional; null-safe with old cached JSON
    string? ThumbnailUrl = null,         // optional; null-safe with old cached JSON
    // The four fields below are optional/null-safe with old cached JSON (added for MOB-015):
    // a cache snapshot written before this field existed simply deserializes as null,
    // and the reward is treated as having no known restriction/terms until refreshed.
    string? Description = null,
    string? TermsAndConditions = null,
    DateTime? ValidFrom = null,
    DateTime? ValidTo = null
);

/// <summary>
/// Composed Home tab snapshot so the first paint can show engagement surfaces
/// (promos, activity, progress) without waiting on the network.
/// </summary>
// RecentActivity (transaction IDs/values/timestamps/Notes) is intentionally NOT part of this
// persisted snapshot — it is member-linked financial/loyalty history and must not be written
// to an unprotected plaintext disk cache. It is re-fetched from the API on each Home load.
public record HomeScreenCache(
    string? MemberTierName,
    string? NextRewardName,
    int PointsToNextReward,
    double NextRewardProgress,
    List<RewardTypeCache> ActiveRewards,
    List<PromoCacheItem> Promotions,
    DateTime CachedAtUtc
);

public record PromoCacheItem(
    int Id,
    string Title,
    string Subtitle,
    string? BadgeLabel = null,
    string ActionType = "None",
    int? ActionRewardTypeId = null,
    string? ActionRewardTypeName = null,
    string? ActionRewardKind = null,
    int? ActionRewardPointsCost = null,
    string? ActionRewardThumbnailUrl = null,
    string? ActionUrl = null,
    string? ImageUrl = null,
    string? ThumbnailUrl = null
);
