using UdoWcl.MobileApp.Extensions;
using UdoWcl.MobileApp.ViewModels;

namespace UdoWcl.MobileApp.Pages;

public partial class ComsOptionsPage : ContentPage
{
    private readonly ComsOptionsViewModel _vm;

    public ComsOptionsPage(ComsOptionsViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        BindingContext = vm;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _vm.LoadAsync().FireAndForgetSafe("[ComsOptionsPage.OnAppearing]");
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        try { _vm.CancelLoad(); } catch { }
    }
}
