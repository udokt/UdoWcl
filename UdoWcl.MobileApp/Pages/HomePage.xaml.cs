using CommunityToolkit.Maui.Extensions;
using CommunityToolkit.Maui.Views;
using UdoWcl.MobileApp.Helpers;
using UdoWcl.MobileApp.Popups;
using UdoWcl.MobileApp.Resources.Strings;
using UdoWcl.MobileApp.Services;
using UdoWcl.MobileApp.ViewModels;

namespace UdoWcl.MobileApp.Pages;

public partial class HomePage : ContentPage
{
    private readonly HomeViewModel _vm;
    private readonly UdoWclMobileApiClient _api;
    private readonly TokenService _tokenService;
    private readonly IInteractionTracker _tracker;
    private readonly PopupLifecycleGuard _popupGuard;
    private IDispatcherTimer? _offerTimer;
    private bool _loaded;

    public HomePage(HomeViewModel vm, UdoWclMobileApiClient api, TokenService tokenService, IInteractionTracker tracker)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
        _api = api;
        _tokenService = tokenService;
        _tracker = tracker;
        _popupGuard = new PopupLifecycleGuard(tokenService.GetTokenAsync);
        _vm.ShowRewardDetailFunc = ShowRewardDetailAsync;
        _vm.ShowPromotionDetailFunc = ShowPromotionDetailAsync;
    }

            private async Task ShowPromotionDetailAsync(PromoItem promo)
            {
                var popup = new PremiumPromotionDetailPopup(
                    promo,
                    onPrimaryAction: p => _vm.ExecutePromotionActionAsync(p),
                    onDismiss: p => _tracker.TrackDismiss(p.ContentType, p.Id));
                await ShowPopupGuardedAsync(popup);
            }

            private async Task ShowRewardDetailAsync(RewardTypeResult reward, int memberPoints, int? memberCategoryId)
    {
        Popup popup;
        if (reward.MemberCategoryId.HasValue)
        {
            var token = await _tokenService.GetTokenAsync();
            // Authorization header now attached per-request by AuthHeaderHandler

            var info = await _tokenService.GetMemberInfoAsync();
            popup = new PremiumRewardDetailPopup(
                reward, memberPoints, memberCategoryId,
                _api, AuthService.CompanyId, info?.MemberId ?? 0,
                onRedeemResult: (result, errorMsg) =>
                {
                    // The reward popup is already closed at this point.
                    // Show the appropriate follow-up alert on the main thread.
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
                                "⚠",
                                errorMsg ?? AppResources.ApiError_Generic ?? "An error occurred.");
                            await ShowPopupGuardedAsync(alert);
                        }
                        else if (result == RedeemResult.Success)
                        {
                            // Coupon is shown inside the popup, but the member's points balance just
                            // changed server-side. Re-fetch the authoritative balance/catalog rather
                            // than deducting locally, so it can never be double-counted against a
                            // concurrent or retried redemption elsewhere.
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

    private Task ShowPopupGuardedAsync(Popup popup) =>
        _popupGuard.ShowAsync(() => this.ShowPopupAsync(popup));

    protected override void OnAppearing()
    {
        base.OnAppearing();
        // Re-claim the reward/promotion presenters (RewardsPage reassigns reward on the shared VM).
        _vm.ShowRewardDetailFunc = ShowRewardDetailAsync;
        _vm.ShowPromotionDetailFunc = ShowPromotionDetailAsync;
        StartSpecialOfferTimer();
        // Returning from a popup leaves _loaded set (teardown was skipped), so no reload happens
        // below unless the session changed while the popup was open.
        _ = ReloadIfSessionChangedDuringPopupAsync();
        if (_loaded) return;
        _loaded = true;
        _ = ErrorHandledLoadAsync();
    }

    private async Task ReloadIfSessionChangedDuringPopupAsync()
    {
        try
        {
            if (await _popupGuard.OnHostAppearing() != PopupLifecycleGuard.ReturnKind.SessionChanged)
                return;
        }
        catch { return; }

        try { _vm.CancelLoad(); } catch { }
        _loaded = true;
        await ErrorHandledLoadAsync();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        // A popup only covers Home: keep loads, the countdown timer and tracker state as they are.
        if (_popupGuard.OnHostDisappearing()) return;
        // Reset so the next appearance (e.g. after logout/re-login or tab switch)
        // triggers a fresh LoadAsync. The VM semaphore prevents concurrent duplicate calls.
        _loaded = false;
        try { _vm.CancelLoad(); } catch { }
        // Best-effort: flush any queued impression/click/dismiss events rather than waiting
        // out the debounce while the member has already navigated away.
        _ = _tracker.FlushAsync();
        StopSpecialOfferTimer();
    }

    /// <summary>
    /// Drives the special-offer countdown once a second while Home is on screen. Bound to page
    /// lifecycle so it never keeps ticking (and draining battery) in the background.
    /// </summary>
    private void StartSpecialOfferTimer()
    {
        if (_offerTimer is not null) return;

        _offerTimer = Dispatcher.CreateTimer();
        _offerTimer.Interval = TimeSpan.FromSeconds(1);
        _offerTimer.Tick += OnSpecialOfferTick;
        _offerTimer.Start();
    }

    private void StopSpecialOfferTimer()
    {
        if (_offerTimer is null) return;

        try
        {
            _offerTimer.Stop();
            _offerTimer.Tick -= OnSpecialOfferTick;
        }
        catch { }
        _offerTimer = null;
    }

    private void OnSpecialOfferTick(object? sender, EventArgs e) => _vm.UpdateSpecialOfferCountdown();

    private async Task ErrorHandledLoadAsync()
    {
        try
        {
            await _vm.LoadAsync();
        }
        catch (Exception ex)
        {
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                _vm.ErrorMessage = "Failed to load rewards. Please try again.";
            });
        }
    }
}
