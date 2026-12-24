using CommunityToolkit.Mvvm.ComponentModel;
using System.Collections.ObjectModel;
using System.Globalization;
using UdoWcl.MobileApp.Resources.Strings;
using UdoWcl.MobileApp.Services;

namespace UdoWcl.MobileApp.ViewModels;

/// <summary>
/// One choosable option on the detail page. Display-only: the member picks at the till and the
/// cashier performs the redemption, so this exposes no redeem affordance.
/// </summary>
public class SpecialOfferOptionItem(SpecialOfferCouponResult coupon)
{
    public string ProductName => coupon.ProductName;
    public string OfferName   => coupon.OfferName;
    public string? Description => coupon.Description;
    public string? ProductDescription => coupon.ProductDescription;
    public string? ImageUrl => coupon.DetailImageUrl;

    public string CashPrice =>
        coupon.CashPrice.ToString("N2", CultureInfo.CurrentCulture) + "€";

    public bool HasImage => !string.IsNullOrWhiteSpace(ImageUrl);
    public bool HasDescription => !string.IsNullOrWhiteSpace(Description);
    public bool HasProductDescription => !string.IsNullOrWhiteSpace(ProductDescription);

    /// <summary>Out-of-stock options stay visible but are visually muted and flagged.</summary>
    public bool IsAvailable => coupon.RemainingStock > 0;
}

/// <summary>
/// Read-only detail for an unlocked special-offer cycle. Deliberately has no redeem command:
/// fulfilment happens at POS and the cashier is the source of truth.
/// </summary>
public partial class SpecialOfferDetailViewModel : ObservableObject
{
    [ObservableProperty] private string  storeName    = string.Empty;
    [ObservableProperty] private string? storeAddress;
    [ObservableProperty] private string? expiryText;
    [ObservableProperty] private bool    hasMultipleOptions;

    public ObservableCollection<SpecialOfferOptionItem> Options { get; } = [];

    public bool HasStoreAddress => !string.IsNullOrWhiteSpace(StoreAddress);

    public void Load(SpecialOfferCycleResult cycle)
    {
        StoreName    = cycle.StoreName;
        StoreAddress = cycle.StoreAddress;

        ExpiryText = cycle.ExpiresAt is { } expiresAt
            ? expiresAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)
            : AppResources.SpecialOffer_NoExpiry;

        Options.Clear();
        foreach (var option in cycle.Options)
            Options.Add(new SpecialOfferOptionItem(option));

        HasMultipleOptions = Options.Count > 1;
        OnPropertyChanged(nameof(HasStoreAddress));
    }
}
