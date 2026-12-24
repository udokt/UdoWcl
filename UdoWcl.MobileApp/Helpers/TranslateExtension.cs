using System.Globalization;
using Microsoft.Maui.Controls.Xaml;

namespace UdoWcl.MobileApp.Helpers;

/// <summary>
/// XAML markup extension used in place of <c>x:Static res:AppResources.Key</c> so that
/// bound labels live-update when <see cref="LocalizationResourceManager.Invalidate"/> is
/// called after a language switch, instead of requiring an app/page restart.
/// Usage: Text="{loc:Translate Reward_Redeem}"
/// </summary>
[ContentProperty(nameof(Key))]
public class TranslateExtension : IMarkupExtension<BindingBase>
{
    public string Key { get; set; } = string.Empty;

    /// <summary>Optional composite format string, e.g. "{0} points" applied via StringFormat.</summary>
    public string? StringFormat { get; set; }

    public BindingBase ProvideValue(IServiceProvider serviceProvider)
    {
        return new Binding
        {
            Mode = BindingMode.OneWay,
            Path = $"[{Key}]",
            Source = LocalizationResourceManager.Instance,
            StringFormat = StringFormat
        };
    }

    object IMarkupExtension.ProvideValue(IServiceProvider serviceProvider) => ProvideValue(serviceProvider);
}
