using Foundation;
using UIKit;

namespace UdoWcl.MobileApp;

[Register("AppDelegate")]
public class AppDelegate : MauiUIApplicationDelegate
{
	protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();

	public override bool FinishedLaunching(UIApplication application, NSDictionary launchOptions)
	{
		var result = base.FinishedLaunching(application, launchOptions);

		// Keep the status bar (light/dark content) in sync with the app theme so it never
		// shows illegible icons (e.g. dark icons on a dark background) — parity with Android's
		// ApplyStatusBarTheme, required to avoid App Store review rejection on visual/UX grounds.
		// Under the UIScene lifecycle no window exists yet at this point; the initial style is
		// applied by SceneDelegate once the scene connects.
		if (Microsoft.Maui.Controls.Application.Current is not null)
		{
			Microsoft.Maui.Controls.Application.Current.RequestedThemeChanged += (_, _) => ApplyStatusBarStyle();
		}

		return result;
	}

	internal static void ApplyStatusBarStyle()
	{
		var app = Microsoft.Maui.Controls.Application.Current;
		if (app is null)
			return;

		var style = app.RequestedTheme switch
		{
			Microsoft.Maui.ApplicationModel.AppTheme.Dark => UIUserInterfaceStyle.Dark,
			Microsoft.Maui.ApplicationModel.AppTheme.Light => UIUserInterfaceStyle.Light,
			_ => UIUserInterfaceStyle.Unspecified,
		};

		foreach (var scene in UIApplication.SharedApplication.ConnectedScenes)
		{
			if (scene is UIWindowScene windowScene)
			{
				foreach (var window in windowScene.Windows)
				{
					window.OverrideUserInterfaceStyle = style;
				}
			}
		}
	}
}
