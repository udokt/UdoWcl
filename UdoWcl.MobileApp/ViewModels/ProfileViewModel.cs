using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UdoWcl.MobileApp.Helpers;
using UdoWcl.MobileApp.Services;

namespace UdoWcl.MobileApp.ViewModels;

public partial class ProfileViewModel(
    UdoWclMobileApiClient api,
    TokenService tokenService,
    SessionService sessionService,
    LocalizationService localizationService,
    ThemeService themeService,
    AppShell appShell) : ObservableObject, IDisposable
{
    private System.Threading.CancellationTokenSource _cts = new();
    private bool _localizationSubscribed;
    private System.ComponentModel.PropertyChangedEventHandler? _localizationChangedHandler;
    public void CancelLoad()
    {
        // Symmetric with LoadAsync's subscribe: unsubscribe the app-lifetime localization
        // publisher so a cached (or recreated) Profile VM never accumulates handlers — the
        // publisher outlives this VM, so a leaked handler keeps the whole VM rooted.
        if (_localizationChangedHandler is not null)
        {
            Helpers.LocalizationResourceManager.Instance.PropertyChanged -= _localizationChangedHandler;
            _localizationChangedHandler = null;
            _localizationSubscribed = false;
        }

        // Cancel + dispose the in-flight source, then arm a fresh one. Shell caches this tab
        // page, so the next appearance reuses this VM and must find a live token source — the
        // original crash came from Dispose() leaving _cts disposed without this replacement.
        try
        {
            _cts.Cancel();
            _cts.Dispose();
        }
        catch (ObjectDisposedException) { }
        _cts = new System.Threading.CancellationTokenSource();
    }
    [ObservableProperty] private string mobileNumber = string.Empty;
    [ObservableProperty] private string? firstName;
    [ObservableProperty] private string? lastName;
    [ObservableProperty] private string? email;

    public string Initials
    {
        get
        {
            var f = string.IsNullOrWhiteSpace(FirstName) ? null : FirstName.Trim()[0].ToString().ToUpper();
            var l = string.IsNullOrWhiteSpace(LastName)  ? null : LastName.Trim()[0].ToString().ToUpper();
            if (f is not null && l is not null) return f + l;
            if (f is not null) return f;
            if (!string.IsNullOrWhiteSpace(MobileNumber)) return MobileNumber[^1..]; // last digit fallback
            return "?";
        }
    }
    [ObservableProperty] private int totalPoints;
    [ObservableProperty] private int lifetimePoints;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private bool isDarkMode;
    [ObservableProperty] private bool profileCompleted = true; // default true to avoid flash

    public string[] LanguageNames => LocalizationService.SupportedNames;

    private int _selectedLanguageIndex = -1;
    public int SelectedLanguageIndex
    {
        get => _selectedLanguageIndex;
        set
        {
            if (SetProperty(ref _selectedLanguageIndex, value) && value >= 0)
                ChangeLanguage(value);
        }
    }

    private void ChangeLanguage(int index)
    {
        var code = LocalizationService.SupportedCodes[index];
        if (code == localizationService.CurrentCode) return;

        localizationService.SetLanguage(code);
        OnPropertyChanged(nameof(LanguageNames));

        // Recreate the current window content so already-built pages and view-model
        // strings pick up the new culture immediately, without killing the process.
        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (Application.Current?.Windows is not { Count: > 0 } windows)
                return;

            appShell.ApplyTabTitles();
            windows[0].Page = appShell;
            _ = appShell.GoToAsync("//profile");
        });
    }

    public async Task LoadAsync()
    {
        if (!_localizationSubscribed)
        {
            _localizationSubscribed = true;
            // Keeps the picker's language display names (e.g. "Ελληνικά"/"English") in sync
            // with culture changes, just like {loc:Translate} bindings do elsewhere.
            _localizationChangedHandler = (_, _) => OnPropertyChanged(nameof(LanguageNames));
            Helpers.LocalizationResourceManager.Instance.PropertyChanged += _localizationChangedHandler;
        }

        var ct = _cts.Token;
        IsBusy = true;
        try
        {
            // Sync language picker to current setting
            var currentCode = localizationService.CurrentCode;
            var idx = Array.IndexOf(LocalizationService.SupportedCodes, currentCode);
            _selectedLanguageIndex = idx >= 0 ? idx : 0;
            OnPropertyChanged(nameof(SelectedLanguageIndex));

            // Sync dark mode toggle
            IsDarkMode = themeService.CurrentTheme == AppTheme.Dark;

            var member = await tokenService.GetMemberInfoAsync();
            ct.ThrowIfCancellationRequested();
            if (member is null) return;

            MobileNumber = member.MobileNumber;
            FirstName = member.FirstName;
            LastName = member.LastName;
            OnPropertyChanged(nameof(Initials));
            TotalPoints = member.TotalUsablePoints;

            var token = await tokenService.GetTokenAsync();
            ct.ThrowIfCancellationRequested();
            // Authorization header now attached per-request by AuthHeaderHandler

            var detail = await api.GetMemberByIdAsync(AuthService.CompanyId, member.MemberId, ct);
            if (detail.IsSuccess && detail.Data is not null)
            {
                FirstName = detail.Data.FirstName;
                LastName = detail.Data.LastName;
                OnPropertyChanged(nameof(Initials));
                Email = detail.Data.Email;
                TotalPoints = detail.Data.TotalUsablePoints;
                LifetimePoints = detail.Data.LifeTimePoints;
                ProfileCompleted = detail.Data.ProfileCompleted;
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            // Navigation cancelled the load — not an error. A disposed source can
            // surface as ObjectDisposedException instead of OperationCanceledException.
        }
        finally { IsBusy = false; }
    }

    partial void OnIsDarkModeChanged(bool value)
    {
        themeService.SetTheme(value ? AppTheme.Dark : AppTheme.Light);
    }

    [RelayCommand]
    private Task LogoutAsync() => sessionService.SignOutAsync();

    [RelayCommand]
    private static Task GoToCompleteProfileAsync() =>
        Shell.Current.GoToAsync(nameof(Pages.CompleteProfilePage));

    [RelayCommand]
    private static Task GoToTransactionsAsync() =>
        Shell.Current.GoToAsync(nameof(Pages.TransactionsPage));

    [RelayCommand]
    private static Task OpenTermsAsync() =>
        Launcher.OpenAsync("https://udo.gr/Home/Terms");

    [RelayCommand]
    private static Task GoToFaqAsync() =>
        Shell.Current.GoToAsync(nameof(Pages.FaqPage));


    [RelayCommand]
    private static Task GoToComsOptionsAsync() =>
        Shell.Current.GoToAsync(nameof(Pages.ComsOptionsPage));

    [RelayCommand]
    private static Task GoToDeleteAccountAsync() =>
        Shell.Current.GoToAsync(nameof(Pages.DeleteAccountPage));

    /// <summary>
    /// Final-safety teardown. The Profile tab is normally cached by Shell and kept for the
    /// app lifetime, so <see cref="CancelLoad"/> (on every disappear) is what actually
    /// unsubscribes the localization publisher; this is an idempotent net for a real teardown.
    /// </summary>
    public void Dispose()
    {
        CancelLoad();
        _cts.Dispose();
        GC.SuppressFinalize(this);
    }
}
