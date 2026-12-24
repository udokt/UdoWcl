using CommunityToolkit.Maui.Views;
using UdoWcl.MobileApp.ViewModels;

namespace UdoWcl.MobileApp.Popups;

public partial class PremiumPromotionDetailPopup : Popup
{
    public PremiumPromotionDetailPopup(
        PromoItem promo,
        Func<PromoItem, Task>? onPrimaryAction = null,
        Action<PromoItem>? onDismiss = null)
    {
        InitializeComponent();
        var vm = new PromotionDetailViewModel(promo, this, onPrimaryAction, onDismiss);
        vm.PropertyChanged += OnViewModelPropertyChanged;
        BindingContext = vm;
        ApplyFullScreenTransparent();
    }

    // The terms expand inside the capped body ScrollView, below its visible area. Scroll them
    // into view so the member doesn't think the tap did nothing.
    private async void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PromotionDetailViewModel.IsTermsExpanded)
            || sender is not PromotionDetailViewModel { IsTermsExpanded: true })
            return;

        try
        {
            // Let the newly visible terms label measure before scrolling to it.
            await Task.Delay(100);
            await BodyScroll.ScrollToAsync(TermsBlock, ScrollToPosition.Start, true);
        }
        catch
        {
            // Best effort: the member can still scroll manually.
        }
    }

    private void ApplyFullScreenTransparent()
    {
        BackgroundColor = Colors.Transparent;

        var screen = DeviceDisplay.Current.MainDisplayInfo;
        var density = screen.Density > 0 ? screen.Density : 1;
        var screenW = screen.Width / density;
        var screenH = screen.Height / density;

        // Host fills the screen so the card can center vertically.
        RootGrid.WidthRequest = screenW;
        RootGrid.HeightRequest = screenH;

        // Cap only — do not force a fixed card height. Content determines size.
        SheetCard.MaximumHeightRequest = screenH * 0.82;
        BodyScroll.MaximumHeightRequest = Math.Max(120, screenH * 0.28);
    }
}
