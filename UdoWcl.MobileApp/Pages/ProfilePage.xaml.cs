using UdoWcl.MobileApp.Extensions;
using UdoWcl.MobileApp.ViewModels;

namespace UdoWcl.MobileApp.Pages;

public partial class ProfilePage : ContentPage
{
    private readonly ProfileViewModel _vm;

    public ProfilePage(ProfileViewModel vm)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _vm.LoadAsync().FireAndForgetSafe("[ProfilePage.OnAppearing]");
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        // Shell caches this tab page, so disappearing is a pause, not teardown.
        // Disposing the view model here left its token source dead on the next visit.
        try { _vm.CancelLoad(); } catch { }
    }
}
