using System.Linq;
using CommunityToolkit.Maui.Views;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UdoWcl.MobileApp.Helpers;
using UdoWcl.MobileApp.Popups;
using UdoWcl.MobileApp.Resources.Strings;
using UdoWcl.MobileApp.Services;

namespace UdoWcl.MobileApp.ViewModels;

public enum RedeemResult { Success, ProfileNotCompleted, Error }

public partial class RewardDetailViewModel : ObservableObject
{
    private readonly Popup _popup;
    private readonly UdoWclMobileApiClient? _api;
    private readonly int _companyId;
    private readonly int _memberId;
    private readonly int _rewardTypeId;
    private readonly int _memberPoints;
    private readonly int? _memberCategoryId;
    private readonly Action<RedeemResult, string?>? _onRedeemResult;

    /// <summary>
    /// Current source-of-truth reward snapshot used for eligibility recomputation.
    /// Starts as whatever was passed in (possibly a stale disk-cache reconstruction)
    /// and is replaced by a live API result once <see cref="RefreshDetailsAsync"/> completes.
    /// </summary>
    private RewardTypeResult _reward;

    public string  Name                { get; }
    public string? ImageUrl            { get; }
    public int     PointsCost          { get; }
    public bool    IsProfessional      { get; }
    public bool    HasImage            => !string.IsNullOrEmpty(ImageUrl);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDescription))]
    private string? _description;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTerms))]
    private string? _termsAndConditions;

    public bool HasDescription => !string.IsNullOrEmpty(Description);
    public bool HasTerms       => !string.IsNullOrEmpty(TermsAndConditions);

    // ── Provisional eligibility (points + tier + validity window) ─────────────
    // Mirrors — but never replaces — the server's authoritative redemption checks.
    // See MOB-015: previously this popup only checked points, so a tier-locked or
    // expired reward could show "ready to redeem" even though the server would reject it.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowRedeemButton))]
    [NotifyPropertyChangedFor(nameof(ShowVisitStoreMessage))]
    [NotifyPropertyChangedFor(nameof(ShowKeepShoppingMessage))]
    private bool _canRedeem;

    [ObservableProperty]
    private string _pointsStatusMessage = string.Empty;

    // ── Cache-derived detail freshness (MOB-015) ───────────────────────────────
    // A popup built from an incomplete disk-cache snapshot must not let the member
    // confirm redemption against stale/missing terms — redeem stays disabled until a
    // live refresh of this reward's details succeeds.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowRedeemButton))]
    private bool _hasFullDetails = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowRedeemButton))]
    [NotifyPropertyChangedFor(nameof(ShowDetailsRefreshingMessage))]
    [NotifyPropertyChangedFor(nameof(ShowDetailsUnavailableMessage))]
    private bool _isRefreshingDetails;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDetailsUnavailableMessage))]
    private bool _detailsUnavailable;

    public bool ShowDetailsRefreshingMessage  => IsRefreshingDetails;
    public bool ShowDetailsUnavailableMessage => DetailsUnavailable && !IsRefreshingDetails;

    [ObservableProperty]
    private bool _isTermsExpanded;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowRedeemButton))]
    private bool _isRedeeming;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowRedeemButton))]
    [NotifyPropertyChangedFor(nameof(HasCoupon))]
    private string? _couponCode;

    public bool ShowRedeemButton =>
        IsProfessional && CanRedeem && !IsRedeeming && !HasCoupon && HasFullDetails && !IsRefreshingDetails;
    public bool HasCoupon               => !string.IsNullOrEmpty(_couponCode);
    public bool ShowVisitStoreMessage   => !IsProfessional && CanRedeem;
    public bool ShowKeepShoppingMessage => !IsProfessional && !CanRedeem;

    // Constructor for display-only (tier=null / for-everyone) rewards
    public RewardDetailViewModel(RewardTypeResult reward, int memberPoints, int? memberCategoryId, Popup popup)
    {
        _popup            = popup;
        _reward           = reward;
        _memberPoints     = memberPoints;
        _memberCategoryId = memberCategoryId;
        Name              = reward.Name;
        ImageUrl          = reward.ImageUrl;
        PointsCost        = reward.PointsCost;
        IsProfessional    = false;
        Description       = reward.Description;
        TermsAndConditions = reward.TermsAndConditions;
        // No redeem action on this path, so a stale cache snapshot here is a display-only
        // concern (no confirmation gating needed) — no live API client is available to refresh.
        HasFullDetails    = !reward.IsFromCache;

        UpdateEligibility();
    }

    // Constructor for professional (tier!=null) rewards — enables redeem action
    public RewardDetailViewModel(
        RewardTypeResult reward, int memberPoints, int? memberCategoryId, Popup popup,
        UdoWclMobileApiClient api, int companyId, int memberId,
        Action<RedeemResult, string?> onRedeemResult)
    {
        _popup            = popup;
        _api              = api;
        _companyId        = companyId;
        _memberId         = memberId;
        _rewardTypeId     = reward.Id;
        _memberPoints     = memberPoints;
        _memberCategoryId = memberCategoryId;
        _onRedeemResult   = onRedeemResult;
        _reward           = reward;
        Name              = reward.Name;
        ImageUrl          = reward.ImageUrl;
        PointsCost        = reward.PointsCost;
        IsProfessional    = true;
        Description       = reward.Description;
        TermsAndConditions = reward.TermsAndConditions;
        HasFullDetails    = !reward.IsFromCache;

        UpdateEligibility();

        // The popup was opened from an incomplete disk-cache snapshot — refresh this
        // reward's details from the server before letting the member confirm a redemption.
        if (reward.IsFromCache)
            _ = RefreshDetailsAsync();
    }

    /// <summary>
    /// Recomputes <see cref="CanRedeem"/>/<see cref="PointsStatusMessage"/> from the current
    /// (possibly just-refreshed) <see cref="_reward"/> snapshot, member points and tier.
    /// </summary>
    private void UpdateEligibility()
    {
        var eligibility = _reward.GetEligibility(_memberPoints, _memberCategoryId, DateTime.UtcNow);
        CanRedeem = eligibility == RewardEligibility.Eligible;
        PointsStatusMessage = eligibility switch
        {
            RewardEligibility.Eligible           => AppResources.Reward_CanRedeem,
            RewardEligibility.WrongTier          => AppResources.Reward_WrongTier,
            RewardEligibility.NotYetValid        => AppResources.Reward_NotYetValid,
            RewardEligibility.Expired            => AppResources.Reward_Expired,
            _ /* InsufficientPoints */           =>
                string.Format(AppResources.Reward_NeedMorePoints, Math.Max(0, PointsCost - _memberPoints)),
        };
    }

    /// <summary>
    /// Re-fetches this reward's current details (description, terms, validity, tier) from
    /// the server so a redeem confirmation never proceeds against a stale/incomplete
    /// disk-cache snapshot. Best-effort: on failure the redeem button stays disabled and
    /// an explanatory message is shown, but the popup remains browseable offline.
    /// </summary>
    private async Task RefreshDetailsAsync()
    {
        if (_api is null) return;

        IsRefreshingDetails = true;
        DetailsUnavailable  = false;
        try
        {
            var result = await _api.GetRewardTypesAsync(_companyId, tier: _reward.MemberCategoryId);
            var fresh  = result.IsSuccess
                ? result.Data?.FirstOrDefault(r => r.Id == _rewardTypeId)
                : null;

            if (fresh is not null)
            {
                _reward             = fresh;
                Description         = fresh.Description;
                TermsAndConditions  = fresh.TermsAndConditions;
                HasFullDetails      = true;
                UpdateEligibility();
            }
            else
            {
                DetailsUnavailable = true;
            }
        }
        catch
        {
            DetailsUnavailable = true;
        }
        finally
        {
            IsRefreshingDetails = false;
        }
    }

    [RelayCommand]
    private async Task RedeemAsync()
    {
        if (_api is null || _isRedeeming || HasCoupon || !HasFullDetails) return;

        // Tiered coupons must go through the OTP challenge/confirm flow — the server rejects a
        // direct POST /redemptions for them, and the OTP is required tax-audit evidence.
        if (_reward.RequiresOtpConfirmation)
        {
            await RedeemWithOtpAsync();
            return;
        }

        var confirmed = await ConfirmationPopup.ShowAsync(
            AppResources.Reward_ConfirmRedeemTitle,
            string.Format(AppResources.Reward_ConfirmRedeemMessage, PointsCost, Name),
            AppResources.Reward_Redeem);

        if (!confirmed) return;

        IsRedeeming = true;
        // Generate a client idempotency key once per user-initiated redeem action
        // and reuse it on retries to avoid double-redemption on lost HTTP responses.
        var idempotencyKey = Guid.NewGuid().ToString();
        var result = await _api.CreateRedemptionAsync(_companyId, _memberId, _rewardTypeId, idempotencyKey);
        IsRedeeming = false;

        if (result.IsSuccess && result.Data is not null)
        {
            CouponCode = result.Data.CouponCode ?? result.Data.Id.ToString();
            _onRedeemResult?.Invoke(RedeemResult.Success, null);
        }
        else if (result.Error == "ProfileNotCompleted")
        {
            // Close this popup first, then let the caller show the error alert.
            await _popup.TryCloseAsync();
            _onRedeemResult?.Invoke(RedeemResult.ProfileNotCompleted, null);
        }
        else
        {
            await _popup.TryCloseAsync();
            var msg = ApiErrorLocalizer.Localize(result.Error)
                      ?? AppResources.ApiError_Generic
                      ?? "An error occurred. Please try again.";
            _onRedeemResult?.Invoke(RedeemResult.Error, msg);
        }
    }

    /// <summary>
    /// OTP-confirmed redemption for tiered coupons. Step 1 (challenge) validates eligibility
    /// server-side and sends an OTP; step 2 (confirm) consumes the code and performs the actual
    /// redemption. A single idempotency key is reused across confirm retries so a lost response
    /// can never double-redeem.
    /// </summary>
    private async Task RedeemWithOtpAsync()
    {
        var confirmed = await ConfirmationPopup.ShowAsync(
            AppResources.Reward_ConfirmRedeemTitle,
            string.Format(AppResources.Reward_ConfirmRedeemMessage, PointsCost, Name),
            AppResources.Reward_Redeem);

        if (!confirmed) return;

        IsRedeeming = true;
        var challenge = await _api!.ChallengeRedemptionAsync(_companyId, _memberId, _rewardTypeId);
        IsRedeeming = false;

        if (!challenge.IsSuccess || challenge.Data is null)
        {
            if (challenge.Error == "ProfileNotCompleted")
            {
                await _popup.TryCloseAsync();
                _onRedeemResult?.Invoke(RedeemResult.ProfileNotCompleted, null);
                return;
            }

            await _popup.TryCloseAsync();
            var msg = ApiErrorLocalizer.Localize(challenge.Error)
                      ?? AppResources.ApiError_Generic
                      ?? "An error occurred. Please try again.";
            _onRedeemResult?.Invoke(RedeemResult.Error, msg);
            return;
        }

        var confirmationId = challenge.Data.ConfirmationId;
        var mobileNumber   = challenge.Data.MobileNumber;
        // Reused across every confirm attempt for this challenge so a lost response can't double-redeem.
        var idempotencyKey = Guid.NewGuid().ToString();

        var otpConfirmed = await OtpConfirmPopup.ShowAsync(
            AppResources.Reward_OtpConfirmTitle,
            string.Format(AppResources.Reward_OtpConfirmMessage, mobileNumber),
            async code =>
            {
                var result = await _api.ConfirmRedemptionAsync(_companyId, confirmationId, code, idempotencyKey);
                if (result.IsSuccess && result.Data is not null)
                {
                    CouponCode = result.Data.CouponCode ?? result.Data.Id.ToString();
                    return null; // success — popup closes
                }

                // Return a localized message so the member can retry inline without re-challenging.
                return ApiErrorLocalizer.Localize(result.Error)
                       ?? AppResources.ApiError_Generic
                       ?? "An error occurred. Please try again.";
            });

        if (otpConfirmed)
            _onRedeemResult?.Invoke(RedeemResult.Success, null);
    }

    [RelayCommand]
    private void ToggleTerms() => IsTermsExpanded = !IsTermsExpanded;

    [RelayCommand]
    private async Task CloseAsync() => await _popup.TryCloseAsync();
}
