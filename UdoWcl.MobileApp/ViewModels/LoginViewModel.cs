using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sentry;
using UdoWcl.MobileApp.Helpers;
using UdoWcl.MobileApp.Resources.Strings;
using UdoWcl.MobileApp.Services;

namespace UdoWcl.MobileApp.ViewModels;

public enum LoginStep { Mobile, Otp, Register, MarketingConsent }

public partial class LoginViewModel(
    AuthService authService,
    UdoWclMobileApiClient api,
    CatalogWarmupService catalogWarmup) : ObservableObject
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
    [ObservableProperty] private LoginStep currentStep = LoginStep.Mobile;
    [ObservableProperty] private string mobileNumber = string.Empty;
    [ObservableProperty] private string otpCode = string.Empty;

    [ObservableProperty] private string? firstName;
    [ObservableProperty] private string? lastName;
    [ObservableProperty] private string? email;
    [ObservableProperty] private DateTime? dateOfBirth = DateTime.Today.AddYears(-30);
    [ObservableProperty] private string? address;
    [ObservableProperty] private string? postCode;
    [ObservableProperty] private string? city;
    [ObservableProperty] private string? municipality;

    [ObservableProperty] private string? firstNameError;
    [ObservableProperty] private string? lastNameError;
    [ObservableProperty] private string? emailError;
    [ObservableProperty] private string? dateOfBirthError;
    [ObservableProperty] private string? addressError;
    [ObservableProperty] private string? postCodeError;
    [ObservableProperty] private string? postCodeHint;

    public bool HasFirstNameError    => !string.IsNullOrEmpty(FirstNameError);
    public bool HasLastNameError     => !string.IsNullOrEmpty(LastNameError);
    public bool HasEmailError        => !string.IsNullOrEmpty(EmailError);
    public bool HasDateOfBirthError  => !string.IsNullOrEmpty(DateOfBirthError);
    public bool HasAddressError      => !string.IsNullOrEmpty(AddressError);
    public bool HasPostCodeError     => !string.IsNullOrEmpty(PostCodeError);
    public bool HasPostCodeHint      => !string.IsNullOrEmpty(PostCodeHint);
    public bool CityIsReadOnly       => !string.IsNullOrEmpty(City);

    partial void OnFirstNameErrorChanged(string? value)   => OnPropertyChanged(nameof(HasFirstNameError));
    partial void OnLastNameErrorChanged(string? value)    => OnPropertyChanged(nameof(HasLastNameError));
    partial void OnEmailErrorChanged(string? value)       => OnPropertyChanged(nameof(HasEmailError));
    partial void OnDateOfBirthErrorChanged(string? value) => OnPropertyChanged(nameof(HasDateOfBirthError));
    partial void OnAddressErrorChanged(string? value)     => OnPropertyChanged(nameof(HasAddressError));
    partial void OnPostCodeErrorChanged(string? value)    => OnPropertyChanged(nameof(HasPostCodeError));
    partial void OnPostCodeHintChanged(string? value)     => OnPropertyChanged(nameof(HasPostCodeHint));
    partial void OnCityChanged(string? value)             => OnPropertyChanged(nameof(CityIsReadOnly));

    [ObservableProperty] private bool consentMarketing;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string? errorMessage;
    [ObservableProperty] private bool isMobileStep = true;
    [ObservableProperty] private bool isOtpStep;
    [ObservableProperty] private bool isRegisterStep;
    [ObservableProperty] private bool isMarketingConsentStep;
    [ObservableProperty] private string countdownText = string.Empty;
    [ObservableProperty] private bool isLookingUpPostCode;
    // Surfaces an in-place "resend code" affordance on the Register / MarketingConsent
    // steps when the OTP consumed at final submission turned out to be expired/invalid
    // (e.g. the user spent longer than 5 minutes filling in the form). Without this, the
    // only recovery was GoBackToMobile, which is not an obviously discoverable path from
    // deep in the registration form.
    [ObservableProperty] private bool isOtpExpiredDuringRegistration;

    private string _otpPurpose = "MemberRegister";
    private CancellationTokenSource? _countdownCts;
    private CancellationTokenSource? _postCodeCts;
    // Set when the OTP step was re-entered from Register/MarketingConsent to get a fresh
    // code (rather than from the initial Mobile step). On successful verification we
    // return here instead of always landing back on the bare Register step, so form data
    // already entered for MarketingConsent isn't lost either.
    private LoginStep? _reverifyReturnStep;

    // Bridge for DatePicker which requires non-nullable DateTime
    public DateTime DateOfBirthDisplay
    {
        get => DateOfBirth ?? DateTime.Today.AddYears(-30);
        set { DateOfBirth = value; OnPropertyChanged(); }
    }

    public string OtpChar0 => OtpCode.Length > 0 ? OtpCode[0].ToString() : OtpCode.Length == 0 ? "\u00B7" : string.Empty;
    public string OtpChar1 => OtpCode.Length > 1 ? OtpCode[1].ToString() : OtpCode.Length == 1 ? "\u00B7" : string.Empty;
    public string OtpChar2 => OtpCode.Length > 2 ? OtpCode[2].ToString() : OtpCode.Length == 2 ? "\u00B7" : string.Empty;
    public string OtpChar3 => OtpCode.Length > 3 ? OtpCode[3].ToString() : OtpCode.Length == 3 ? "\u00B7" : string.Empty;
    public string OtpChar4 => OtpCode.Length > 4 ? OtpCode[4].ToString() : OtpCode.Length == 4 ? "\u00B7" : string.Empty;
    public string OtpChar5 => OtpCode.Length > 5 ? OtpCode[5].ToString() : OtpCode.Length == 5 ? "\u00B7" : string.Empty;

    partial void OnOtpCodeChanged(string value)
    {
        OnPropertyChanged(nameof(OtpChar0));
        OnPropertyChanged(nameof(OtpChar1));
        OnPropertyChanged(nameof(OtpChar2));
        OnPropertyChanged(nameof(OtpChar3));
        OnPropertyChanged(nameof(OtpChar4));
        OnPropertyChanged(nameof(OtpChar5));
        if (value.Length == 6 && !IsBusy)
            VerifyOtpCommand.Execute(null);
    }

    partial void OnPostCodeChanged(string? value)
    {
        PostCodeError = null;
        PostCodeHint  = null;
        if (value?.Length != 5 || !value.All(char.IsDigit))
        {
            if (value?.Length < 5) { City = null; Municipality = null; }
            return;
        }
        _ = LookupPostCodeAsync(value);
    }

    private async Task LookupPostCodeAsync(string code)
    {
        try
        {
            _postCodeCts?.Cancel();
            _postCodeCts?.Dispose();
        }
        catch { }
        _postCodeCts = new CancellationTokenSource();
        var cts = _postCodeCts;
        IsLookingUpPostCode = true;
        try
        {
            var result = await api.LookupPostalCodeAsync(code, cts.Token);
            if (cts.IsCancellationRequested) return;
            if (result.IsSuccess && result.Data is not null)
            {
                City = result.Data.City;
                Municipality = result.Data.Municipality;
                PostCodeHint = $"{result.Data.Municipality} \u00B7 {result.Data.RegionalUnit} \u00B7 {result.Data.Region}";
                PostCodeError = null;
            }
            else
            {
                City = null;
                Municipality = null;
                PostCodeError = "\u039F \u03C4\u03B1\u03C7\u03C5\u03B4\u03C1\u03BF\u03BC\u03B9\u03BA\u03CC\u03C2 \u03BA\u03CE\u03B4\u03B9\u03BA\u03B1\u03C2 \u03B4\u03B5\u03BD \u03B2\u03C1\u03AD\u03B8\u03B7\u03BA\u03B5.";
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            try { SentrySdk.CaptureException(ex); } catch { }
        }
        finally { if (!cts.IsCancellationRequested) IsLookingUpPostCode = false; }
    }

    private bool ValidateRegisterFields()
    {
        var valid = true;

        if (string.IsNullOrWhiteSpace(FirstName))
        { FirstNameError = "\u03A4\u03BF \u03CC\u03BD\u03BF\u03BC\u03B1 \u03B5\u03AF\u03BD\u03B1\u03B9 \u03C5\u03C0\u03BF\u03C7\u03C1\u03B5\u03C9\u03C4\u03B9\u03BA\u03CC."; valid = false; }
        else FirstNameError = null;

        if (string.IsNullOrWhiteSpace(LastName))
        { LastNameError = "\u03A4\u03BF \u03B5\u03C0\u03CE\u03BD\u03C5\u03BC\u03BF \u03B5\u03AF\u03BD\u03B1\u03B9 \u03C5\u03C0\u03BF\u03C7\u03C1\u03B5\u03C9\u03C4\u03B9\u03BA\u03CC."; valid = false; }
        else LastNameError = null;

        if (string.IsNullOrWhiteSpace(Email))
        { EmailError = "\u03A4\u03BF email \u03B5\u03AF\u03BD\u03B1\u03B9 \u03C5\u03C0\u03BF\u03C7\u03C1\u03B5\u03C9\u03C4\u03B9\u03BA\u03CC."; valid = false; }
        else if (!IsValidEmail(Email))
        { EmailError = "\u0395\u03B9\u03C3\u03AC\u03B3\u03B5\u03C4\u03B5 \u03AD\u03B3\u03BA\u03C5\u03C1\u03BF email."; valid = false; }
        else EmailError = null;

        if (DateOfBirth is null || DateOfBirth.Value > DateTime.Today.AddYears(-16))
        { DateOfBirthError = "\u03A0\u03C1\u03AD\u03C0\u03B5\u03B9 \u03BD\u03B1 \u03B5\u03AF\u03C3\u03C4\u03B5 \u03C4\u03BF\u03C5\u03BB\u03AC\u03C7\u03B9\u03C3\u03C4\u03BF\u03BD 16 \u03B5\u03C4\u03CE\u03BD."; valid = false; }
        else DateOfBirthError = null;

        if (string.IsNullOrWhiteSpace(Address))
        { AddressError = "\u0397 \u03B4\u03B9\u03B5\u03CD\u03B8\u03C5\u03BD\u03C3\u03B7 \u03B5\u03AF\u03BD\u03B1\u03B9 \u03C5\u03C0\u03BF\u03C7\u03C1\u03B5\u03C9\u03C4\u03B9\u03BA\u03AE."; valid = false; }
        else AddressError = null;

        if (string.IsNullOrWhiteSpace(PostCode))
        { PostCodeError = "\u039f \u03c4\u03b1\u03c7\u03c5\u03b4\u03c1\u03bf\u03bc\u03b9\u03ba\u03cc\u03c2 \u03ba\u03ce\u03b4\u03b9\u03ba\u03b1\u03c2 \u03b5\u03af\u03bd\u03b1\u03b9 \u03c5\u03c0\u03bf\u03c7\u03c1\u03b5\u03c9\u03c4\u03b9\u03ba\u03cc\u03c2."; valid = false; }
        else if (PostCode.Length != 5 || !PostCode.All(char.IsDigit))
        { PostCodeError = "\u0395\u03b9\u03c3\u03ac\u03b3\u03b5\u03c4\u03b5 \u03ad\u03b3\u03ba\u03c5\u03c1\u03bf \u03c4\u03b1\u03c7\u03c5\u03b4\u03c1\u03bf\u03bc\u03b9\u03ba\u03cc \u03ba\u03ce\u03b4\u03b9\u03ba\u03b1 (5 \u03c8\u03b7\u03c6\u03af\u03b1)."; valid = false; }
        else PostCodeError = null;

        return valid;
    }

    private static bool IsValidEmail(string email)
    {
        try { _ = new System.Net.Mail.MailAddress(email); return true; }
        catch { return false; }
    }

    [RelayCommand]
    private void ToggleConsentMarketing() => ConsentMarketing = !ConsentMarketing;

    [RelayCommand]
    private async Task SendOtpAsync()
    {
        if (string.IsNullOrWhiteSpace(MobileNumber) || MobileNumber.Length != 10 || !MobileNumber.StartsWith("69"))
        { ErrorMessage = AppResources.Login_InvalidMobile; return; }
        IsBusy = true;
        ErrorMessage = null;
        try
        {
            var (success, error, purpose) = await authService.SendOtpAsync(MobileNumber);
            if (!success) { ErrorMessage = ApiErrorLocalizer.Localize(error); return; }
            _otpPurpose = purpose;
            CurrentStep = LoginStep.Otp;
            IsMobileStep = false;
            IsOtpStep = true;
            StartCountdown();
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task VerifyOtpAsync()
    {
        if (OtpCode.Length < 4) { ErrorMessage = AppResources.Login_InvalidOtp; return; }
        IsBusy = true;
        ErrorMessage = null;
        try
        {
            var (success, error, isNew) = await authService.VerifyOtpAndLoginAsync(MobileNumber, OtpCode, _otpPurpose);
            if (!success) { ErrorMessage = ApiErrorLocalizer.Localize(error); return; }
            if (isNew)
            {
                var returnStep = _reverifyReturnStep;
                _reverifyReturnStep = null;
                IsOtpStep = false;
                if (returnStep == LoginStep.MarketingConsent)
                {
                    CurrentStep = LoginStep.MarketingConsent;
                    IsMarketingConsentStep = true;
                }
                else
                {
                    CurrentStep = LoginStep.Register;
                    IsRegisterStep = true;
                }
                IsOtpExpiredDuringRegistration = false;
                return;
            }
            _countdownCts?.Cancel();
            catalogWarmup.WarmInBackground();
            await Shell.Current.GoToAsync("//home");
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task RegisterAsync()
    {
        if (!ValidateRegisterFields()) return;
        if (!ConsentMarketing)
        {
            CurrentStep = LoginStep.MarketingConsent;
            IsRegisterStep = false;
            IsMarketingConsentStep = true;
            ErrorMessage = null;
            return;
        }
        await DoRegisterAsync();
    }

    [RelayCommand]
    private async Task CompleteRegistrationAsync() => await DoRegisterAsync();

    [RelayCommand]
    private void GoBackToRegister()
    {
        CurrentStep = LoginStep.Register;
        IsMarketingConsentStep = false;
        IsRegisterStep = true;
        ErrorMessage = null;
        IsOtpExpiredDuringRegistration = false;
    }

    private async Task DoRegisterAsync()
    {
        IsBusy = true;
        ErrorMessage = null;
        try
        {
            var (success, error) = await authService.RegisterAndLoginAsync(
                MobileNumber, OtpCode, FirstName, LastName, Email,
                DateOfBirth, Address, City, PostCode, ConsentMarketing);
            if (!success)
            {
                ErrorMessage = ApiErrorLocalizer.Localize(error);
                // The OTP is only ever consumed server-side, atomically, at this final
                // submission (see AuthService.ConsumeOtpAsync). If it reports expired/invalid
                // here, all previously entered form data is preserved - only a fresh code is
                // needed - so surface a resend affordance instead of forcing the user back to
                // the Mobile step to notice the recovery path themselves.
                IsOtpExpiredDuringRegistration = IsOtpExpiredError(error);
                return;
            }
            IsOtpExpiredDuringRegistration = false;
            catalogWarmup.WarmInBackground();
            await Shell.Current.GoToAsync("//home");
        }
        finally { IsBusy = false; }
    }

    private static bool IsOtpExpiredError(string? error) =>
        error is "InvalidOrExpiredOtp" or "InvalidOtp";

    [RelayCommand]
    private async Task ReverifyOtpForRegistrationAsync()
    {
        // Requests a brand-new OTP for the same mobile/purpose without discarding any
        // registration data already typed in, then routes through the normal OTP step so
        // the fresh code still gets consumed atomically server-side at final submission
        // (never trusted client-side here).
        IsBusy = true;
        ErrorMessage = null;
        try
        {
            var (success, error, purpose) = await authService.SendOtpAsync(MobileNumber);
            if (!success) { ErrorMessage = ApiErrorLocalizer.Localize(error); return; }
            _otpPurpose = purpose;
            _reverifyReturnStep = CurrentStep;
            OtpCode = string.Empty;
            IsOtpExpiredDuringRegistration = false;
            CurrentStep = LoginStep.Otp;
            IsRegisterStep = false;
            IsMarketingConsentStep = false;
            IsOtpStep = true;
            StartCountdown();
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private void GoBackToMobile()
    {
        CurrentStep = LoginStep.Mobile;
        IsMobileStep = true;
        IsOtpStep = false;
        IsRegisterStep = false;
        IsMarketingConsentStep = false;
        OtpCode = string.Empty;
        ErrorMessage = null;
        _otpPurpose = "MemberRegister";
        _reverifyReturnStep = null;
        IsOtpExpiredDuringRegistration = false;
        _countdownCts?.Cancel();
    }

    [RelayCommand]
    private async Task ResendOtpAsync()
    {
        IsBusy = true;
        ErrorMessage = null;
        try
        {
            var (success, error, purpose) = await authService.SendOtpAsync(MobileNumber);
            if (!success) { ErrorMessage = ApiErrorLocalizer.Localize(error); return; }
            _otpPurpose = purpose;
            OtpCode = string.Empty;
            StartCountdown();
        }
        finally { IsBusy = false; }
    }

    private void StartCountdown()
    {
        try
        {
            _countdownCts?.Cancel();
            _countdownCts?.Dispose();
        }
        catch { }
        _countdownCts = new CancellationTokenSource();
        var token = _countdownCts.Token;
        Task.Run(async () =>
        {
            for (int i = 60; i >= 0 && !token.IsCancellationRequested; i--)
            {
                int ic = i;
                MainThread.BeginInvokeOnMainThread(() => CountdownText = ic > 0
                    ? $"\u0395\u03C0\u03B1\u03BD\u03B1\u03C0\u03BF\u03C3\u03C4\u03BF\u03BB\u03AE \u03C3\u03B5 {ic}s"
                    : "\u0395\u03C0\u03B1\u03BD\u03B1\u03C0\u03BF\u03C3\u03C4\u03BF\u03BB\u03AE");
                await Task.Delay(1000, token).ContinueWith(_ => { });
            }
        }, token);
    }
}