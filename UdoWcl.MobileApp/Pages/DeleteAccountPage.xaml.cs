using UdoWcl.MobileApp.Extensions;
using UdoWcl.MobileApp.ViewModels;

namespace UdoWcl.MobileApp.Pages;

public partial class DeleteAccountPage : ContentPage
{
    private readonly DeleteAccountViewModel _vm;

    public DeleteAccountPage(DeleteAccountViewModel vm)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _vm.LoadAsync().FireAndForgetSafe("[DeleteAccountPage.OnAppearing]");
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        try { _vm.CancelLoad(); } catch { }
    }
}
