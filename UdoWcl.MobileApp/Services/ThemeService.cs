namespace UdoWcl.MobileApp.Services;

public interface IThemeService
{
    AppTheme CurrentTheme { get; }
    void SetTheme(AppTheme theme);
    void ToggleTheme();
}

public class ThemeService : IThemeService
{
    private const string ThemeKey = "AppTheme";

    public AppTheme CurrentTheme => Application.Current?.UserAppTheme ?? AppTheme.Unspecified;

    public void SetTheme(AppTheme theme)
    {
        if (Application.Current == null) return;

        Application.Current.UserAppTheme = theme;
        Preferences.Set(ThemeKey, (int)theme);
    }

    public void ToggleTheme()
    {
        var newTheme = CurrentTheme == AppTheme.Dark ? AppTheme.Light : AppTheme.Dark;
        SetTheme(newTheme);
    }

    public void LoadSavedTheme()
    {
        var savedTheme = (AppTheme)Preferences.Get(ThemeKey, (int)AppTheme.Unspecified);
        if (savedTheme != AppTheme.Unspecified)
        {
            SetTheme(savedTheme);
        }
    }
}
