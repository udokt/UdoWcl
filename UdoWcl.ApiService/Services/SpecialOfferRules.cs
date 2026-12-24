namespace UdoWcl.ApiService.Services;

/// <summary>Validation shared by standalone offers and choice packages.</summary>
public static class SpecialOfferRules
{
    /// <summary>30 days. Longer validity is what the offer's end date is for.</summary>
    public const int MaxCouponValidHours = 720;

    public static string? ValidateCouponValidHours(int? hours)
        => hours is { } h && (h < 1 || h > MaxCouponValidHours)
            ? $"CouponValidHours must be between 1 and {MaxCouponValidHours}, or empty."
            : null;
}
