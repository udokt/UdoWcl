using BruTile.Cache;
using Mapsui.Tiling;
using Mapsui.Tiling.Layers;

namespace UdoWcl.MobileApp.Services;

/// <summary>
/// Creates the OpenStreetMap base layer in a way that complies with the OSM tile usage policy
/// (https://operations.osmfoundation.org/policies/tiles/).
/// <para>
/// Mapsui's <c>OpenStreetMap.CreateTileLayer()</c> overload without arguments falls back to
/// <c>"user-agent-of-&lt;assembly&gt;"</c>, a generic string shared by every Mapsui app. OSM treats that as
/// misidentification and serves an "Access blocked" tile instead of map data. We therefore send a unique,
/// identifiable User-Agent and cache tiles on disk so the same tile is not downloaded repeatedly.
/// </para>
/// </summary>
public static class MapTileLayerFactory
{
    private const string ContactUrl = "https://udo.gr";
    private const string ProductName = "udo";

    private static readonly TimeSpan _tileCacheLifetime = TimeSpan.FromDays(14);
    private static readonly Lazy<string> _userAgent = new(BuildUserAgent);
    private static readonly Lazy<IPersistentCache<byte[]>?> _tileCache = new(CreateTileCache);

    /// <summary>Unique, identifiable User-Agent sent with every tile request.</summary>
    public static string UserAgent => _userAgent.Value;

    public static TileLayer CreateOpenStreetMapLayer()
    {
        OpenStreetMap.DefaultCache ??= _tileCache.Value;
        return OpenStreetMap.CreateTileLayer(UserAgent);
    }

    private static string BuildUserAgent()
    {
        var version = "unknown";
        var package = "gr.udo.app";
        var platform = "unknown";

        try
        {
            version = AppInfo.Current.VersionString;
            package = AppInfo.Current.PackageName;
            platform = $"{DeviceInfo.Current.Platform} {DeviceInfo.Current.VersionString}";
        }
        catch
        {
            // AppInfo/DeviceInfo are unavailable outside a running app host; the fallbacks above still
            // identify the application uniquely, which is what the tile usage policy requires.
        }

        return $"{ProductName}/{version} ({package}; {platform}; +{ContactUrl})";
    }

    private static IPersistentCache<byte[]>? CreateTileCache()
    {
        try
        {
            var directory = Path.Combine(FileSystem.CacheDirectory, "osm-tiles");
            return new FileCache(directory, "png", _tileCacheLifetime);
        }
        catch (Exception ex)
        {
            Sentry.SentrySdk.CaptureException(ex);
            return null;
        }
    }
}
