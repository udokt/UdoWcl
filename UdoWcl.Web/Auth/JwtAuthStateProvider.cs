using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.JSInterop;
using UdoWcl.Web.Services;

namespace UdoWcl.Web.Auth;

public class JwtAuthStateProvider(IJSRuntime js, UdoWclApiClient apiClient)
    : AuthenticationStateProvider
{
    private static readonly AuthenticationState _anonymous =
        new(new ClaimsPrincipal(new ClaimsIdentity()));

    public override async Task<AuthenticationState> GetAuthenticationStateAsync()
    {
        string? token;
        try
        {
            token = await js.InvokeAsync<string?>("udowclAuth.getToken");
        }
        catch
        {
            return _anonymous;
        }

        if (string.IsNullOrWhiteSpace(token))
            return _anonymous;

        var claims = ParseClaims(token);
        if (claims is null)
        {
            // Access token expired — attempt a silent refresh via the stored refresh token
            // before giving up, so a stale access token doesn't force a full re-login while
            // the (much longer-lived) refresh token is still valid.
            var refreshed = await GetTokenAsync();
            if (refreshed is null)
                return _anonymous;

            claims = ParseClaims(refreshed);
            if (claims is null)
                return _anonymous;

            token = refreshed;
        }

        apiClient.SetToken(token);
        var user = new ClaimsPrincipal(new ClaimsIdentity(claims, "jwt"));
        return new AuthenticationState(user);
    }

    /// <summary>
    /// Returns the raw JWT from localStorage, or null if absent/expired.
    /// Use this to set the token on a page-level ApiClient instance.
    /// </summary>
    public async Task<string?> GetTokenAsync()
    {
        try
        {
            var token = await js.InvokeAsync<string?>("udowclAuth.getToken");
            if (string.IsNullOrWhiteSpace(token)) return null;
            var claims = ParseClaims(token);
            if (claims is not null) return token;

            // Access token expired — try to refresh if a refresh token exists
            var refresh = await js.InvokeAsync<string?>("udowclAuth.getRefreshToken");
            if (string.IsNullOrWhiteSpace(refresh)) return null;

            // Determine user type from expired token if possible
            var handler = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler();
            var jwt = handler.ReadJwtToken(token);
            var userType = jwt.Claims.FirstOrDefault(c => c.Type == "userType")?.Value;

            HttpResponseMessage resp;
            if (userType == "Member")
            {
                resp = await apiClient.RefreshMemberAsync(new { RefreshToken = refresh });
            }
            else
            {
                resp = await apiClient.RefreshOperatorAsync(new { RefreshToken = refresh });
            }

            if (!resp.IsSuccessStatusCode) return null;

            // We expect the API to return the DTO inside Data; read raw JSON and extract token/refreshToken fields.
            var json = await resp.Content.ReadAsStringAsync();
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                var root = doc.RootElement;
                var data = root.GetProperty("data");
                var newToken = data.GetProperty("token").GetString();
                var newRefresh = data.TryGetProperty("refreshToken", out var rt) ? rt.GetString() : null;
                if (string.IsNullOrWhiteSpace(newToken)) return null;
                await js.InvokeVoidAsync("udowclAuth.setTokens", newToken, newRefresh);
                apiClient.SetToken(newToken);
                return newToken;
            }
            catch
            {
                return null;
            }
        }
        catch { return null; }
    }

    public async Task MarkLoggedInAsync(string token, string? refreshToken = null)
    {
        await js.InvokeVoidAsync("udowclAuth.setTokens", token, refreshToken);
        apiClient.SetToken(token);
        var claims = ParseClaims(token) ?? [];
        var user = new ClaimsPrincipal(new ClaimsIdentity(claims, "jwt"));
        NotifyAuthenticationStateChanged(Task.FromResult(new AuthenticationState(user)));
    }

    public async Task MarkLoggedOutAsync()
    {
        try { await apiClient.OperatorLogoutAsync(); } catch { }
        await js.InvokeVoidAsync("udowclAuth.removeTokens");
        apiClient.SetToken(null);
        NotifyAuthenticationStateChanged(Task.FromResult(_anonymous));
    }

    private static IEnumerable<Claim>? ParseClaims(string token)
    {
        try
        {
            var handler = new JwtSecurityTokenHandler();
            var jwt = handler.ReadJwtToken(token);

            if (jwt.ValidTo < DateTime.UtcNow)
                return null;

            // Map short JWT claim names to the long-form types that ClaimsPrincipal.IsInRole expects
            return jwt.Claims.Select(c => c.Type switch
            {
                "role"  => new Claim(ClaimTypes.Role, c.Value),
                "email" => new Claim(ClaimTypes.Email, c.Value),
                "name"  => new Claim(ClaimTypes.Name, c.Value),
                _       => c
            });
        }
        catch
        {
            return null;
        }
    }
}
