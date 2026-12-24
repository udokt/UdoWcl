using CommunityToolkit.Maui.Views;
using UdoWcl.MobileApp.Services;
using UdoWcl.MobileApp.ViewModels;

namespace UdoWcl.MobileApp.Popups;

public partial class PremiumRewardDetailPopup : Popup
{
    public PremiumRewardDetailPopup(RewardTypeResult reward, int memberPoints, int? memberCategoryId)
    {
        InitializeComponent();
        BindingContext = new RewardDetailViewModel(reward, memberPoints, memberCategoryId, this);
        ApplyFullScreenTransparent();
    }

    public PremiumRewardDetailPopup(RewardTypeResult reward, int memberPoints, int? memberCategoryId, UdoWclMobileApiClient api, int companyId, int memberId,
        Action<RedeemResult, string?> onRedeemResult)
    {
        InitializeComponent();
        BindingContext = new RewardDetailViewModel(reward, memberPoints, memberCategoryId, this, api, companyId, memberId, onRedeemResult);
        ApplyFullScreenTransparent();
    }

    private void ApplyFullScreenTransparent()
    {
        BackgroundColor = Colors.Transparent;
        var screen  = DeviceDisplay.Current.MainDisplayInfo;
        var density = screen.Density > 0 ? screen.Density : 1;
        var screenW = screen.Width  / density;
        var screenH = screen.Height / density;
        RootGrid.WidthRequest  = screenW;
        RootGrid.HeightRequest = screenH;
        // Cap the card at 82 % of screen height so it never overflows on small devices.
        SheetCard.MaximumHeightRequest = screenH * 0.82;
    }
}
