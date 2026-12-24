using CommunityToolkit.Maui.Extensions;
using CommunityToolkit.Maui.Views;
using UdoWcl.MobileApp.Helpers;
using UdoWcl.MobileApp.Resources.Strings;

namespace UdoWcl.MobileApp.Popups;

public partial class ConfirmationPopup : Popup
{
    private readonly TaskCompletionSource<bool> _tcs = new();

    public ConfirmationPopup(string title, string message, string confirmText, string cancelText)
    {
        InitializeComponent();
        TitleLabel.Text     = title;
        MessageLabel.Text   = message;
        ConfirmButton.Text  = confirmText;
        CancelButton.Text   = cancelText;
    }

    /// <summary>
    /// Shows a styled Yes/No confirmation popup on the current Shell page and
    /// returns true if the user tapped confirm, false otherwise (cancel or dismiss).
    /// </summary>
    public static async Task<bool> ShowAsync(string title, string message,
        string? confirmText = null, string? cancelText = null)
    {
        var popup = new ConfirmationPopup(
            title,
            message,
            confirmText ?? AppResources.Common_OK,
            cancelText ?? AppResources.Common_Cancel);

        await Shell.Current.ShowPopupAsync(popup);
        // ShowPopupAsync also returns when navigation removes the popup without a button tap;
        // treat that as cancel instead of awaiting a result that will never be set.
        popup._tcs.TrySetResult(false);
        return await popup._tcs.Task;
    }

    private async void OnConfirmClicked(object sender, EventArgs e)
    {
        _tcs.TrySetResult(true);
        await this.TryCloseAsync();
    }

    private async void OnCancelClicked(object sender, EventArgs e)
    {
        _tcs.TrySetResult(false);
        await this.TryCloseAsync();
    }
}
