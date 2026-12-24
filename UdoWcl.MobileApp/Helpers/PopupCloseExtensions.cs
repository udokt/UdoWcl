using CommunityToolkit.Maui.Views;

namespace UdoWcl.MobileApp.Helpers;

/// <summary>
/// Since CommunityToolkit.Maui 16, <see cref="Popup.CloseAsync"/> throws where it used to hang:
/// <see cref="PopupBlockedException"/> when another page has been pushed above the popup, and
/// <see cref="OperationCanceledException"/> when the app cancels the pop navigation. The popup stays
/// open in both cases. Closes run from <c>async void</c> handlers and <c>[RelayCommand]</c>s, where
/// either exception would crash the app, so close through <see cref="TryCloseAsync"/> instead.
/// </summary>
public static class PopupCloseExtensions
{
    /// <returns><c>true</c> when the popup was closed; <c>false</c> when it is still open.</returns>
    public static async Task<bool> TryCloseAsync(this Popup popup, CancellationToken token = default)
    {
        try
        {
            await popup.CloseAsync(token);
            return true;
        }
        catch (PopupBlockedException ex)
        {
            Sentry.SentrySdk.AddBreadcrumb($"{popup.GetType().Name} close blocked: {ex.Message}",
                category: "popup", level: Sentry.BreadcrumbLevel.Warning);
            return false;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            Sentry.SentrySdk.AddBreadcrumb($"{popup.GetType().Name} close cancelled by navigation",
                category: "popup", level: Sentry.BreadcrumbLevel.Warning);
            return false;
        }
    }
}
