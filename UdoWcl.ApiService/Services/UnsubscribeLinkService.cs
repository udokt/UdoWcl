using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace UdoWcl.ApiService.Services;

/// <summary>
/// Builds and validates the signed, non-expiring unsubscribe links embedded in marketing email.
/// <para>
/// The token is <c>{memberId}.{hmac}</c>: it carries no PII and can only revoke consent for the
/// member it was minted for. It is HMAC-signed with <c>Unsubscribe:SigningKey</c> (falling back to
/// <c>Jwt:Key</c>), so links survive restarts/redeploys. Rotating that key invalidates links in
/// already-sent emails — set a dedicated <c>Unsubscribe:SigningKey</c> before rotating the JWT key.
/// </para>
/// </summary>
public interface IUnsubscribeLinkService
{
    /// <summary>
    /// Absolute one-click unsubscribe URL for marketing email, or <c>null</c> when
    /// <c>ApiBaseUrl</c> is not configured.
    /// </summary>
    string? BuildEmailUnsubscribeUrl(int memberId);

    /// <summary>Validates a token from an unsubscribe link and returns the member it was minted for.</summary>
    bool TryValidateEmailToken(string? token, out int memberId);
}

public sealed class UnsubscribeLinkService : IUnsubscribeLinkService
{
    public const string RoutePath = "api/public/unsubscribe";
    private const int SignatureBytes = 16;

    private readonly byte[]? _key;
    private readonly string? _baseUrl;

    public UnsubscribeLinkService(IConfiguration configuration)
    {
        var raw = configuration["Unsubscribe:SigningKey"];
        if (string.IsNullOrWhiteSpace(raw))
            raw = configuration["Jwt:Key"];

        // Derive a purpose-specific key so the unsubscribe signature can never be confused with,
        // or used to forge, a JWT signed with the same secret.
        if (!string.IsNullOrWhiteSpace(raw))
            _key = HMACSHA256.HashData(Encoding.UTF8.GetBytes(raw), "udowcl:unsubscribe-key:v1"u8);

        var baseUrl = configuration["ApiBaseUrl"];
        _baseUrl = string.IsNullOrWhiteSpace(baseUrl) ? null : baseUrl.TrimEnd('/');
    }

    public string? BuildEmailUnsubscribeUrl(int memberId)
    {
        if (_baseUrl is null || _key is null)
            return null;

        var token = $"{memberId.ToString(CultureInfo.InvariantCulture)}.{Base64Url.EncodeToString(Sign(memberId))}";
        return $"{_baseUrl}/{RoutePath}?t={Uri.EscapeDataString(token)}";
    }

    public bool TryValidateEmailToken(string? token, out int memberId)
    {
        memberId = 0;
        if (_key is null || string.IsNullOrWhiteSpace(token) || token.Length > 64)
            return false;

        var dot = token.IndexOf('.');
        if (dot <= 0 || dot == token.Length - 1)
            return false;

        if (!int.TryParse(token.AsSpan(0, dot), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
            return false;

        byte[] provided;
        try
        {
            provided = Base64Url.DecodeFromChars(token.AsSpan(dot + 1));
        }
        catch (FormatException)
        {
            return false;
        }

        if (!CryptographicOperations.FixedTimeEquals(provided, Sign(id)))
            return false;

        memberId = id;
        return true;
    }

    private byte[] Sign(int memberId)
    {
        var payload = Encoding.UTF8.GetBytes($"unsubscribe:email:v1:{memberId.ToString(CultureInfo.InvariantCulture)}");
        return HMACSHA256.HashData(_key!, payload)[..SignatureBytes];
    }
}
