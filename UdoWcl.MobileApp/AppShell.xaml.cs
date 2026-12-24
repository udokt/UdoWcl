using CommunityToolkit.Mvvm.Messaging;
using Sentry;
using UdoWcl.MobileApp.Extensions;
using UdoWcl.MobileApp.Messages;
using UdoWcl.MobileApp.Pages;
using UdoWcl.MobileApp.Resources.Strings;
using UdoWcl.MobileApp.Services;

namespace UdoWcl.MobileApp;

public partial class AppShell : Shell, IRecipient<UnauthorizedMessage>
{
	private readonly AuthService             _authService;
	private readonly TokenService            _tokenService;
	private readonly UdoWclMobileApiClient    _api;
	private readonly SessionService          _sessionService;
	private readonly CatalogWarmupService    _catalogWarmup;

	public AppShell(AuthService authService, TokenService tokenService, UdoWclMobileApiClient api, SessionService sessionService, CatalogWarmupService catalogWarmup)
	{
		_tokenService = tokenService;
		_authService = authService;
		_api = api;
		_sessionService = sessionService;
		_catalogWarmup = catalogWarmup;
		InitializeComponent();

				// Tab-based app: never materialize Android Shell flyout chrome.
				// Multiple root ShellItems (Splash/Login/TabBar) can otherwise force
				// ShellFlyoutTemplatedContentRenderer.LoadView and NRE on cold start.
				FlyoutBehavior = FlyoutBehavior.Disabled;

				Routing.RegisterRoute(nameof(FaqPage), typeof(FaqPage));
				Routing.RegisterRoute(nameof(ComsOptionsPage), typeof(ComsOptionsPage));
				Routing.RegisterRoute(nameof(TransactionsPage), typeof(TransactionsPage));
				Routing.RegisterRoute(nameof(RewardsPage), typeof(RewardsPage));
				Routing.RegisterRoute(nameof(DeleteAccountPage), typeof(DeleteAccountPage));
				Routing.RegisterRoute(nameof(CompleteProfilePage), typeof(CompleteProfilePage));
				Routing.RegisterRoute(nameof(SpecialOfferDetailPage), typeof(SpecialOfferDetailPage));
				ApplyTabTitles();

				// Keep splash as the only active root until session restore finishes.
				CurrentItem = SplashShell;

				// Session restore is deferred to OnAppearing (while SplashShell is visible)
				// to avoid blocking the main thread on SecureStorage (iOS Keychain).
				WeakReferenceMessenger.Default.Register(this);
			}

	private bool _sessionRestored;
	private bool _forceUpdateRequired;
	private bool _forceUpdateAlertShowing;
	private string _forceUpdateLatestVersion = string.Empty;
	private string _forceUpdateStoreUrl = string.Empty;

	public async void Receive(UnauthorizedMessage message)
	{
		try
		{
			// Tokens may already be cleared by AuthTokenRefreshHandler; still run the
			// centralized path so singleton HomeViewModel state is always wiped.
			await _sessionService.SignOutAsync(revokeServerSession: false, navigateToLogin: false);
			await MainThread.InvokeOnMainThreadAsync(() =>
			{
				_sessionRestored = false;
				CurrentItem = LoginShell;
			});
		}
		catch (Exception ex)
		{
			Sentry.SentrySdk.CaptureException(ex);
		}
	}

	/// <summary>
	/// Re-shows the force-update alert when the app returns to the foreground.
	/// Wired from <see cref="App.CreateWindow"/> via <c>Window.Resumed</c>.
	/// </summary>
	public void OnWindowResumed()
	{
		if (!_forceUpdateRequired) return;
		ShowForceUpdateAsync().FireAndForgetSafe("[AppShell.OnWindowResumed]");
	}

	protected override void OnAppearing()
	{
		base.OnAppearing();
		if (_forceUpdateRequired)
		{
			// User returned to the shell (e.g. after dismissing store / multi-window) —
			// re-prompt once rather than spinning a timed alert loop.
			ShowForceUpdateAsync().FireAndForgetSafe("[AppShell.OnAppearing.ForceUpdate]");
			return;
		}

		RestoreSessionSafeAsync().FireAndForgetSafe("[AppShell.OnAppearing]");
	}

