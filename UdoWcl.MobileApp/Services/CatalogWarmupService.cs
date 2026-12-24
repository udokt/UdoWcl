using Microsoft.Extensions.DependencyInjection;
using UdoWcl.MobileApp.ViewModels;

namespace UdoWcl.MobileApp.Services;

/// <summary>
/// Fills <see cref="RewardCatalogStore"/> in the background right after a session
/// becomes available (cold-start restore or login), so the first Home/Rewards paint
/// comes from memory instead of the network.
/// <para>
/// It reuses a throwaway transient <see cref="HomeViewModel"/> rather than duplicating
/// the fetch/persist logic. The instance is never bound to a page, so it is collected
/// as soon as the warm-up completes.
/// </para>
/// </summary>
public sealed class CatalogWarmupService(IServiceProvider services, RewardCatalogStore store)
{
    private static readonly TimeSpan WarmupFreshness = TimeSpan.FromMinutes(5);
    private int _running;

    /// <summary>Fire-and-forget warm-up. Safe to call repeatedly; no-ops while fresh or already running.</summary>
    public void WarmInBackground()
    {
        if (store.IsFresh(WarmupFreshness)) return;
        if (Interlocked.Exchange(ref _running, 1) == 1) return;

        _ = Task.Run(async () =>
        {
            try
            {
                var vm = services.GetRequiredService<HomeViewModel>();
                await vm.LoadAsync();
            }
            catch (Exception ex)
            {
                try { Sentry.SentrySdk.CaptureException(ex); } catch { }
            }
            finally
            {
                Interlocked.Exchange(ref _running, 0);
            }
        });
    }
}
