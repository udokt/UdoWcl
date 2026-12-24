using System.ComponentModel;
using BarcodeScanning;
using UdoWcl.MobileApp.Extensions;
using UdoWcl.MobileApp.ViewModels;

namespace UdoWcl.MobileApp.Pages;

public partial class ScanPage : ContentPage
{
    // Some receipts print a second, non-URL QR ("QRCODE MOBILE ΕΦΑΡΜΟΓΗΣ") above the tax
    // QR the server actually needs. If only that one is in view, keep scanning briefly for
    // the https code before falling back to it, so members aren't bounced to an error screen.
    private static readonly TimeSpan NonUrlGracePeriod = TimeSpan.FromMilliseconds(1500);

    private readonly ScanViewModel _vm;
    private CameraView? _cameraView;
    private bool _cameraActive;
    private DateTime? _nonUrlFirstSeenUtc;

    public ScanPage(ScanViewModel vm)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _vm.PropertyChanged += OnVmPropertyChanged;

        InitializeCameraAsync().FireAndForgetSafe("[ScanPage.OnAppearing]");
    }

    private async Task InitializeCameraAsync()
    {
        var status = await Permissions.CheckStatusAsync<Permissions.Camera>();
        if (status != PermissionStatus.Granted)
            status = await Permissions.RequestAsync<Permissions.Camera>();

        if (status != PermissionStatus.Granted)
        {
            _vm.IsCameraPermissionDenied = true;
            _vm.IsDetecting = false;
            _cameraActive = false;
            ApplyCameraState();
            return;
        }

        _vm.IsCameraPermissionDenied = false;

        // Create the camera view only once permission is confirmed, so the native
        // session is never initialised against a denied/undetermined camera.
        EnsureCameraViewCreated();

        _nonUrlFirstSeenUtc = null;
        _vm.ScanAgainCommand.Execute(null);
        _cameraActive = true;
        ApplyCameraState();
        ApplyTorch();
        ApplyZoom();
    }

    private void EnsureCameraViewCreated()
    {
        if (_cameraView is not null)
            return;

        _cameraView = new CameraView
        {
            CameraFacing = CameraFacing.Back,
            BarcodeSymbologies = BarcodeFormats.QRCode,
            // 1080p: the dense AADE tax QR (version 7+) needs more pixels per module than 720p gives.
            CaptureQuality = CaptureQuality.High,
            // Only accept codes actually visible in the (aspect-fill cropped) preview.
            ViewfinderMode = true,
            TapToFocusEnabled = true,
            PauseScanning = true,
        };
        _cameraView.OnDetectionFinished += OnDetectionFinished;
        _cameraView.PropertyChanged += OnCameraViewPropertyChanged;
        CameraHost.Content = _cameraView;
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _vm.PropertyChanged -= OnVmPropertyChanged;
        // Reset VM state so that the next OnAppearing's ScanAgain() transitions
        // IsDetecting false→true and fires PropertyChanged.
        _vm.IsDetecting = false;
        _cameraActive = false;
        if (_cameraView is not null)
        {
            _cameraView.TorchOn = false;
            ApplyCameraState();
        }
        // Follow-up offer lookups only. The scan POST is left running so a receipt
        // the server already saved is not shown as a failure, and a later re-scan
        // can replay it with the same idempotency key.
        try { _vm.CancelLoad(); } catch { }
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ScanViewModel.TorchOn):
                ApplyTorch();
                break;
            case nameof(ScanViewModel.ZoomFactor):
                ApplyZoom();
                break;
            case nameof(ScanViewModel.IsDetecting):
            case nameof(ScanViewModel.ShowResult):
            case nameof(ScanViewModel.IsCameraPermissionDenied):
                ApplyCameraState();
                break;
        }
    }

    // Min/Max zoom are only reported by the native camera after it starts.
    // Android zooms without them (see ApplyZoom), so there this hook would only fight pinch-to-zoom.
    private void OnCameraViewPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!OperatingSystem.IsAndroid() &&
            e.PropertyName is nameof(CameraView.MinZoomFactor) or nameof(CameraView.MaxZoomFactor))
            ApplyZoom();
    }

    private void ApplyCameraState()
    {
        if (_cameraView is null) return;

        // The camera is hidden behind the result panel, so release it there instead of
        // just pausing detection — saves battery and turns the torch off.
        var wasEnabled = _cameraView.CameraEnabled;
        _cameraView.CameraEnabled = _cameraActive && !_vm.ShowResult && !_vm.IsCameraPermissionDenied;
        _cameraView.PauseScanning = !_vm.IsDetecting;
        // A restarted camera comes back at 1x; restore the slider's zoom.
        if (_cameraView.CameraEnabled && !wasEnabled)
            ApplyZoom();
        if (_vm.IsDetecting)
            _nonUrlFirstSeenUtc = null;
    }

    private void ApplyTorch()
    {
        if (_cameraView is not null)
            _cameraView.TorchOn = _vm.TorchOn;
    }

    private void ApplyZoom()
    {
        if (_cameraView is null) return;

#if ANDROID
        AndroidCameraZoom.Apply(_cameraView, (float)_vm.ZoomFactor);
#else
        var max = _cameraView.MaxZoomFactor;
        if (max <= 0) return;

        // The library takes an absolute zoom ratio; the slider is 0..1. iOS caps at 5x to
        // avoid heavy digital zoom.
        var min = Math.Max(1f, _cameraView.MinZoomFactor);
        var upper = OperatingSystem.IsIOS() ? Math.Min(max, 5f) : max;
        upper = Math.Max(upper, min);
        var slider = (float)Math.Clamp(_vm.ZoomFactor, 0d, 1d);

        _cameraView.RequestZoomFactor = min + slider * (upper - min);
#endif
    }

    private void OnOpenSettingsTapped(object sender, EventArgs e) =>
        AppInfo.Current.ShowSettingsUI();

    // Raised on the main thread for every analysed frame, including frames with no codes.
    private void OnDetectionFinished(object? sender, OnDetectionFinishedEventArg e)
    {
        if (!_vm.IsDetecting || e.BarcodeResults.Count == 0) return;

        var payloads = e.BarcodeResults
            .Select(r => string.IsNullOrEmpty(r.RawValue) ? r.DisplayValue : r.RawValue)
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .ToList();
        if (payloads.Count == 0) return;

        var payload = payloads.FirstOrDefault(IsHttpsUrl);
        if (payload is null)
        {
            var now = DateTime.UtcNow;
            _nonUrlFirstSeenUtc ??= now;
            if (now - _nonUrlFirstSeenUtc.Value < NonUrlGracePeriod) return;
            payload = payloads[0];
        }
        _nonUrlFirstSeenUtc = null;

        ProcessAsync(payload).FireAndForgetSafe("[ScanPage.OnDetectionFinished]");
    }

    private async Task ProcessAsync(string payload)
    {
        try
        {
            await _vm.ProcessBarcodeAsync(payload);
        }
        catch (Exception ex)
        {
            Sentry.SentrySdk.CaptureException(ex);
        }
    }

    private static bool IsHttpsUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;
}
