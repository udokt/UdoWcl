using System.ComponentModel;
using UdoWcl.MobileApp.Resources.Strings;

namespace UdoWcl.MobileApp.Helpers;

/// <summary>
/// Wraps <see cref="AppResources"/> lookups behind an indexer that raises
/// <see cref="INotifyPropertyChanged"/> whenever the app culture changes, so XAML
/// bindings (via <see cref="TranslateExtension"/>) refresh immediately without
/// requiring the page/app to be recreated or restarted.
/// </summary>
public sealed class LocalizationResourceManager : INotifyPropertyChanged
{
    public static LocalizationResourceManager Instance { get; } = new();

    private LocalizationResourceManager() { }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string this[string key] => AppResources.ResourceManager.GetString(key, AppResources.Culture) ?? key;

    /// <summary>Call after switching culture to force all bound labels to re-read strings.</summary>
    public void Invalidate()
    {
        // MAUI bindings listen for either the indexer name or an empty/null property name.
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }
}
