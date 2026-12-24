using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UdoWcl.MobileApp.Helpers;
using UdoWcl.MobileApp.Resources.Strings;
using UdoWcl.MobileApp.Services;

namespace UdoWcl.MobileApp.ViewModels;

public partial class DeleteAccountViewModel(
    UdoWclMobileApiClient api,
    TokenService tokenService,
    SessionService sessionService) : ObservableObject
{
    private System.Threading.CancellationTokenSource _cts = new();

    public void CancelLoad()
    {
        try
        {
            _cts?.Cancel();
            _cts?.Dispose();
        }
        catch { }
        _cts = new System.Threading.CancellationTokenSource();
    }
    [ObservableProperty] private bool   isBusy;
    [ObservableProperty] private bool   isPendingDeletion;
    [ObservableProperty] private string scheduledForText = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSupportEmail))]
    private string supportEmail = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSupportPhone))]
    private string supportPhone = string.Empty;

    public bool HasSupportEmail => !string.IsNullOrWhiteSpace(SupportEmail);
    public bool HasSupportPhone => !string.IsNullOrWhiteSpace(SupportPhone);

    public async Task LoadAsync()
    {
        IsBusy = true;
        try
        {
            var member = await tokenService.GetMemberInfoAsync();
            if (member is null) return;

            var token = await tokenService.GetTokenAsync();
            // Authorization header now attached per-request by AuthHeaderHandler

            var ct = _cts.Token;
            var detail = await api.GetMemberByIdAsync(AuthService.CompanyId, member.MemberId, ct);
            if (detail.IsSuccess && detail.Data is not null)
            {
                IsPendingDeletion = detail.Data.IsPendingDeletion;
                ScheduledForText  = detail.Data.DeletionScheduledFor.HasValue
                    ? detail.Data.DeletionScheduledFor.Value.ToString("dd/MM/yyyy")
                    : string.Empty;
            }

            var support = await api.GetSupportInfoAsync(AuthService.CompanyId, ct);
            if (support.IsSuccess && support.Data is not null)
            {
                SupportEmail = support.Data.Email ?? string.Empty;
                SupportPhone = support.Data.Phone ?? string.Empty;
            }
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task RequestDeletionAsync()
    {
        var confirmed = await Shell.Current.DisplayAlertAsync(
            AppResources.DeleteAccount_ConfirmTitle,
            AppResources.DeleteAccount_ConfirmMessage,
            AppResources.DeleteAccount_ConfirmYes,
            AppResources.Common_Cancel);

        if (!confirmed) return;

        IsBusy = true;
        try
        {
            var member = await tokenService.GetMemberInfoAsync();
            if (member is null) return;

            var ct = _cts.Token;
            var result = await api.RequestDeletionAsync(AuthService.CompanyId, member.MemberId, ct);
            if (!result.IsSuccess)
            {
                await Shell.Current.DisplayAlertAsync(AppResources.Error_Title, ApiErrorLocalizer.Localize(result.Error), AppResources.Common_OK);
                return;
            }

            await Shell.Current.DisplayAlertAsync(
                AppResources.DeleteAccount_ScheduledTitle,
                AppResources.DeleteAccount_ScheduledMessage,
                AppResources.Common_OK);

            await sessionService.SignOutAsync();
        }
        finally { IsBusy = false; }
    }
}
