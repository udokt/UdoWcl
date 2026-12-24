using UdoWcl.ServiceDefaults;

namespace UdoWcl.Tests;

public class SmsTextHelperTests
{
    [Fact]
    public void ToGsm7Safe_UppercasesGreekBody_ButLowercasesLinkSchemeAndHost()
    {
        var input = "δες περισσότερα: HTTPS://EXAMPLE.GR";

        var result = SmsTextHelper.ToGsm7Safe(input);

        // Body is uppercased (as desired), but the link must not go out uppercased.
        Assert.Contains("https://example.gr", result, StringComparison.Ordinal);
        Assert.DoesNotContain("HTTPS://EXAMPLE.GR", result, StringComparison.Ordinal);
    }

    [Fact]
    public void ToGsm7Safe_LowercaseLink_StaysLowercase()
    {
        var input = "ΔΕΣ: https://example.gr";

        var result = SmsTextHelper.ToGsm7Safe(input);

        Assert.Contains("https://example.gr", result, StringComparison.Ordinal);
    }

    [Fact]
    public void ToGsm7Safe_PreservesCaseSensitivePath()
    {
        // Host is normalised to lowercase, but the path (e.g. a case-sensitive token) is preserved.
        var input = "μπες εδω: HTTPS://EXAMPLE.GR/join/AbC123Xyz";

        var result = SmsTextHelper.ToGsm7Safe(input);

        Assert.Contains("https://example.gr/join/AbC123Xyz", result, StringComparison.Ordinal);
    }

    [Fact]
    public void ToGsm7Safe_IsIdempotent_ForAlreadyConvertedContent()
    {
        var input = "δες: https://example.gr/join/AbC123Xyz";

        var once = SmsTextHelper.ToGsm7Safe(input);
        var twice = SmsTextHelper.ToGsm7Safe(once);

        Assert.Equal(once, twice);
    }
}
