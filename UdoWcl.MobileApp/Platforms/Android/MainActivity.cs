using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Content.Res;
using Android.OS;
using Android.Views;
using AndroidX.Core.View;

namespace UdoWcl.MobileApp;

[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, LaunchMode = LaunchMode.SingleTop, ScreenOrientation = ScreenOrientation.Portrait, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        // Android 15+ (API 35, targetSdk 36 here) forces edge-to-edge and ignores
        // Window.SetStatusBarColor / SystemUiVisibility entirely. Draw edge-to-edge
        // ourselves on all API levels for consistent behavior, and pad the root
        // content view by the system-bar insets so nothing is drawn underneath the
        // status/navigation bars.
        WindowCompat.SetDecorFitsSystemWindows(Window!, false);

        if (Window?.DecorView.FindViewById(Android.Resource.Id.Content) is Android.Views.View rootView)
        {
            ViewCompat.SetOnApplyWindowInsetsListener(rootView, new SystemBarsInsetsListener());
        }

        ApplyStatusBarTheme();
    }

    protected override void OnResume()
    {
        base.OnResume();
        ApplyStatusBarTheme();
    }

    public override void OnConfigurationChanged(Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        ApplyStatusBarTheme();
    }

    private void ApplyStatusBarTheme()
    {
        if (Window is null)
            return;

        bool isDark = (Resources?.Configuration?.UiMode & UiMode.NightMask) == UiMode.NightYes;

        // Controls icon color (light/dark) via the modern insets controller, which
        // keeps working under enforced edge-to-edge, unlike the obsolete
        // SystemUiVisibility flags.
        var controller = WindowCompat.GetInsetsController(Window, Window.DecorView);
        if (controller is not null)
        {
            controller.AppearanceLightStatusBars = !isDark;
        }

        // The status bar is now transparent/edge-to-edge, so the color band that used
        // to come from SetStatusBarColor must instead come from the padded root view's
        // own background, matching the previous per-theme colors.
        if (Window.DecorView.FindViewById(Android.Resource.Id.Content) is Android.Views.View rootView)
        {
            rootView.SetBackgroundColor(Android.Graphics.Color.ParseColor(isDark ? "#0B0F19" : "#FFFFFF"));
        }
    }

    private sealed class SystemBarsInsetsListener : Java.Lang.Object, IOnApplyWindowInsetsListener
    {
        public WindowInsetsCompat OnApplyWindowInsets(Android.Views.View v, WindowInsetsCompat insets)
        {
            var systemBars = insets.GetInsets(WindowInsetsCompat.Type.SystemBars());
            v.SetPadding(systemBars.Left, systemBars.Top, systemBars.Right, systemBars.Bottom);
            return insets;
        }
    }
}
