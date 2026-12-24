using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;
using UdoWcl.MobileApp.Helpers;
using UdoWcl.MobileApp.Models;
using UdoWcl.MobileApp.Services;
using CommunityToolkit.Mvvm.Messaging;
using UdoWcl.MobileApp.Resources.Strings;

namespace UdoWcl.MobileApp.ViewModels;

public partial class FaqViewModel : ObservableObject
{
    private readonly UdoWclMobileApiClient _api;
    private readonly TokenService _tokenService;

    public FaqViewModel(UdoWclMobileApiClient api, TokenService tokenService)
    {
        _api = api;
        _tokenService = tokenService;
    }

    [ObservableProperty]
    private ObservableCollection<FaqItem> faqs = [];

    [ObservableProperty]
    private bool isBusy;

    [ObservableProperty]
    private bool hasError;

    [ObservableProperty]
    private string? errorMessage;

    [RelayCommand]
    public async Task LoadAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        HasError = false;
        ErrorMessage = null;
        try
        {
            var token = await _tokenService.GetTokenAsync();
            // Authorization header now attached per-request by AuthHeaderHandler

            var memberInfo = await _tokenService.GetMemberInfoAsync();
            if (memberInfo is null)
            {
                HasError = true;
                ErrorMessage = AppResources.Member_NotLoggedIn;
                return;
            }

            var result = await _api.GetFaqsAsync(memberInfo.CompanyId);
            if (!result.IsSuccess)
            {
                HasError = true;
                ErrorMessage = ApiErrorLocalizer.Localize(result.Error);
                return;
            }

            var items = (result.Data ?? new List<FaqItem>()).OrderBy(f => f.SortOrder).ToList();
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                Faqs = new ObservableCollection<FaqItem>(items);
            });
        }
        catch (Exception ex)
        {
            Sentry.SentrySdk.CaptureException(ex);
            HasError = true;
            ErrorMessage = UdoWcl.MobileApp.Resources.Strings.AppResources.ApiError_Generic;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void ToggleExpand(FaqItem item)
    {
        for (int i = 0; i < Faqs.Count; i++)
        {
            if (Faqs[i] == item)
                Faqs[i].IsExpanded = !Faqs[i].IsExpanded;
            else
                Faqs[i].IsExpanded = false;

            // force CollectionView to refresh each row
            Faqs[i] = Faqs[i];
        }
    }
}
