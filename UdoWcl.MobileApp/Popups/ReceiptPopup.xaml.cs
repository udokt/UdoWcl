using CommunityToolkit.Maui.Views;
using UdoWcl.MobileApp.ViewModels;

namespace UdoWcl.MobileApp.Popups;

public partial class ReceiptPopup : Popup
{
    public ReceiptPopup(string title, string message)
    {
        InitializeComponent();
        BindingContext = new ReceiptPopupViewModel(title, message, this);
    }
}
