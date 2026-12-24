using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace UdoWcl.ServiceDefaults;

/// <summary>
/// Converts arbitrary text to GSM-7 safe form so every SMS uses
/// the 160-char/153-per-segment budget instead of UCS-2 (70/67).
///
/// Pipeline:
///   1. ToUpper (el-GR) — eliminates lowercase Greek
///   2. NFD + strip combining marks — removes diacritics (ά→Α, έ→Ε …)
///   3. Map non-GSM-7 uppercase Greek to visual/phonetic Latin equivalents
///      GSM-7 Greek kept as-is: Γ Δ Θ Λ Ξ Π Σ Φ Ψ Ω
/// </summary>
public static class SmsTextHelper
{
    // Non-GSM-7 uppercase Greek → Latin equivalents (visual / phonetic).
    // The 10 GSM-7 Greek letters (Γ Δ Θ Λ Ξ Π Σ Φ Ψ Ω) are intentionally absent.
    private static readonly Dictionary<char, string> GreekToLatin = new()
    {
        { 'Α', "A" }, { 'Β', "B" }, { 'Ε', "E" }, { 'Ζ', "Z" },
        { 'Η', "H" }, { 'Ι', "I" }, { 'Κ', "K" }, { 'Μ', "M" },
        { 'Ν', "N" }, { 'Ο', "O" }, { 'Ρ', "P" }, { 'Τ', "T" },
        { 'Υ', "Y" }, { 'Χ', "X" },
    };

    // GSM-7 basic + extended charset. Anything outside forces UCS-2.
    private static readonly HashSet<char> Gsm7Chars = new(
        "@£$¥èéùìòÇ\nØø\rÅåΔ_ΦΓΛΩΠΨΣΘΞÆæßÉ !\"#¤%&'()*+,-./0123456789:;<=>?" +
        "¡ABCDEFGHIJKLMNOPQRSTUVWXYZÄÖÑÜ§¿abcdefghijklmnopqrstuvwxyzäöñüà" +
        "^{}\\[~]|€");

    // Matches http:// and https:// URLs — preserved as-is so Android SMS apps can auto-link them.
    private static readonly Regex UrlPattern =
        new(@"https?://\S+", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Splits a matched URL into scheme://host and the remainder (path/query/fragment).
    // Scheme and host are case-insensitive per RFC 3986 and are normalised to lowercase;
    // the remainder is left untouched because paths/tokens (e.g. profile-link tokens) can be
    // case-sensitive.
    private static readonly Regex UrlSchemeHostPattern =
        new(@"^(?<schemehost>https?://[^/?#\s]+)(?<rest>.*)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Converts text to GSM-7 safe form, leaving any URLs untouched.</summary>
    public static string ToGsm7Safe(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;

        // Extract URLs and replace them with placeholders so they survive the conversion.
        // The scheme+host is forced to lowercase so a link can never go out uppercased
        // (which breaks it on many hosts and looks wrong), regardless of how the campaign
        // content was authored or stored. Path/query casing is preserved.
        var urls = new List<string>();
        text = UrlPattern.Replace(text, m =>
        {
            urls.Add(NormalizeUrlCase(m.Value));
            return $"\x00URL{urls.Count - 1}\x00";
        });

        // Step 1: uppercase
        text = text.ToUpper(CultureInfo.GetCultureInfo("el-GR"));

        // Step 2: NFD decompose → strip combining diacritics (Ά→Α, Έ→Ε …)
        text = string.Concat(
            text.Normalize(NormalizationForm.FormD)
                .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark));

        // Step 3: map non-GSM-7 Greek uppercase to Latin
        text = string.Concat(text.Select(c => GreekToLatin.TryGetValue(c, out var lat) ? lat : c.ToString()));

        // Restore original URLs
        for (int i = 0; i < urls.Count; i++)
            text = text.Replace($"\x00URL{i}\x00", urls[i]);

        return text;
    }

    /// <summary>Returns true when every character in <paramref name="text"/> is GSM-7 encodable.</summary>
    public static bool IsGsm7(string? text) =>
        text == null || text.All(c => Gsm7Chars.Contains(c));

    /// <summary>
    /// Lowercases the scheme and host of a URL (case-insensitive per RFC 3986) while leaving
    /// any path/query/fragment untouched (those can be case-sensitive, e.g. auth tokens).
    /// </summary>
    private static string NormalizeUrlCase(string url)
    {
        var m = UrlSchemeHostPattern.Match(url);
        if (!m.Success) return url;
        return m.Groups["schemehost"].Value.ToLowerInvariant() + m.Groups["rest"].Value;
    }
}
