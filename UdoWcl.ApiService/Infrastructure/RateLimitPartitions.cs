using System.Net;
using System.Net.Sockets;

namespace UdoWcl.ApiService.Infrastructure;

/// <summary>Partition keys for the ASP.NET Core rate limiter.</summary>
public static class RateLimitPartitions
{
    /// <summary>
    /// Client key for per-IP limits. IPv4 (and IPv4-mapped IPv6) use the full address; native
    /// IPv6 uses the /64 network, because a single device can rotate through its whole /64 and
    /// would otherwise get a fresh bucket per address. Production is IIS in-process with no proxy
    /// in front, so <c>RemoteIpAddress</c> is the real client address.
    /// </summary>
    public static string ClientKey(HttpContext httpContext)
    {
        var ip = httpContext.Connection.RemoteIpAddress;
        if (ip is null) return "unknown";
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (ip.AddressFamily != AddressFamily.InterNetworkV6) return ip.ToString();

        var bytes = ip.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return new IPAddress(bytes) + "/64";
    }
}
