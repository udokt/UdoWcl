using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UdoWcl.MobileApp.Helpers;
using UdoWcl.MobileApp.Resources.Strings;
using UdoWcl.MobileApp.Services;

namespace UdoWcl.MobileApp.ViewModels;

public partial class ScanViewModel(
    IScanApi api,
    ITokenService tokenService,
    IScanNavigation navigation,
    IExceptionReporter reporter) : ObservableObject
{
    /// <summary>
    /// Sent only to clients that opt in via <c>SupportsPendingState</c>: AADE has not received
    /// the receipt yet and the server will credit it automatically once it does.
    /// </summary>
    public const string ReceiptPendingAadeCode = "ReceiptPendingAade";
    // Page-disappear cancels only the special-offer lookups. The scan POST is not
    // tied to this token: the server may already have saved the receipt.
    private CancellationTokenSource _followUpCts = new();
    private readonly object _followUpGate = new();
    private readonly object _ui = new();
    private readonly object _attemptsGate = new();
    private readonly SemaphoreSlim _pointsGate = new(1, 1);
    private readonly Dictionary<string, ScanAttempt> _attempts = new(StringComparer.Ordinal);

    // Same receipt, re-scanned after leaving the tab, must replay the original key.
    // Not persisted: a process restart is a new attempt.
    private static readonly TimeSpan IdempotencyKeyTtl = TimeSpan.FromMinutes(15);
    private const int MaxRememberedPayloads = 8;

    private int _generation;
    private bool _processing;

    /// <summary>
    /// Called when the scan tab disappears. Does not cancel an in-flight scan POST.
    /// </summary>
    public void CancelLoad() => CancelFollowUps();

    private void CancelFollowUps()
    {
        lock (_followUpGate)
        {
            try
            {
                _followUpCts.Cancel();
                _followUpCts.Dispose();
            }
            catch { }
            _followUpCts = new CancellationTokenSource();
        }
    }

    private CancellationToken FollowUpToken()
    {
        lock (_followUpGate)
            return _followUpCts.Token;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCamera))]
    private bool isDetecting = true;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCamera))]
    private bool isCameraPermissionDenied;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCamera))]
    private bool isBusy;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCamera))]
    private bool showResult;

    public bool ShowCamera => !showResult && !isCameraPermissionDenied;
    [ObservableProperty] private bool scanSuccess;
    [ObservableProperty] private bool isPending;
    [ObservableProperty] private string resultTitle = string.Empty;
    [ObservableProperty] private string resultMessage = string.Empty;
    [ObservableProperty] private int pointsAwarded;
    [ObservableProperty] private bool torchOn;
    [ObservableProperty] private double zoomFactor = 0.2;

    /// <summary>
    /// Cycle unlocked by the receipt just scanned, or null. The forecourt is the highest-value
    /// moment to surface it — the member is still at the store where it must be used.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSpecialOffer))]
    [NotifyPropertyChangedFor(nameof(SpecialOfferHeadline))]
    private SpecialOfferCycleResult? specialOfferCycle;

    public bool HasSpecialOffer => SpecialOfferCycle is not null;

    /// <summary>
    /// "You almost qualified" teaser shown after a successful scan that did not unlock a cycle.
    /// The forecourt is the ideal nudge moment — the member can still top up to cross the line.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNearMiss))]
    [NotifyPropertyChangedFor(nameof(NearMissProgressText))]
    private SpecialOfferNearMissResult? nearMiss;

    public bool HasNearMiss => NearMiss is not null;

    public string? NearMissProgressText => NearMiss is null
        ? null
        : SpecialOfferTextFormatter.FormatNearMiss(NearMiss.TriggerType, NearMiss.Shortfall,
            NearMiss.ProductName, NearMiss.CashPrice);

    public string SpecialOfferHeadline
    {
        get
        {
            var options = SpecialOfferCycle?.Options;
            if (options is null || options.Count == 0) return string.Empty;
            return options.Count == 1
                ? options[0].ProductName
                : string.Format(AppResources.SpecialOffer_OptionsCount, options.Count);
        }
    }

    [RelayCommand]
    private async Task OpenSpecialOfferAsync()
    {
        if (SpecialOfferCycle is null) return;
        await navigation.OpenSpecialOfferAsync(SpecialOfferCycle);
    }

    [RelayCommand]
    private Task ViewPendingAsync() => navigation.OpenTransactionsAsync();

    public async Task ProcessBarcodeAsync(string url)
    {
        int generation;
        lock (_ui)
        {
            if (_processing || string.IsNullOrWhiteSpace(url)) return;
            _processing = true;
            generation = _generation;
            IsDetecting = false;
            IsBusy = true;
        }

        try
        {
            var outcome = await ScanCoreAsync(url, generation);
            lock (_ui)
            {
                if (generation != _generation || outcome is null) return;
                PointsAwarded = outcome.PointsAwarded;
                ResultTitle = outcome.Title;
                ResultMessage = outcome.Message;
                ScanSuccess = outcome.Kind == ScanResultKind.Success;
                IsPending = outcome.Kind == ScanResultKind.Pending;
                SpecialOfferCycle = outcome.Cycle;
                NearMiss = outcome.NearMiss;
                ShowResult = true;
            }
        }
        catch (Exception ex)
        {
            lock (_ui)
            {
                if (generation != _generation) return;
                reporter.Capture(ex);
                ShowError(AppResources.ApiError_Generic);
                ShowResult = true;
            }
        }
        finally
        {
            lock (_ui)
            {
                // A newer ScanAgain owns the screen. Do not clear its busy flag or
                // re-enable detection out from under the attempt that replaced us.
                if (generation == _generation)
                {
                    IsBusy = false;
                    if (!ShowResult)
                    {
                        _processing = false;
                        IsDetecting = true;
                    }
                }
            }
        }
    }

    private async Task<ScanOutcome?> ScanCoreAsync(string url, int generation)
    {
        var followUpCt = FollowUpToken();
        var token = await tokenService.GetTokenAsync();
        if (IsStale(generation)) return null;

        if (string.IsNullOrEmpty(token))
            return Error(AppResources.Scan_NoSession);

        var member = await tokenService.GetMemberInfoAsync();
        if (IsStale(generation)) return null;
        if (member is null)
            return Error(AppResources.Scan_NoAccount);

        var attempt = GetOrCreateAttempt(url);
        // None: leaving the tab must not abort a POST the server may already be committing.
        var result = await api.ScanReceiptAsync(
            AuthService.CompanyId, url, member.MobileNumber, attempt.Key, CancellationToken.None);

        if (result.IsSuccess && result.Data is not null)
            await ApplyPointsOnceAsync(attempt, result.Data.PointsAwarded);

        // ScanAgain (including the one OnAppearing fires on return) bumped the generation.
        // Keep the credited points and the key, but do not paint over the reset screen.
        if (IsStale(generation)) return null;

        if (result.IsSuccess && result.Data is not null)
        {
            var cycle = await TryLoadCycleAsync(followUpCt);
            if (IsStale(generation)) return null;

            var miss = cycle is null ? await TryLoadNearMissAsync(followUpCt) : null;
            if (IsStale(generation)) return null;

            return new ScanOutcome(
                ScanResultKind.Success,
                AppResources.Scan_SuccessTitle,
                Format(AppResources.Scan_SuccessMessage, result.Data.PointsAwarded, result.Data.TotalValue.ToString("F2")),
                result.Data.PointsAwarded,
                cycle,
                miss);
        }

        if (result.Error == ReceiptPendingAadeCode)
            return new ScanOutcome(
                ScanResultKind.Pending, AppResources.Scan_PendingTitle, AppResources.Scan_PendingMessage, 0, null, null);

        return Error(ApiErrorLocalizer.Localize(result.Error));
    }

    private async Task ApplyPointsOnceAsync(ScanAttempt attempt, int points)
    {
        await _pointsGate.WaitAsync();
        try
        {
            if (attempt.PointsApplied) return;
            var latest = await tokenService.GetMemberInfoAsync();
            if (latest is null) return;
            await tokenService.SetMemberInfoAsync(latest with
            {
                TotalUsablePoints = latest.TotalUsablePoints + points
            });
            attempt.PointsApplied = true;
        }
        finally
        {
            _pointsGate.Release();
        }
    }

    private async Task<SpecialOfferCycleResult?> TryLoadCycleAsync(CancellationToken ct)
    {
        try
        {
            var cycles = await api.GetMyOpenSpecialOfferCyclesAsync(AuthService.CompanyId, ct);
            return cycles.IsSuccess ? cycles.Data?.FirstOrDefault() : null;
        }
        catch
        {
            return null;
        }
    }

    private async Task<SpecialOfferNearMissResult?> TryLoadNearMissAsync(CancellationToken ct)
    {
        try
        {
            var teasers = await api.GetSpecialOfferNearMissAsync(AuthService.CompanyId, ct);
            return teasers.IsSuccess ? teasers.Data?.FirstOrDefault() : null;
        }
        catch
        {
            return null;
        }
    }

    private ScanAttempt GetOrCreateAttempt(string payload)
    {
        lock (_attemptsGate)
        {
            var now = DateTime.UtcNow;
            List<string>? expired = null;
            foreach (var pair in _attempts)
            {
                if (now - pair.Value.StoredAtUtc > IdempotencyKeyTtl)
                    (expired ??= []).Add(pair.Key);
            }
            if (expired is not null)
            {
                foreach (var key in expired)
                    _attempts.Remove(key);
            }

            if (_attempts.TryGetValue(payload, out var existing))
            {
                existing.StoredAtUtc = now;
                return existing;
            }

            while (_attempts.Count >= MaxRememberedPayloads)
            {
                string? oldestKey = null;
                var oldest = DateTime.MaxValue;
                foreach (var pair in _attempts)
                {
                    if (pair.Value.StoredAtUtc < oldest)
                    {
                        oldest = pair.Value.StoredAtUtc;
                        oldestKey = pair.Key;
                    }
                }
                if (oldestKey is null) break;
                _attempts.Remove(oldestKey);
            }

            var created = new ScanAttempt(Guid.NewGuid().ToString());
            _attempts[payload] = created;
            return created;
        }
    }

    private bool IsStale(int generation) => generation != Volatile.Read(ref _generation);

    private static ScanOutcome Error(string? message) =>
        new(ScanResultKind.Failure, AppResources.Scan_FailureTitle, message ?? string.Empty, 0, null, null);

    private static string Format(string? template, params object[] args) =>
        string.IsNullOrEmpty(template) ? string.Empty : string.Format(template, args);

    [RelayCommand]
    private void ToggleTorch() => TorchOn = !TorchOn;

    [RelayCommand]
    private void ScanAgain()
    {
        lock (_ui)
        {
            // Late completions of the attempt this resets must not write the screen
            // or clear the busy flag of a scan that starts afterwards.
            Interlocked.Increment(ref _generation);
            ShowResult = false;
            ScanSuccess = false;
            IsPending = false;
            SpecialOfferCycle = null;
            NearMiss = null;
            IsCameraPermissionDenied = false;
            IsDetecting = true;
            IsBusy = false;
            _processing = false;
            TorchOn = false;
            ZoomFactor = 0.2;
        }
        CancelFollowUps();
    }

    private void ShowError(string message)
    {
        ResultTitle = AppResources.Scan_FailureTitle;
        ResultMessage = message;
        ScanSuccess = false;
        IsPending = false;
    }

    private sealed record ScanOutcome(
        ScanResultKind Kind,
        string Title,
        string Message,
        int PointsAwarded,
        SpecialOfferCycleResult? Cycle,
        SpecialOfferNearMissResult? NearMiss);

    private sealed class ScanAttempt(string key)
    {
        public string Key { get; } = key;
        public DateTime StoredAtUtc { get; set; } = DateTime.UtcNow;
        public bool PointsApplied { get; set; }
    }
}

public enum ScanResultKind
{
    Failure,
    Success,
    Pending,
}