	private async Task RestoreSessionSafeAsync()
	{
		if (_sessionRestored || _forceUpdateRequired) return;
		_sessionRestored = true;

		// Kick off session restore concurrently
		// depend on the version-check result unless a force-update blocks the app,
		// in which case we simply discard the (already in-flight) result below.
		var sessionRestoreTask = RestoreSessionCoreAsync();

		// Version check — non-blocking on network failure
		try
		{
			var vr = await _api.CheckVersionAsync();
			if (vr.IsSuccess && vr.Data is { } v)
			{
				if (!v.IsSupported)
				{
					if (string.IsNullOrWhiteSpace(v.StoreUrl))
					{
						// Cannot force users into the store without a URL — skip the hard block
						// so the app remains usable and surface the misconfiguration.
						try
						{
							SentrySdk.CaptureMessage(
								$"Force update required but StoreUrl is empty (minimum={v.MinimumVersion}, latest={v.LatestVersion})",
								SentryLevel.Error);
						}
						catch { /* Sentry must never break startup */ }
					}
					else
					{
						// Force update — hard block without a timed loop. Session restore is skipped
						// so the app stays on the splash ShellItem. The alert is shown once here and
						// again only when the window resumes / shell reappears.
						_forceUpdateRequired = true;
							_forceUpdateLatestVersion = v.LatestVersion;
							_forceUpdateStoreUrl = v.StoreUrl;
							await ShowForceUpdateAsync();
							// Discard the in-flight session restore result — the app stays on the
							// splash ShellItem — but observe any exception so it isn't unobserved.
							_ = sessionRestoreTask.ContinueWith(
								t => t.Exception,
								TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
							return;
					}
				}
				else if (!v.IsCurrent)
				{
					// Soft update — dismissable
					var go = await Shell.Current.DisplayAlertAsync(
						AppResources.Version_SoftTitle,
						string.Format(AppResources.Version_SoftMessage, v.LatestVersion),
						AppResources.Version_UpdateButton,
						AppResources.Version_LaterButton);
					if (go && !string.IsNullOrEmpty(v.StoreUrl))
						await UdoWcl.MobileApp.Helpers.SafeUrlLauncher.OpenStoreUrlAsync(v.StoreUrl);
				}
			}
		}
		catch (Exception ex)
		{
			// Version check failed (e.g. offline on first launch) — soft-fail and let the
			// user proceed; just record it so we can distinguish "up to date" from "couldn't check".
			try { SentrySdk.CaptureException(ex); } catch { }
		}

		try
		{
			var isLoggedIn = await sessionRestoreTask;
			CurrentItem = isLoggedIn ? (ShellItem)MainTabs : LoginShell;
		}
		catch (Exception ex)
		{
			// SecureStorage (iOS Keychain) or token deserialisation failure — fall back to login.
			try { SentrySdk.CaptureException(ex); } catch { }
			CurrentItem = LoginShell;
		}
	}

	// Runs token freshness check + session restore. Started concurrently with the
	// version check in RestoreSessionSafeAsync so both network round trips overlap.
	private async Task<bool> RestoreSessionCoreAsync()
	{
		await _tokenService.EnsureFreshInstallAsync();
		return await _authService.RestoreSessionAsync();
	}

	/// <summary>
	/// Shows the blocking force-update alert once. Concurrent calls (Resumed + OnAppearing)
	/// are collapsed via <see cref="_forceUpdateAlertShowing"/>.
	/// </summary>
	private async Task ShowForceUpdateAsync()
	{
		if (!_forceUpdateRequired || _forceUpdateAlertShowing) return;
		_forceUpdateAlertShowing = true;
		try
		{
			await MainThread.InvokeOnMainThreadAsync(async () =>
			{
				await DisplayAlertAsync(
					AppResources.Version_ForceTitle,
					string.Format(AppResources.Version_ForceMessage, _forceUpdateLatestVersion),
					AppResources.Version_UpdateButton);

				if (!string.IsNullOrWhiteSpace(_forceUpdateStoreUrl))
					await UdoWcl.MobileApp.Helpers.SafeUrlLauncher.OpenStoreUrlAsync(_forceUpdateStoreUrl);
			});
		}
		catch (Exception ex)
		{
			try { SentrySdk.CaptureException(ex); } catch { }
		}
		finally
		{
			_forceUpdateAlertShowing = false;
		}
	}

	// Called after async session restore to switch to the main tab bar.
	public void NavigateToMain()
	{
		CurrentItem = MainTabs;
		// Prime the reward catalog so Home and the Rewards/Coupons quick actions
		// paint from memory instead of waiting on the network.
		_catalogWarmup.WarmInBackground();
	}

	// When the user taps the Profile tab while a sub-page (Transactions / ComsOptions / Faq)
	// is on the navigation stack, pop back to ProfilePage.
	protected override void OnNavigating(ShellNavigatingEventArgs args)
	{
		base.OnNavigating(args);
		if (args.Source == ShellNavigationSource.ShellSectionChanged &&
			args.Target?.Location?.OriginalString?.Contains("profile") == true &&
			Shell.Current.Navigation.NavigationStack.Count > 1)
		{
			// PopToRootAsync is async; fire-and-forget safely so any NavigationException
			// is observed and logged rather than silently swallowed.
			Shell.Current.Navigation.PopToRootAsync(animated: false)
				.FireAndForgetSafe("[AppShell.OnNavigating]");
		}
	}

	// Unregisters this instance from WeakReferenceMessenger. AppShell is a DI singleton
	// and is normally never torn down, but this is provided so any future code path that
	// disposes/replaces the shell can clean up its IRecipient<UnauthorizedMessage> registration
	// instead of leaking it.
	public void Disconnect()
	{
		WeakReferenceMessenger.Default.UnregisterAll(this);
	}

	public void ApplyTabTitles()
	{
		if (this.FindByName<Tab>("HomeTab") is { } h) h.Title = AppResources.Tab_Home;
		if (this.FindByName<Tab>("ScanTab") is { } s) s.Title = AppResources.Tab_Scan;
		if (this.FindByName<Tab>("MapTab") is { } m) m.Title = AppResources.Tab_Map;
		if (this.FindByName<Tab>("ProfileTab") is { } p) p.Title = AppResources.Tab_Profile;
	}

	public void RefreshLocalizedChrome()
	{
		if (MainThread.IsMainThread)
			ApplyTabTitles();
		else
			MainThread.BeginInvokeOnMainThread(ApplyTabTitles);
	}
}
