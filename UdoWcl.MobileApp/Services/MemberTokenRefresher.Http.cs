using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace UdoWcl.MobileApp.Services;

public partial class MemberTokenRefresher
{
    public MemberTokenRefresher(IHttpClientFactory httpClientFactory, ITokenService tokenService, ILogger<MemberTokenRefresher> log)
        : this(tokenService, (refreshToken, cancellationToken) =>
            RefreshCoreAsync(httpClientFactory, log, refreshToken, cancellationToken))
    {
    }

    private static async Task<RefreshOutcome> RefreshCoreAsync(
        IHttpClientFactory httpClientFactory,
        ILogger<MemberTokenRefresher> log,
        string refreshToken,
        CancellationToken cancellationToken)
    {
        try
        {
            var client = httpClientFactory.CreateClient("AuthRefresh");
            // JsonContent.Create with the source-generated JsonTypeInfo keeps this call
            // trim-safe (no reflection-based PostAsJsonAsync<T> overload, no anonymous type).
            using var content = JsonContent.Create(
                new RefreshTokenRequest(refreshToken), AppJsonContext.Default.RefreshTokenRequest);
            using var resp = await client.PostAsync("api/auth/member/refresh", content, cancellationToken);

            if (!resp.IsSuccessStatusCode)
            {
                var kind = ClassifyHttpStatus(resp.StatusCode);
                log.LogInformation(
                    kind == RefreshFailureKind.Rejected
                        ? "Member refresh rejected with status {StatusCode}"
                        : "Member refresh unavailable with status {StatusCode}",
                    (int)resp.StatusCode);
                return RefreshOutcome.Failed(kind);
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(cancellationToken);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            if (!TryGetPropertyIgnoreCase(doc.RootElement, "data", out var dataEl))
                return RefreshOutcome.Failed(RefreshFailureKind.Transient);

            var parsed = dataEl.Deserialize(AppJsonContext.Default.MemberAuthResult);
            if (parsed is null || string.IsNullOrWhiteSpace(parsed.Token))
                return RefreshOutcome.Failed(RefreshFailureKind.Transient);

            return RefreshOutcome.Succeeded(parsed);
        }
        catch (Exception ex) when (cancellationToken.IsCancellationRequested && ex is OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Timeout, DNS, connection reset: the server never rejected the refresh token.
            log.LogWarning(ex, "Direct member refresh call failed.");
            return RefreshOutcome.Failed(RefreshFailureKind.Transient);
        }
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement element, string name, out JsonElement value)
    {
        foreach (var prop in element.EnumerateObject())
        {
            if (prop.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }

        value = default;
        return false;
    }
}

/// <summary>Request body for POST api/auth/member/refresh. Named (not anonymous) so it
/// can be registered in <see cref="AppJsonContext"/> for trim-safe serialization.</summary>
public record RefreshTokenRequest(string RefreshToken);
