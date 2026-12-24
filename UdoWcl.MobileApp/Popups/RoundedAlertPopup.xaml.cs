using CommunityToolkit.Maui.Views;
using UdoWcl.MobileApp.Helpers;

namespace UdoWcl.MobileApp.Popups;

public partial class RoundedAlertPopup : Popup
{
    private Func<Task>? _actionCallback;

    public RoundedAlertPopup(string title, string message)
    {
        InitializeComponent();
        TitleLabel.Text   = title;
        MessageLabel.Text = message;
    }

    /// <summary>
    /// Show the popup with an action button below the message.
    /// Tapping the action button awaits the popup close, then invokes <paramref name="onAction"/>.
    /// </summary>
    public RoundedAlertPopup(string title, string message,
        string actionText, Func<Task> onAction)
    {
        InitializeComponent();
        TitleLabel.Text        = title;
        MessageLabel.Text      = message;
        ActionButton.Text      = actionText;
        ActionButton.IsVisible = true;
        _actionCallback        = onAction;
    }

    private void OnCloseClicked(object sender, EventArgs e) => _ = this.TryCloseAsync();

    private async void OnActionClicked(object sender, EventArgs e)
    {
        try
        {
            if (!await this.TryCloseAsync())
                return;
            if (_actionCallback is not null)
                await _actionCallback();
        }
        catch (Exception ex)
        {
            Sentry.SentrySdk.CaptureException(ex);
        }
    }
}
