using UdoWcl.MobileApp.Extensions;
using UdoWcl.MobileApp.ViewModels;

namespace UdoWcl.MobileApp.Pages;

public partial class TransactionsPage : ContentPage
{
    private readonly TransactionsViewModel _vm;

    public TransactionsPage(TransactionsViewModel vm)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _vm.LoadAsync().FireAndForgetSafe("[TransactionsPage.OnAppearing]");
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        try { _vm.CancelLoad(); } catch { }
    }
}
