using CommunityToolkit.Maui.Views;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UdoWcl.MobileApp.Helpers;

namespace UdoWcl.MobileApp.ViewModels;

public partial class ReceiptPopupViewModel : ObservableObject
{
    [ObservableProperty] private string title = string.Empty;
    [ObservableProperty] private string message = string.Empty;

    public ReceiptPopupViewModel(string title, string message, Popup popup)
    {
        Title = title;
        Message = message;
        CloseCommand = new AsyncRelayCommand(() => popup.TryCloseAsync());
    }

    public IRelayCommand CloseCommand { get; }
}
