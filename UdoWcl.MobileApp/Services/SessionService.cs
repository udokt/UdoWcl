using Microsoft.Extensions.DependencyInjection;
using UdoWcl.MobileApp.ViewModels;

namespace UdoWcl.MobileApp.Services;

/// <summary>
/// Single exit path for ending a member session.
/// Always clears tokens and the shared reward catalog cache so account switches on a
/// shared device cannot flash the previous member's PII/points.
/// </summary>
public class SessionService(AuthService authService, IServiceProvider services)
{
    private static readonly SemaphoreSlim Gate = new(1, 1);

    /// <param name="revokeServerSession">
    /// When true, best-effort server logout then local clear.
    /// When false, local clear only (e.g. tokens already wiped by the 401 refresh path).
    /// </param>
    /// <param name="navigateToLogin">
    /// When true, navigates to <c>//login</c>. Set false when the caller switches Shell items itself.
    /// </param>
    public async Task SignOutAsync(bool revokeServerSession = true, bool navigateToLogin = true)
    {
        await Gate.WaitAsync();
        try
        {
            if (revokeServerSession)
            {
                try { await authService.LogoutAsync(); }
                catch { /* still clear local state below */ }
            }

            // Always clear local credentials (idempotent). Covers:
            // - 401 path where tokens were already wiped by the refresh handler
            // - LogoutAsync throwing after server call but before local clear
            var tokens = services.GetRequiredService<TokenService>();
            await tokens.ClearAllAsync();

            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                // View models are transient and die with their pages; the only shared
                // member-derived state is the reward catalog cache.
                services.GetRequiredService<RewardCatalogStore>().Clear();
            });

            if (navigateToLogin)
            {
                await MainThread.InvokeOnMainThreadAsync(async () =>
                {
                    if (Shell.Current is not null)
                        await Shell.Current.GoToAsync("//login");
                });
            }
        }
        finally
        {
            Gate.Release();
        }
    }
}
