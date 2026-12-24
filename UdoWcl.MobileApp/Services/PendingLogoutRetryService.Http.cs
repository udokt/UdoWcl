using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging;

namespace UdoWcl.MobileApp.Services;

public partial class PendingLogoutRetryService
{
    public PendingLogoutRetryService(
        IHttpClientFactory httpClientFactory,
        ITokenService tokenService,
        MemberTokenRefresher refresher,
        ILogger<PendingLogoutRetryService> log)
        : this(tokenService, refresher, log, (accessToken, refreshToken, cancellationToken) =>
            CallLogoutAsync(httpClientFactory, accessToken, refreshToken, cancellationToken))
    {
    }

    private static async Task<LogoutAttempt> CallLogoutAsync(
        IHttpClientFactory httpClientFactory,
        string accessToken,
        string? refreshToken,
        CancellationToken cancellationToken)
    {
        try
        {
            var client = httpClientFactory.CreateClient("AuthRefresh");
            using var request = new HttpRequestMessage(HttpMethod.Post, "api/auth/member/logout");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            if (!string.IsNullOrEmpty(refreshToken))
            {
                request.Content = JsonContent.Create(
                    new MemberLogoutRequestBody(refreshToken),
                    AppJsonContext.Default.MemberLogoutRequestBody);
            }

            using var response = await client.SendAsync(request, cancellationToken);
            return new LogoutAttempt(
                response.IsSuccessStatusCode,
                response.StatusCode == HttpStatusCode.Unauthorized);
        }
        catch
        {
            return LogoutAttempt.Failed;
        }
    }
}
