using CommunityToolkit.Maui.Extensions;
using CommunityToolkit.Maui.Views;
using UdoWcl.MobileApp.Helpers;
using UdoWcl.MobileApp.Popups;
using UdoWcl.MobileApp.Resources.Strings;
using UdoWcl.MobileApp.Services;
using UdoWcl.MobileApp.ViewModels;

namespace UdoWcl.MobileApp.Pages;

[QueryProperty(nameof(Section), "section")]
public partial class RewardsPage : ContentPage
{
    private readonly HomeViewModel _vm;
    private readonly UdoWclMobileApiClient _api;
    private readonly TokenService _tokenService;
    private readonly PopupLifecycleGuard _popupGuard;
    private string? _section;

    /// <summary>
    /// Shell query. <c>"categories"</c> (Rewards quick action) renders the tier/category
    /// groups above "For everyone"; anything else (Coupons quick action) keeps the default
    /// order. Ordering is applied to the grouped items source, so there is no scrolling or
    /// layout manipulation involved.
    /// </summary>
    public string? Section
    {
        get => _section;
        set
        {
            _section = value;
            _vm.CategoriesFirst = string.Equals(value, "categories", StringComparison.OrdinalIgnoreCase);
        }
    }

    public RewardsPage(HomeViewModel vm, UdoWclMobileApiClient api, TokenService tokenService)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
        _api = api;
        _tokenService = tokenService;
        _popupGuard = new PopupLifecycleGuard(tokenService.GetTokenAsync);
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        // This page owns its own HomeViewModel instance (transient); the catalog itself
        // is shared through the singleton RewardCatalogStore. Take ownership of the
        // reward-detail presenter while this page is visible.
        _vm.ShowRewardDetailFunc = ShowRewardDetailAsync;

        // Always refresh on appearance — not just on first paint. A redemption completed
        // elsewhere (e.g. this page's own popup, or another tab) can leave the member's
        // authoritative points balance stale here; LoadAsync paints instantly from whatever
        // is already in memory/cache and then quietly reconciles over it, so re-running it
        // on an already-populated page is cheap and never blocks rendering.
        // Exception: closing one of this page's own popups (same session) is not a navigation.
        // A successful redemption refreshes explicitly in its callback.
        _ = LoadQuietlyAsync();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _popupGuard.OnHostDisappearing();
    }

    private async Task LoadQuietlyAsync()
    {
        try
        {
            if (await _popupGuard.OnHostAppearing() == PopupLifecycleGuard.ReturnKind.SameSession)
                return;
            await _vm.LoadAsync();
        }
        catch (OperationCanceledException) { }
        catch { /* errors surface through the VM's ErrorMessage */ }
    }

    private Task ShowPopupGuardedAsync(Popup popup) =>
        _popupGuard.ShowAsync(() => this.ShowPopupAsync(popup));

    private async Task ShowRewardDetailAsync(RewardTypeResult reward, int memberPoints, int? memberCategoryId)
    {
        Popup popup;
        if (reward.MemberCategoryId.HasValue)
        {
            var info = await _tokenService.GetMemberInfoAsync();
            popup = new PremiumRewardDetailPopup(
                reward, memberPoints, memberCategoryId,
                _api, AuthService.CompanyId, info?.MemberId ?? 0,
                onRedeemResult: (result, errorMsg) =>
                {
                    MainThread.BeginInvokeOnMainThread(async () =>
                    {
                        if (result == RedeemResult.ProfileNotCompleted)
                        {
                            var alert = new RoundedAlertPopup(
                                AppResources.Profile_CompleteNow,
                                AppResources.ApiError_ProfileNotCompleted,
                                actionText: AppResources.Profile_CompleteNow,
                                onAction: () => Shell.Current.GoToAsync("CompleteProfilePage"));
                            await ShowPopupGuardedAsync(alert);
                        }
                        else if (result == RedeemResult.Error)
                        {
                            var alert = new RoundedAlertPopup(
                                "\u26A0",
                                errorMsg ?? AppResources.ApiError_Generic ?? "An error occurred.");
                            await ShowPopupGuardedAsync(alert);
                        }
                        else if (result == RedeemResult.Success)
                        {
                            // Re-fetch the authoritative member balance/catalog from the API rather
                            // than deducting locally, so a redemption made concurrently elsewhere
                            // (or a re-tried request) can never be double-counted here.
                            await _vm.LoadAsync(forceRefresh: true);
                        }
                    });
                });
        }
        else
        {
            popup = new PremiumRewardDetailPopup(reward, memberPoints, memberCategoryId);
        }
        await ShowPopupGuardedAsync(popup);
    }
}
