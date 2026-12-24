using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sentry;
using UdoWcl.MobileApp.Helpers;
using UdoWcl.MobileApp.Resources.Strings;
using UdoWcl.MobileApp.Services;

namespace UdoWcl.MobileApp.ViewModels;

public partial class CompleteProfileViewModel(
    UdoWclMobileApiClient api,
    TokenService tokenService) : ObservableObject
{
    private static readonly DateTime DefaultBirthDate = DateTime.Today.AddYears(-18);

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
    // -- Form fields -------------------------------------------------------
    [ObservableProperty] private string? firstName;
    [ObservableProperty] private string? lastName;
    [ObservableProperty] private string? email;
    [ObservableProperty] private DateTime birthDateValue = DefaultBirthDate;
    [ObservableProperty] private string? address;
    [ObservableProperty] private string? city;
    [ObservableProperty] private string? municipality;
    [ObservableProperty] private string? postCode;

    // -- Per-field errors --------------------------------------------------
    [ObservableProperty] private string? firstNameError;
    [ObservableProperty] private string? lastNameError;
    [ObservableProperty] private string? emailError;
    [ObservableProperty] private string? birthDateError;
    [ObservableProperty] private string? addressError;
    [ObservableProperty] private string? postCodeError;
    [ObservableProperty] private string? postCodeHint;

    public bool HasFirstNameError   => !string.IsNullOrEmpty(FirstNameError);
    public bool HasLastNameError    => !string.IsNullOrEmpty(LastNameError);
    public bool HasEmailError       => !string.IsNullOrEmpty(EmailError);
    public bool HasBirthDateError   => !string.IsNullOrEmpty(BirthDateError);
    public bool HasAddressError     => !string.IsNullOrEmpty(AddressError);
    public bool HasPostCodeError    => !string.IsNullOrEmpty(PostCodeError);
    public bool HasPostCodeHint     => !string.IsNullOrEmpty(PostCodeHint);

    partial void OnFirstNameErrorChanged(string? value)  => OnPropertyChanged(nameof(HasFirstNameError));
    partial void OnLastNameErrorChanged(string? value)   => OnPropertyChanged(nameof(HasLastNameError));
    partial void OnEmailErrorChanged(string? value)      => OnPropertyChanged(nameof(HasEmailError));
    partial void OnBirthDateErrorChanged(string? value)  => OnPropertyChanged(nameof(HasBirthDateError));
    partial void OnAddressErrorChanged(string? value)    => OnPropertyChanged(nameof(HasAddressError));
    partial void OnPostCodeErrorChanged(string? value)   => OnPropertyChanged(nameof(HasPostCodeError));
    partial void OnPostCodeHintChanged(string? value)    => OnPropertyChanged(nameof(HasPostCodeHint));

    partial void OnBirthDateValueChanged(DateTime value)
    {
        _ = value;
        if (_isLoadingMemberDetail) return;
        _hasBirthDateSelection = true;
        BirthDateError = null;
    }

    // -- Busy / global error -----------------------------------------------
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string? errorMessage;
    [ObservableProperty] private bool isLookingUpPostCode;

    private int _memberId;
    private CancellationTokenSource? _postCodeCts;
    private bool _isLoadingMemberDetail;
    private bool _hasBirthDateSelection;

    // -- Postcode live lookup ---------------------------------------------
    partial void OnPostCodeChanged(string? value)
    {
        PostCodeError = null;
        PostCodeHint  = null;

        CancelPostCodeLookup();

        if (value?.Length != 5 || !value.All(char.IsDigit))
        {
            if (value?.Length < 5) { City = null; Municipality = null; }
            return;
        }

        _ = LookupPostCodeAsync(value);
    }

    private void CancelPostCodeLookup()
    {
        try
        {
            _postCodeCts?.Cancel();
            _postCodeCts?.Dispose();
        }
        catch { }

        _postCodeCts = null;
        IsLookingUpPostCode = false;
    }

    private async Task LookupPostCodeAsync(string code)
    {
        var cts = new CancellationTokenSource();
        _postCodeCts = cts;
        IsLookingUpPostCode = true;
        try
        {
            var result = await api.LookupPostalCodeAsync(code, cts.Token);
            if (cts.IsCancellationRequested || !string.Equals(PostCode, code, StringComparison.Ordinal)) return;

            if (result.IsSuccess && result.Data is not null)
            {
                City         = result.Data.City;
                Municipality = result.Data.Municipality;
                PostCodeHint = $"{result.Data.Municipality} \u00B7 {result.Data.RegionalUnit} \u00B7 {result.Data.Region}";
                PostCodeError = null;
            }
            else
            {
                City = null;
                Municipality = null;
                PostCodeError = AppResources.CompleteProfile_PostCodeNotFound;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            try { SentrySdk.CaptureException(ex); } catch { }
        }
        finally
        {
            if (ReferenceEquals(_postCodeCts, cts))
                _postCodeCts = null;

            if (!cts.IsCancellationRequested && string.Equals(PostCode, code, StringComparison.Ordinal))
                IsLookingUpPostCode = false;

            cts.Dispose();
        }
    }

    // -- Load existing profile --------------------------------------------
    public async Task LoadAsync()
    {
        var member = await tokenService.GetMemberInfoAsync();
        if (member is null) return;
        _memberId = member.MemberId;

        var ct = _cts.Token;
        try
        {
            var detail = await api.GetMemberByIdAsync(AuthService.CompanyId, member.MemberId, ct);
            if (detail.IsSuccess && detail.Data is not null)
            {
                _isLoadingMemberDetail = true;
                try
                {
                    FirstName = detail.Data.FirstName;
                    LastName  = detail.Data.LastName;
                    Email     = detail.Data.Email;
                    Address   = detail.Data.Address;
                    PostCode  = detail.Data.PostCode;
                    City      = detail.Data.City;

                    if (detail.Data.BirthDate.HasValue)
                    {
                        BirthDateValue = detail.Data.BirthDate.Value.Date;
                        _hasBirthDateSelection = true;
                    }
                    else
                    {
                        BirthDateValue = DefaultBirthDate;
                        _hasBirthDateSelection = false;
                    }
                }
                finally
                {
                    _isLoadingMemberDetail = false;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Navigation cancelled the load — not an error.
        }
    }

    // -- Validate ---------------------------------------------------------
    private bool Validate()
    {
        FirstNameError = string.IsNullOrWhiteSpace(FirstName)
            ? AppResources.CompleteProfile_FirstNameRequired : null;
        LastNameError  = string.IsNullOrWhiteSpace(LastName)
            ? AppResources.CompleteProfile_LastNameRequired : null;
        EmailError     = string.IsNullOrWhiteSpace(Email)
            ? AppResources.CompleteProfile_EmailRequired : null;
        AddressError   = string.IsNullOrWhiteSpace(Address)
            ? AppResources.CompleteProfile_AddressRequired : null;
        PostCodeError  = string.IsNullOrWhiteSpace(PostCode)
            ? AppResources.CompleteProfile_PostCodeRequired : PostCodeError;

        var minDob = DateTime.Today.AddYears(-120);
        var maxDob = DateTime.Today.AddYears(-16);
        var birthDate = BirthDateValue.Date;
        BirthDateError = !_hasBirthDateSelection || birthDate < minDob || birthDate > maxDob
            ? AppResources.CompleteProfile_BirthDateInvalid : null;

        return !HasFirstNameError && !HasLastNameError && !HasEmailError
            && !HasBirthDateError && !HasAddressError && !HasPostCodeError;
    }

    // -- Save -------------------------------------------------------------
    [RelayCommand]
    private async Task SaveAsync()
    {
        if (!Validate()) return;

        var token = await tokenService.GetTokenAsync();
        if (string.IsNullOrEmpty(token))
        {
            ErrorMessage = AppResources.Session_Expired;
            return;
        }
        // Authorization header now attached per-request by AuthHeaderHandler

        if (_memberId == 0)
        {
            var memberInfo = await tokenService.GetMemberInfoAsync();
            if (memberInfo is null) { ErrorMessage = AppResources.Session_Expired; return; }
            _memberId = memberInfo.MemberId;
        }

        IsBusy = true;
        ErrorMessage = null;
        try
        {
            DateTime? birthDateToSave = _hasBirthDateSelection ? BirthDateValue.Date : null;
            var result = await api.UpdateMemberAsync(AuthService.CompanyId, _memberId,
                new UpdateMemberBody(FirstName, LastName, Email,
                    birthDateToSave, Address, City, PostCode));

            if (!result.IsSuccess)
            {
                ErrorMessage = ApiErrorLocalizer.Localize(result.Error);
                return;
            }

            var cached = await tokenService.GetMemberInfoAsync();
            if (cached is not null)
            {
                await tokenService.SetMemberInfoAsync(cached with
                {
                    FirstName = FirstName,
                    LastName  = LastName
                });
            }

            await Shell.Current.GoToAsync("..");
        }
        finally { IsBusy = false; }
    }
}
