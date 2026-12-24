using CommunityToolkit.Maui.Views;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UdoWcl.MobileApp.Helpers;
using UdoWcl.MobileApp.Resources.Strings;

namespace UdoWcl.MobileApp.ViewModels;

public partial class PromotionDetailViewModel : ObservableObject
{
    private readonly Popup _popup;
    private readonly Func<PromoItem, Task>? _onPrimaryAction;
    private readonly Action<PromoItem>? _onDismiss;

    public PromoItem Promo { get; }
    public string Title => Promo.Title;
    public string? Subtitle => string.IsNullOrWhiteSpace(Promo.Subtitle) ? null : Promo.Subtitle;
    public string? Description => string.IsNullOrWhiteSpace(Promo.Description) ? null : Promo.Description;
    public string? BadgeLabel => Promo.BadgeLabel;

    /// <summary>A special offer's title is the product name, shown smaller than a promotion headline.</summary>
    public double TitleFontSize => Promo.IsSpecialOffer ? 18 : 22;
    public string? ImageUrl =>
        !string.IsNullOrWhiteSpace(Promo.ImageUrl) ? Promo.ImageUrl : Promo.ThumbnailUrl;

    public bool HasImage => !string.IsNullOrWhiteSpace(ImageUrl);
    public bool HasSubtitle => !string.IsNullOrWhiteSpace(Subtitle);
    public bool HasDescription => !string.IsNullOrWhiteSpace(Description);
    public string? TermsAndConditions =>
        string.IsNullOrWhiteSpace(Promo.TermsAndConditions) ? null : Promo.TermsAndConditions;
    public bool HasTerms => TermsAndConditions is not null;
    public bool HasBody => HasSubtitle || HasDescription || HasTerms;

    [ObservableProperty]
    private bool _isTermsExpanded;
    public bool HasBadge => !string.IsNullOrWhiteSpace(BadgeLabel);
    public bool HasPrimaryAction => Promo.HasAction;
    public string PrimaryActionText { get; }

    public PromotionDetailViewModel(
        PromoItem promo,
        Popup popup,
        Func<PromoItem, Task>? onPrimaryAction = null,
        Action<PromoItem>? onDismiss = null)
    {
        Promo = promo;
        _popup = popup;
        _onPrimaryAction = onPrimaryAction;
        _onDismiss = onDismiss;
        PrimaryActionText = ResolveActionText(promo.ActionType);
    }

    private static string ResolveActionText(string actionType) => actionType switch
    {
        "OpenReward" => AppResources.Promo_OpenReward,
        "OpenRewards" => AppResources.Promo_OpenRewards,
        "OpenStores" => AppResources.Promo_OpenStores,
        "OpenUrl" => AppResources.Promo_OpenUrl,
        _ => AppResources.Reward_Close
    };

    [RelayCommand]
    private async Task PrimaryActionAsync()
    {
        if (!HasPrimaryAction || _onPrimaryAction is null)
        {
            // No configured CTA — closing here is equivalent to a dismiss (the member saw the
            // detail but had nothing to act on).
            _onDismiss?.Invoke(Promo);
            await _popup.TryCloseAsync();
            return;
        }

        // Don't navigate away underneath a popup that is still open.
        if (!await _popup.TryCloseAsync())
            return;
        await _onPrimaryAction(Promo);
    }

    [RelayCommand]
    private void ToggleTerms() => IsTermsExpanded = !IsTermsExpanded;

    [RelayCommand]
    private async Task CloseAsync()
    {
        _onDismiss?.Invoke(Promo);
        await _popup.TryCloseAsync();
    }
}
