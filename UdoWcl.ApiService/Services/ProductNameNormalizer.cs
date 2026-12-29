using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace UdoWcl.ApiService.Services;

/// <summary>
/// Turns a printed product name into the key that identifies it within a company. Case, accents, spacing and
/// Greek/Latin lookalike capitals are ignored, because tills mix them freely.
/// Changing <see cref="Normalize"/> changes every stored hash, so existing names would be listed twice.
/// </summary>
public static partial class ProductNameNormalizer
{
    public const int MaxLength = 256;

    private const string GreekLookalikes = "ΑΒΕΖΗΙΚΜΝΟΡΤΥΧ";
    private const string LatinLookalikes = "ABEZHIKMNOPTYX";

    /// <summary>The name to display: control characters and broken Unicode removed, whitespace collapsed, truncated.</summary>
    public static string Clean(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;

        var text = Whitespace().Replace(raw, " ").Trim();
        var clean = new StringBuilder(Math.Min(text.Length, MaxLength));
        foreach (var rune in text.EnumerateRunes())
        {
            // EnumerateRunes replaces lone surrogates, which PostgreSQL cannot store, with U+FFFD.
            if (Rune.IsControl(rune) || rune == Rune.ReplacementChar) continue;
            if (clean.Length + rune.Utf16SequenceLength > MaxLength) break;
            clean.Append(rune);
        }
        return clean.ToString().Trim();
    }

    /// <summary>The comparison form of a name. Empty when the name has no usable text.</summary>
    public static string Normalize(string? raw)
    {
        var decomposed = Clean(raw).Normalize(NormalizationForm.FormD);
        var result = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            var upper = char.ToUpperInvariant(c);
            var lookalike = GreekLookalikes.IndexOf(upper);
            result.Append(lookalike >= 0 ? LatinLookalikes[lookalike] : upper);
        }
        var normalized = Whitespace().Replace(result.ToString().Normalize(NormalizationForm.FormC), " ").Trim();
        return normalized.Length <= MaxLength ? normalized : normalized[..MaxLength];
    }

    public static string Hash(string normalized) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)));

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
