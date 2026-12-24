using CommunityToolkit.Maui.Alerts;
using CommunityToolkit.Maui.Core;
using Microsoft.Extensions.DependencyInjection;
using UdoWcl.MobileApp.Extensions;
using UdoWcl.MobileApp.Resources.Strings;
using UdoWcl.MobileApp.Services;

namespace UdoWcl.MobileApp;

public partial class App : Application
{
	private readonly AuthService             _authService;
	private readonly TokenService            _tokenService;
	private readonly ThemeService            _themeService;
	private readonly ConnectivityService     _connectivityService;
	private readonly UdoWclMobileApiClient    _api;
	private readonly PendingLogoutRetryService _pendingLogoutRetryService;
	private readonly IServiceProvider        _services;
	private AppShell?                        _shell;
	private ISnackbar? _offlineSnackbar;
	/// <summary>True between OnSleep and OnResume; used to suppress UI and Sentry noise while backgrounded.</summary>
	public static bool IsInBackground { get; private set; }

	public App(AuthService authService, TokenService tokenService, LocalizationService localizationService, ThemeService themeService, ConnectivityService connectivityService, UdoWclMobileApiClient api, PendingLogoutRetryService pendingLogoutRetryService, IServiceProvider services)
	{
		// Culture is also applied in LocalizationService ctor (before AppShell).
		// Re-apply here in case resolve order ever changes.
		localizationService.ApplyPersistedCulture();
		_themeService = themeService;
		// Initialize app resources BEFORE resolving AppShell. DI used to inject AppShell into
		// this ctor, which constructed Shell XAML before Colors.xaml was merged and caused
		// Android XamlParseException: StaticResource not found for key SurfaceLight.
		InitializeComponent();
		_themeService.LoadSavedTheme();
		_authService = authService;
		_tokenService = tokenService;
		_connectivityService = connectivityService;
		_connectivityService.ConnectivityChanged += OnConnectivityChanged;
		_api = api;
		_pendingLogoutRetryService = pendingLogoutRetryService;
		_services = services;
	}

	private async void OnConnectivityChanged(object? sender, bool isConnected)
	{
		try
		{
			await MainThread.InvokeOnMainThreadAsync(async () =>
			{
				if (!isConnected)
					await ShowOfflineBannerAsync();
				else
					await HideOfflineBannerAsync();
			});

			// Connectivity restored is the main opportunity to complete a logout whose
			// server-side call previously failed while offline.
			if (isConnected)
				_pendingLogoutRetryService.TryRetryAsync().FireAndForgetSafe("[App.OnConnectivityChanged]");
		}
		catch (Exception ex)
		{
			Sentry.SentrySdk.CaptureException(ex);
		}
	}

	// CommunityToolkit's Snackbar/Toast resolve their host via Windows[0]; connectivity events
	// can arrive while the activity is backgrounded or being destroyed (zero windows), which
	// threw ArgumentOutOfRangeException. OnResume re-shows the banner if still offline.
	private bool CanShowBanner =>
		!IsInBackground && Windows is { Count: > 0 } windows && windows[0].Page is not null;

	private async Task ShowOfflineBannerAsync()
	{
		if (!CanShowBanner || _offlineSnackbar is not null)
			return;

		_offlineSnackbar = Snackbar.Make(AppResources.NoInternet_Message, duration: TimeSpan.FromHours(24));
		try
		{
			await _offlineSnackbar.Show();
		}
		catch (Exception ex) when (ex is ArgumentOutOfRangeException or InvalidOperationException or ObjectDisposedException)
		{
			// Window torn down between the guard and Show — retried on next resume.
			_offlineSnackbar = null;
		}
	}

	private async Task HideOfflineBannerAsync()
	{
		if (_offlineSnackbar is not null)
		{
			try { await _offlineSnackbar.Dismiss(); } catch { }
			_offlineSnackbar = null;
		}

		if (!CanShowBanner)
			return;

		try
		{
			await Toast.Make(AppResources.NoInternet_Restored, ToastDuration.Short).Show();
		}
		catch (Exception ex) when (ex is ArgumentOutOfRangeException or InvalidOperationException or ObjectDisposedException)
		{
		}
	}

	protected override void OnSleep()
	{
		base.OnSleep();
		IsInBackground = true;
	}

	protected override void OnResume()
	{
		base.OnResume();
		IsInBackground = false;
		if (!_connectivityService.IsConnected)
			ShowOfflineBannerAsync().FireAndForgetSafe("[App.OnResume]");
	}

	protected override void OnStart()
	{
		base.OnStart();
		// OnStart is invoked on the main thread — BeginInvokeOnMainThread is not needed.
		// FireAndForgetSafe observes the task so any exception is logged + sent to Sentry
		// instead of propagating to the iOS native run-loop (which terminates the process).
		if (!_connectivityService.IsConnected)
			ShowOfflineBannerAsync().FireAndForgetSafe("[App.OnStart]");

		// Best-effort: complete any logout that failed to reach the server last session.
		_pendingLogoutRetryService.TryRetryAsync().FireAndForgetSafe("[App.OnStart]");
	}

	protected override Window CreateWindow(IActivationState? activationState)
	{
		_shell ??= _services.GetRequiredService<AppShell>();
		_shell.ApplyTabTitles();
		var window = new Window(_shell);
		// Re-prompt force-update when returning from background / store (no timed alert loop).
		window.Resumed += (_, _) => _shell.OnWindowResumed();
		// The snackbar dies with the activity; forget it so OnResume can show a fresh one.
		window.Destroying += (_, _) => _offlineSnackbar = null;
		return window;
	}
}
