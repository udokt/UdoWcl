using UdoWcl.MobileApp.Extensions;

namespace UdoWcl.MobileApp.Pages;

public partial class CompleteProfilePage : ContentPage
{
    private readonly ViewModels.CompleteProfileViewModel _vm;

    public CompleteProfilePage(ViewModels.CompleteProfileViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        BindingContext = vm;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _vm.LoadAsync().FireAndForgetSafe("[CompleteProfilePage.OnAppearing]");
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        try { _vm.CancelLoad(); } catch { }
    }
}
