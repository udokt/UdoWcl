using CommunityToolkit.Maui.Alerts;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UdoWcl.MobileApp.Helpers;
using UdoWcl.MobileApp.Resources.Strings;
using UdoWcl.MobileApp.Services;

namespace UdoWcl.MobileApp.ViewModels;

public partial class ComsOptionsViewModel(
    UdoWclMobileApiClient api,
    TokenService tokenService) : ObservableObject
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
    [ObservableProperty] private bool isLoading;
    [ObservableProperty] private bool isLoaded;
    [ObservableProperty] private bool hasError;
    [ObservableProperty] private string? errorMessage;
    [ObservableProperty] private bool consentSms;
    [ObservableProperty] private bool consentEmail;
    [ObservableProperty] private bool consentViber;

    private int _memberId;

    [RelayCommand]
    public async Task LoadAsync()
    {
        IsLoading = true;
        IsLoaded = false;
        HasError = false;
        ErrorMessage = null;
        try
        {
            var token = await tokenService.GetTokenAsync();
            if (string.IsNullOrEmpty(token))
            {
                HasError = true;
                ErrorMessage = AppResources.Member_NotLoggedIn;
                return;
            }
            // Authorization header now attached per-request by AuthHeaderHandler

            var member = await tokenService.GetMemberInfoAsync();
            if (member is null)
            {
                HasError = true;
                ErrorMessage = AppResources.Member_NotLoggedIn;
                return;
            }

            _memberId = member.MemberId;
            var ct = _cts.Token;
            var result = await api.GetMemberByIdAsync(AuthService.CompanyId, member.MemberId, ct);
            if (!result.IsSuccess || result.Data is null)
            {
                HasError = true;
                ErrorMessage = ApiErrorLocalizer.Localize(result.Error);
                return;
            }

            // Only mark as loaded (and editable) once the real values are in hand,
            // so failures never leave stale/default switch values presented as current.
            ConsentSms = result.Data.ConsentSms;
            ConsentEmail = result.Data.ConsentEmail;
            ConsentViber = result.Data.ConsentViber;
            IsLoaded = true;
        }
        catch (OperationCanceledException)
        {
            // Navigation away / cancellation is not a load failure to surface.
        }
        catch (Exception ex)
        {
            Sentry.SentrySdk.CaptureException(ex);
            HasError = true;
            ErrorMessage = AppResources.Coms_LoadError;
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        IsLoading = true;
        try
        {
            var token = await tokenService.GetTokenAsync();
            if (string.IsNullOrEmpty(token)) return;
            // Authorization header now attached per-request by AuthHeaderHandler

            var ct = _cts.Token;
            var detail = await api.GetMemberByIdAsync(AuthService.CompanyId, _memberId, ct);
            if (!detail.IsSuccess || detail.Data is null)
            {
                await Toast.Make($"{AppResources.Coms_Error}{ApiErrorLocalizer.Localize(detail.Error)}").Show();
                return;
            }

            var d = detail.Data;
            var body = new UpdateMemberBody(
                FirstName: d.FirstName,
                LastName: d.LastName,
                Email: d.Email,
                ConsentSms: ConsentSms,
                ConsentEmail: ConsentEmail,
                ConsentViber: ConsentViber
            );

            var result = await api.UpdateMemberAsync(AuthService.CompanyId, _memberId, body);
            if (result.IsSuccess)
                await Toast.Make(AppResources.Coms_Saved).Show();
            else
                await Toast.Make($"{AppResources.Coms_Error}{ApiErrorLocalizer.Localize(result.Error)}").Show();
        }
        finally
        {
            IsLoading = false;
        }
    }
}
