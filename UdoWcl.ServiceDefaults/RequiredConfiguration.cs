using Microsoft.Extensions.Configuration;

namespace UdoWcl.ServiceDefaults;

/// <summary>
/// Startup checks for settings that differ per server (production IIS, Ubuntu standby) and
/// therefore come from environment variables, never from the published appsettings files.
/// Each check records a problem instead of throwing, so a single startup failure lists
/// everything that is missing or invalid.
/// </summary>
public sealed class RequiredConfiguration(IConfiguration configuration)
{
    private readonly List<string> _problems = [];

    public IReadOnlyList<string> Problems => _problems;

    /// <summary>Required non-empty value.</summary>
    public string? Value(string key)
    {
        var value = configuration[key];
        if (string.IsNullOrWhiteSpace(value))
        {
            AddProblem(key, "is missing");
            return null;
        }
        return value.Trim();
    }

    /// <summary>
    /// Required absolute http(s) URL, normalised to end with '/' so it is safe as an
    /// <see cref="HttpClient.BaseAddress"/> with relative request paths.
    /// </summary>
    public Uri? BaseUrl(string key)
    {
        var value = Value(key);
        if (value is null)
            return null;

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            AddProblem(key, $"must be an absolute http(s) URL, but is '{value}'");
            return null;
        }

        return uri.AbsoluteUri.EndsWith('/') ? uri : new Uri(uri.AbsoluteUri + "/");
    }

    /// <summary>
    /// Required explicit switch: only "true" or "false" are accepted. A missing value is an
    /// error rather than "false", so a forgotten variable can never silently turn a feature off.
    /// </summary>
    public bool Flag(string key)
    {
        var value = configuration[key]?.Trim();
        if (string.Equals(value, "true", StringComparison.OrdinalIgnoreCase))
            return true;
        if (string.Equals(value, "false", StringComparison.OrdinalIgnoreCase))
            return false;

        AddProblem(key, string.IsNullOrEmpty(value)
            ? "is missing (must be 'true' or 'false')"
            : $"must be 'true' or 'false', but is '{value}'");
        return false;
    }

    public void AddProblem(string key, string problem) =>
        _problems.Add($"{key} (environment variable {key.Replace(":", "__")}) {problem}");

    /// <exception cref="InvalidOperationException">One or more checks failed.</exception>
    public void ThrowIfInvalid(string appName)
    {
        if (_problems.Count == 0)
            return;

        throw new InvalidOperationException(
            $"{appName} cannot start, required configuration is missing or invalid:{Environment.NewLine}  - "
            + string.Join($"{Environment.NewLine}  - ", _problems));
    }
}
