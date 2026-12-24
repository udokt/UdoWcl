using System.Globalization;
using UdoWcl.MobileApp.Helpers;
using UdoWcl.MobileApp.Resources.Strings;

namespace UdoWcl.MobileApp.Services;

public class LocalizationService
{
    private const string LanguageKey = "udowcl_language";

    public static readonly string[] SupportedCodes = ["el", "en"];

    /// <summary>Computed fresh (not cached) so it reflects the current culture whenever read.</summary>
    public static string[] SupportedNames => [AppResources.Lang_Greek, AppResources.Lang_English];

    public LocalizationService()
    {
        // Apply before AppShell/pages are constructed so tab titles and x:Static
        // resource lookups pick up the persisted language (default Greek).
        ApplyPersistedCulture();
    }

    public string CurrentCode => Preferences.Get(LanguageKey, "el");

    /// <summary>Applies the persisted culture. Call at app startup.</summary>
    public void ApplyPersistedCulture()
    {
        var code = Preferences.Get(LanguageKey, "el");
        ApplyCulture(code);
    }

    /// <summary>Switches culture and persists the choice. Live-updates all bound UI via <see cref="LocalizationResourceManager"/>.</summary>
    public void SetLanguage(string code)
    {
        Preferences.Set(LanguageKey, code);
        ApplyCulture(code);

        void RefreshUi()
        {
            LocalizationResourceManager.Instance.Invalidate();
            if (Application.Current?.Windows is { Count: > 0 } windows
                && windows[0].Page is AppShell shell)
            {
                shell.RefreshLocalizedChrome();
            }
        }

        if (MainThread.IsMainThread)
            RefreshUi();
        else
            MainThread.BeginInvokeOnMainThread(RefreshUi);
    }

    private static void ApplyCulture(string code)
    {
        var culture = new CultureInfo(code);
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
        AppResources.Culture = culture;
    }
}
