using System.Globalization;

namespace UdoWcl.MobileApp.Helpers;

/// <summary>
/// Client-side formatter for special-offer trigger and near-miss display text. Kept on the
/// client (rather than pre-rendered by the API) so the strings honour the member's chosen
/// app language via <see cref="LocalizationResourceManager"/> instead of being baked into the
/// API response in a single hardcoded language.
/// </summary>
public static class SpecialOfferTextFormatter
{
    // Drops trailing zeros so 30.00 -> "30" but 2.50 -> "2.5" (or "2,5" in cultures using a
    // comma decimal separator, e.g. Greek) - uses the current UI culture so numbers embedded
    // in these localized strings match the member's chosen app language.
    private static string Trim(decimal value)
        => value.ToString("0.##", CultureInfo.CurrentUICulture);

    /// <summary>e.g. "Fuel 30L+" or "Spend €50+", localized.</summary>
    public static string FormatTrigger(string triggerType, decimal threshold)
    {
        var loc = LocalizationResourceManager.Instance;
        var amount = Trim(threshold);
        return triggerType switch
        {
            "MinLitres" => string.Format(loc["SpecialOffer_TriggerFuel"], amount),
            "MinSpend"  => string.Format(loc["SpecialOffer_TriggerSpend"], amount),
            _           => string.Empty
        };
    }

    /// <summary>e.g. "6L more unlocks Coffee for €2", localized.</summary>
    public static string FormatNearMiss(string triggerType, decimal shortfall,
        string productName, decimal cashPrice)
    {
        var loc = LocalizationResourceManager.Instance;
        var need = Trim(shortfall);
        var price = Trim(cashPrice);
        return triggerType switch
        {
            "MinLitres" => string.Format(loc["SpecialOffer_NearMissFuel"], need, productName, price),
            "MinSpend"  => string.Format(loc["SpecialOffer_NearMissSpend"], need, productName, price),
            _           => string.Format(loc["SpecialOffer_NearMissGeneric"], productName, price)
        };
    }
}
