using CommunityToolkit.Maui;
using SkiaSharp.Views.Maui.Controls.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System.Globalization;
using System.Reflection;
using UdoWcl.MobileApp.Pages;
using UdoWcl.MobileApp.Services;
using UdoWcl.MobileApp.ViewModels;
using BarcodeScanning;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace UdoWcl.MobileApp;

public static class MauiProgram
{
	private static readonly Regex MobileRegex = new(@"\b69\d{8}\b", RegexOptions.Compiled);
	private static readonly Regex UrlRegex = new(@"https?://\S+", RegexOptions.Compiled);

	// Scrubs member mobile numbers (69XXXXXXXX) and any embedded URLs (which can carry
	// member ids / receipt transaction ids) out of free-text Sentry fields such as
	// exception messages and log messages.
	internal static string? Scrub(string? s) => s is null
		? null
		: UrlRegex.Replace(MobileRegex.Replace(s, "[mobile]"), "[url]");

	public static MauiApp CreateMauiApp()
	{
		var assembly = Assembly.GetExecutingAssembly();
		using var baseStream = assembly.GetManifestResourceStream("appsettings.json");
		using var localStream = assembly.GetManifestResourceStream("appsettings.local.json");

		var configBuilder = new ConfigurationBuilder();
		if (baseStream is not null)
			configBuilder.AddJsonStream(baseStream);
		if (localStream is not null)
			configBuilder.AddJsonStream(localStream);
		var config = configBuilder.Build();

		var builder = MauiApp.CreateBuilder();
		builder.Configuration.AddConfiguration(config);
		builder
			.UseMauiApp<App>()
			.UseMauiCommunityToolkit()
			.UseBarcodeScanning()
			.UseSkiaSharp()
			.UseSentry(options =>
				{
							options.Dsn = config["Sentry:Dsn"];
							options.IsGlobalModeEnabled = true;
							options.SendDefaultPii = false;
				#if DEBUG
							options.Debug = true;
				#endif
							options.TracesSampleRate = double.TryParse(
						config["Sentry:TracesSampleRate"],
						NumberStyles.Any,
						CultureInfo.InvariantCulture,
						out var rate) ? Math.Clamp(rate, 0.0, 1.0) : 0.2;
							options.MaxBreadcrumbs = 50;
							options.SetBeforeBreadcrumb(static crumb =>
							{
								// Drop HTTP breadcrumbs wholesale: their "url" data carries member ids,
								// mobile numbers and receipt transaction ids.
								if (string.Equals(crumb.Category, "http", StringComparison.OrdinalIgnoreCase))
									return null;
								return crumb;
							});
							options.SetBeforeSend((sentryEvent, _) =>
							{
								// Strip the HTTP request URL so receipt QR URLs and
								// API paths with member identifiers never reach Sentry.
								if (sentryEvent.Request is { } req)
								{
									req.Url = null;
									req.QueryString = null;
									req.Data = null;
									req.Cookies = null;
								}
								// Remove the Sentry user object — member mobile numbers
								// must not be stored in a third-party error tracker.
								sentryEvent.User = null;
								sentryEvent.Contexts.Remove("response");

								// Exception messages (e.g. HttpRequestException) often embed the
								// absolute request URL/transaction id as free text — scrub it.
								if (sentryEvent.SentryExceptions is { } exs)
								{
									foreach (var ex in exs)
										ex.Value = Scrub(ex.Value);
								}

								sentryEvent.Message = sentryEvent.Message is { } m
									? new Sentry.SentryMessage { Message = Scrub(m.Message), Formatted = Scrub(m.Formatted) }
									: null;

								return sentryEvent;
							});
							options.SetBeforeSendTransaction((transaction, _) =>
							{
								// Performance transactions are a separate channel from error events and
								// are NOT covered by SetBeforeSend/SetBeforeBreadcrumb above. Sentry.Maui's
								// HTTP integration records an "http.client" span per request whose
								// Description is "{method} {absolute url}" — that URL carries member
								// mobiles (member-exists, by-mobile) and full receipt QR strings (scan).
								// Scrub free-text fields; leave status/timing/method data untouched so
								// the trace stays useful for latency analysis. (Transaction.Name is
								// read-only in this SDK version — it's a MAUI page/route name, not a
								// URL, so it isn't a leak vector here; only Description carries URLs.)
								transaction.Description = Scrub(transaction.Description);

								if (transaction.Request is { } req)
								{
									req.Url = null;
									req.QueryString = null;
									req.Data = null;
									req.Cookies = null;
								}

								foreach (var span in transaction.Spans)
									span.Description = Scrub(span.Description);

								return transaction;
							});
				})
			.ConfigureFonts(fonts =>
			{
				fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
				fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
				// Fluent System Icons — drop FluentSystemIcons-Regular.ttf into Resources/Fonts/.
				// See Helpers/FluentIcons.cs for setup + glyph constants.
				fonts.AddFont("FluentSystemIcons-Regular.ttf", "FluentIcons");
			});

		// API base URL — sourced from appsettings.json (production value) with an optional
		// Debug-only override in appsettings.local.json (e.g. to point at a staging/QA API).
		var apiBaseUrl = config["Api:BaseUrl"]
			?? throw new InvalidOperationException("Missing required configuration value 'Api:BaseUrl'.");
		builder.Services.AddTransient<AuthTokenRefreshHandler>();
		builder.Services.AddTransient<AuthHeaderHandler>();
		builder.Services.AddSingleton<MemberTokenRefresher>();
		// Named client used ONLY for token refresh — must NOT attach AuthTokenRefreshHandler
		// or a 401 from /auth/*/refresh re-enters the handler and deadlocks the semaphore.
		builder.Services.AddHttpClient("AuthRefresh", client =>
		{
			client.BaseAddress = new Uri(apiBaseUrl);
			client.Timeout = TimeSpan.FromSeconds(30);
		});
		builder.Services.AddHttpClient<UdoWclMobileApiClient>(client =>
		{
			client.BaseAddress = new Uri(apiBaseUrl);
			client.Timeout = TimeSpan.FromSeconds(30);
		})
		.AddHttpMessageHandler<AuthHeaderHandler>()
		.AddHttpMessageHandler<AuthTokenRefreshHandler>();

		// Services
		builder.Services.AddSingleton<IConnectivity>(Connectivity.Current);
		builder.Services.AddSingleton<ConnectivityService>();
		builder.Services.AddSingleton<TokenService>();
		builder.Services.AddSingleton<ITokenService>(sp => sp.GetRequiredService<TokenService>());
		builder.Services.AddTransient<IMemberAuthApi>(sp => sp.GetRequiredService<UdoWclMobileApiClient>());
		builder.Services.AddTransient<IContentInteractionApi>(sp => sp.GetRequiredService<UdoWclMobileApiClient>());
		builder.Services.AddTransient<IScanApi>(sp => sp.GetRequiredService<UdoWclMobileApiClient>());
		builder.Services.AddSingleton<IScanNavigation, ShellScanNavigation>();
		builder.Services.AddSingleton<IExceptionReporter, SentryExceptionReporter>();
		builder.Services.AddTransient<AuthService>();
		builder.Services.AddSingleton<SessionService>();
		builder.Services.AddSingleton<PendingLogoutRetryService>();
		builder.Services.AddSingleton<LocalizationService>();
		builder.Services.AddSingleton<ThemeService>();
		builder.Services.AddSingleton<RewardCatalogStore>();
		builder.Services.AddSingleton<CatalogWarmupService>();
		builder.Services.AddSingleton<IInteractionTracker, InteractionTracker>();

		// ViewModels
		builder.Services.AddTransient<LoginViewModel>();
		// Pages and view models stay transient (Shell/Android recreate them); the shared
		// reward catalog lives in the singleton RewardCatalogStore instead.
		builder.Services.AddTransient<HomeViewModel>();
		builder.Services.AddTransient<ScanViewModel>();
		builder.Services.AddTransient<TransactionsViewModel>();
		builder.Services.AddTransient<ProfileViewModel>();
		builder.Services.AddTransient<FaqViewModel>();
		builder.Services.AddTransient<ComsOptionsViewModel>();
		builder.Services.AddTransient<MapViewModel>();
		builder.Services.AddTransient<DeleteAccountViewModel>();
		builder.Services.AddTransient<CompleteProfileViewModel>();
		builder.Services.AddTransient<SpecialOfferDetailViewModel>();

		builder.Services.AddSingleton<App>();
		builder.Services.AddSingleton<AppShell>();
		// Pages
		builder.Services.AddTransient<SplashPage>();
		builder.Services.AddTransient<LoginPage>();
		builder.Services.AddTransient<HomePage>();
		builder.Services.AddTransient<RewardsPage>();
		builder.Services.AddTransient<ScanPage>();
		builder.Services.AddTransient<TransactionsPage>();
		builder.Services.AddTransient<ProfilePage>();
		builder.Services.AddTransient<FaqPage>();
		builder.Services.AddTransient<ComsOptionsPage>();
		builder.Services.AddTransient<MapPage>();
		builder.Services.AddTransient<DeleteAccountPage>();
		builder.Services.AddTransient<CompleteProfilePage>();
		builder.Services.AddTransient<SpecialOfferDetailPage>();

#if DEBUG
		builder.Logging.AddDebug();
#endif

		return builder.Build();
	}
}
