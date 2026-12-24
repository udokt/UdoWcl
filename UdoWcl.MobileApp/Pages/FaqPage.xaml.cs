using UdoWcl.MobileApp.Extensions;
using UdoWcl.MobileApp.ViewModels;

namespace UdoWcl.MobileApp.Pages;

public partial class FaqPage : ContentPage
{
    private readonly FaqViewModel _vm;

    public FaqPage(FaqViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        BindingContext = vm;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _vm.LoadAsync().FireAndForgetSafe("[FaqPage.OnAppearing]");
    }
}