using System.Globalization;

namespace UdoWcl.MobileApp;

/// <summary>Returns true if string is non-null and non-empty (used to show error labels).</summary>
public class StringLengthConverter : IValueConverter
{
    public static readonly StringLengthConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        !string.IsNullOrEmpty(value as string);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotImplementedException();
}

/// <summary>Returns true if string IS null or empty (inverse of StringLengthConverter).</summary>
public class StringIsNullOrEmptyConverter : IValueConverter
{
    public static readonly StringIsNullOrEmptyConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        string.IsNullOrEmpty(value as string);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotImplementedException();
}

/// <summary>Returns the logical negation of a bool.</summary>
public class BoolNegConverter : IValueConverter
{
    public static readonly BoolNegConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is bool b && !b;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is bool b && !b;
}

/// <summary>Translates a TransactionKind string to the current UI locale.</summary>
public class TransactionKindConverter : IValueConverter
{
    public static readonly TransactionKindConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value as string switch
        {
            "PointsEarned"     => Resources.Strings.AppResources.TxKind_PointsEarned,
            "PointsRedeemed"   => Resources.Strings.AppResources.TxKind_PointsRedeemed,
            "PointsExpired"    => Resources.Strings.AppResources.TxKind_PointsExpired,
            "BirthdayBonus"    => Resources.Strings.AppResources.TxKind_BirthdayBonus,
            "WelcomeBonus"     => Resources.Strings.AppResources.TxKind_WelcomeBonus,
            "Referral"         => Resources.Strings.AppResources.TxKind_Referral,
            "ManualAdjustment" => Resources.Strings.AppResources.TxKind_ManualAdjustment,
            var other          => other ?? string.Empty
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotImplementedException();
}

/// <summary>
/// Returns green for positive points, red for negative. Colors are chosen per active theme
/// to keep at least a 4.5:1 contrast ratio against the theme-aware "SurfaceElevated" tag
/// background the points tag renders on (see TransactionsPage.xaml).
/// </summary>
public class PointsColorConverter : IValueConverter
{
    public static readonly PointsColorConverter Instance = new();

    // Light theme (tag background is white): darker hues needed for AA contrast.
    private static readonly Color PositiveLight = Color.FromArgb("#0F7A3D");
    private static readonly Color NegativeLight = Color.FromArgb("#C71712");

    // Dark theme (tag background is #1F2937): lighter hues needed for AA contrast.
    private static readonly Color PositiveDark = Color.FromArgb("#34D399");
    private static readonly Color NegativeDark = Color.FromArgb("#FF6B81");

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var isDark = Application.Current?.RequestedTheme == AppTheme.Dark;

        if (value is int pts)
        {
            if (pts >= 0)
                return isDark ? PositiveDark : PositiveLight;
            return isDark ? NegativeDark : NegativeLight;
        }

        return isDark ? Color.FromArgb("#9CA3AF") : Color.FromArgb("#616161");
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotImplementedException();
}

/// <summary>
/// Returns the bool value unchanged on iOS; always returns false on all other platforms.
/// Used to show the refresh progress strip only on iOS (Android uses RefreshView's native spinner).
/// NOTE: platform check is done per-call (not in a static field) to avoid accessing
/// DeviceInfo before the MAUI host has finished initialising, which crashes on iOS.
/// </summary>
public class IosOnlyBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        DeviceInfo.Current.Platform == DevicePlatform.iOS && value is true;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotImplementedException();
}

