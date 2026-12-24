namespace UdoWcl.MobileApp.Services;

/// <summary>
/// Process-wide, in-memory cache of the latest reward catalog.
/// <para>
/// Pages and view models are transient (required by Shell on Android, where
/// fragments are destroyed and recreated), so the catalog cannot live on the
/// view model itself. Keeping it here lets a freshly created
/// <c>HomeViewModel</c> - for HomePage or RewardsPage - paint instantly from
/// memory instead of showing an empty screen while the network call runs.
/// </para>
/// Holds plain data only: no page, view, or view model references, so it is
/// safe to keep alive for the whole app lifetime.
/// </summary>
public sealed class RewardCatalogStore
{
    private readonly Lock _gate = new();
    private List<RewardTypeResult> _catalog = [];

    /// <summary>Latest full catalog. Never null; empty when nothing is loaded yet.</summary>
    public List<RewardTypeResult> Catalog
    {
        get { lock (_gate) return _catalog; }
        set { lock (_gate) _catalog = value ?? []; }
    }

    /// <summary>UTC timestamp of the last successful network refresh, if any.</summary>
    public DateTimeOffset? LastRefreshedUtc { get; set; }

    /// <summary>True when a non-empty catalog was refreshed from the network within <paramref name="maxAge"/>.</summary>
    public bool IsFresh(TimeSpan maxAge) =>
        Catalog.Count > 0
        && LastRefreshedUtc is { } stamp
        && DateTimeOffset.UtcNow - stamp < maxAge;

    /// <summary>Drops the cached catalog (sign-out, company switch).</summary>
    public void Clear()
    {
        lock (_gate) _catalog = [];
        LastRefreshedUtc = null;
    }
}
