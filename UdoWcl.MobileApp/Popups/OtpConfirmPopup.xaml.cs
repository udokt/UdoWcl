using CommunityToolkit.Maui.Extensions;
using CommunityToolkit.Maui.Views;
using UdoWcl.MobileApp.Helpers;
using UdoWcl.MobileApp.Resources.Strings;

namespace UdoWcl.MobileApp.Popups;

/// <summary>
/// OTP entry popup used to confirm redemption of tiered coupons. The member enters the
/// 6-digit code sent to their phone; the supplied <c>confirm</c> delegate performs the
/// server-side /redemptions/confirm call. On failure the error is shown inline and the
/// member can retry without re-opening the popup; on success the popup closes and
/// <see cref="ShowAsync"/> returns true.
/// </summary>
public partial class OtpConfirmPopup : Popup
{
    private readonly TaskCompletionSource<bool> _tcs = new();
    private readonly Func<string, Task<string?>> _confirm;
    private bool _busy;

    public OtpConfirmPopup(string title, string message, Func<string, Task<string?>> confirm)
    {
        InitializeComponent();
        _confirm            = confirm;
        TitleLabel.Text     = title;
        MessageLabel.Text   = message;
        ConfirmButton.Text  = AppResources.Reward_Redeem;
        CancelButton.Text   = AppResources.Common_Cancel;
        OtpEntry.Placeholder = AppResources.Login_EnterOtp;
        OtpEntry.SetValue(Microsoft.Maui.Controls.SemanticProperties.DescriptionProperty, AppResources.A11y_OtpEntry);
    }

    /// <summary>
    /// Shows the OTP confirmation popup. The <paramref name="confirm"/> delegate is invoked with the
    /// entered code and returns null on success, or a localized error message to display inline.
    /// Returns true when redemption was confirmed, false when cancelled/dismissed.
    /// </summary>
    public static async Task<bool> ShowAsync(string title, string message, Func<string, Task<string?>> confirm)
    {
        var popup = new OtpConfirmPopup(title, message, confirm);
        await Shell.Current.ShowPopupAsync(popup);
        // ShowPopupAsync also returns when navigation removes the popup without a button tap;
        // treat that as cancel instead of awaiting a result that will never be set.
        popup._tcs.TrySetResult(false);
        return await popup._tcs.Task;
    }

    private void OnOtpTextChanged(object sender, TextChangedEventArgs e)
    {
        var code = (e.NewTextValue ?? string.Empty).Trim();
        ConfirmButton.IsEnabled = !_busy && code.Length == 6;
        if (ErrorLabel.IsVisible)
            ErrorLabel.IsVisible = false;
    }

    private async void OnConfirmClicked(object sender, EventArgs e)
    {
        if (_busy) return;
        var code = (OtpEntry.Text ?? string.Empty).Trim();
        if (code.Length != 6) return;

        SetBusy(true);
        string? error;
        try
        {
            error = await _confirm(code);
        }
        catch
        {
            error = AppResources.Reward_RedeemError;
        }

        if (error is null)
        {
            _tcs.TrySetResult(true);
            await this.TryCloseAsync();
            return;
        }

        ErrorLabel.Text      = error;
        ErrorLabel.IsVisible = true;
        SetBusy(false);
    }

    private async void OnCancelClicked(object sender, EventArgs e)
    {
        if (_busy) return;
        _tcs.TrySetResult(false);
        await this.TryCloseAsync();
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        Busy.IsRunning = busy;
        Busy.IsVisible = busy;
        OtpEntry.IsEnabled = !busy;
        CancelButton.IsEnabled = !busy;
        var code = (OtpEntry.Text ?? string.Empty).Trim();
        ConfirmButton.IsEnabled = !busy && code.Length == 6;
    }
}
