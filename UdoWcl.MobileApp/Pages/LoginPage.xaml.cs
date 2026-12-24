using UdoWcl.MobileApp.ViewModels;

namespace UdoWcl.MobileApp.Pages;

public partial class LoginPage : ContentPage
{
    private const string TermsUrl = "https://udo.gr/Home/Terms";

    public LoginPage(LoginViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;

        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LoginViewModel.IsOtpStep) && vm.IsOtpStep)
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    MobileEntry.IsEnabled = false;
                    MobileEntry.Unfocus();
                    OtpEntry.Focus();
                });
            else if (e.PropertyName == nameof(LoginViewModel.IsMobileStep) && vm.IsMobileStep)
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    MobileEntry.IsEnabled = true;
                });
            else if (e.PropertyName == nameof(LoginViewModel.IsLookingUpPostCode)
                     && !vm.IsLookingUpPostCode
                     && vm.HasPostCodeHint)
                // PostCode lookup succeeded — advance focus to Address so the
                // keyboard stays open and the ScrollView scrolls there automatically.
                MainThread.BeginInvokeOnMainThread(() => AddressEntry.Focus());
        };
    }

    // Scrolls the ScrollView so that the focused Entry is always visible above
    // the software keyboard. This is the standard MAUI workaround because the
    // platform does not always reflow the ScrollView when the keyboard appears.
    private async void OnRegisterEntryFocused(object sender, FocusEventArgs e)
    {
        try
        {
            if (sender is VisualElement element)
                await MainScroll.ScrollToAsync(element, ScrollToPosition.MakeVisible, animated: true);
        }
        catch (Exception ex)
        {
            Sentry.SentrySdk.CaptureException(ex);
        }
    }

    private async void OnPrivacyNoticeTapped(object sender, TappedEventArgs e)
    {
        try
        {
            await Launcher.OpenAsync(new Uri(TermsUrl));
        }
        catch (Exception ex)
        {
            Sentry.SentrySdk.CaptureException(ex);
        }
    }
}
