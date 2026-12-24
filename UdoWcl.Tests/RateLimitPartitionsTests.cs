using System.Net;
using Microsoft.AspNetCore.Http;
using UdoWcl.ApiService.Infrastructure;

namespace UdoWcl.Tests;

public class RateLimitPartitionsTests
{
    private static string KeyFor(string? ip)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = ip is null ? null : IPAddress.Parse(ip);
        return RateLimitPartitions.ClientKey(context);
    }

    [Fact]
    public void IPv4_UsesFullAddress() =>
        Assert.Equal("203.0.113.7", KeyFor("203.0.113.7"));

    [Fact]
    public void IPv4MappedIPv6_IsTreatedAsIPv4() =>
        Assert.Equal("203.0.113.7", KeyFor("::ffff:203.0.113.7"));

    [Fact]
    public void IPv6_AddressesInSameSlash64_ShareOneKey()
    {
        Assert.Equal(KeyFor("2001:db8:1:2::1"), KeyFor("2001:db8:1:2:aaaa:bbbb:cccc:dddd"));
        Assert.NotEqual(KeyFor("2001:db8:1:2::1"), KeyFor("2001:db8:1:3::1"));
    }

    [Fact]
    public void MissingAddress_UsesUnknownKey() =>
        Assert.Equal("unknown", KeyFor(null));
}
