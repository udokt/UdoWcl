using System.Text;
using UdoWcl.MobileApp.Helpers;

namespace UdoWcl.Tests;

public class JwtAccessTokenTests
{
    private static readonly DateTimeOffset Now = new(2026, 4, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void IsExpired_ReturnsFalse_WhenExpIsBeyondClockSkew()
    {
        var token = JwtWithExp(Now.AddSeconds(JwtAccessToken.ClockSkewSeconds + 30));

        Assert.False(JwtAccessToken.IsExpired(token, Now));
    }

    [Fact]
    public void IsExpired_ReturnsTrue_WhenExpIsInsideClockSkew()
    {
        var token = JwtWithExp(Now.AddSeconds(JwtAccessToken.ClockSkewSeconds - 1));

        Assert.True(JwtAccessToken.IsExpired(token, Now));
    }

    [Fact]
    public void IsExpired_ReturnsTrue_WhenExpIsInThePast()
    {
        var token = JwtWithExp(Now.AddMinutes(-5));

        Assert.True(JwtAccessToken.IsExpired(token, Now));
    }

    [Fact]
    public void IsExpired_ReturnsTrue_WhenExpClaimMissing()
    {
        var token = JwtWithPayload("{}");

        Assert.True(JwtAccessToken.IsExpired(token, Now));
    }

    [Fact]
    public void IsExpired_ReturnsTrue_WhenTokenHasWrongNumberOfParts()
    {
        Assert.True(JwtAccessToken.IsExpired("not-a-jwt", Now));
        Assert.True(JwtAccessToken.IsExpired("only.two", Now));
    }

    [Fact]
    public void IsExpired_ReturnsTrue_WhenPayloadIsNotBase64()
    {
        Assert.True(JwtAccessToken.IsExpired("a.!!!notbase64!!!.c", Now));
    }

    [Fact]
    public void IsExpired_AcceptsUnpaddedBase64UrlPayload()
    {
        var token = JwtWithExp(Now.AddMinutes(10));
        var parts = token.Split('.');
        Assert.DoesNotContain('=', parts[1]);

        Assert.False(JwtAccessToken.IsExpired(token, Now));
    }

    private static string JwtWithExp(DateTimeOffset exp) =>
        JwtWithPayload($"{{\"exp\":{exp.ToUnixTimeSeconds()}}}");

    private static string JwtWithPayload(string json)
    {
        var header = Base64Url("{\"alg\":\"none\"}");
        var payload = Base64Url(json);
        return $"{header}.{payload}.sig";
    }

    private static string Base64Url(string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
