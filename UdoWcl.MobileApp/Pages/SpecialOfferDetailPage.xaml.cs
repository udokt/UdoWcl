using UdoWcl.MobileApp.Services;
using UdoWcl.MobileApp.ViewModels;

namespace UdoWcl.MobileApp.Pages;

/// <summary>
/// Read-only detail for an unlocked special-offer cycle. The cycle is passed in whole from Home
/// rather than refetched, so opening the page is instant and cannot show a different result than
/// the banner the member just tapped.
/// </summary>
[QueryProperty(nameof(Cycle), "cycle")]
public partial class SpecialOfferDetailPage : ContentPage
{
    private readonly SpecialOfferDetailViewModel _vm;

    private SpecialOfferCycleResult? _cycle;
    public SpecialOfferCycleResult? Cycle
    {
        get => _cycle;
        set
        {
            _cycle = value;
            if (value is not null)
                _vm.Load(value);
        }
    }

    public SpecialOfferDetailPage(SpecialOfferDetailViewModel vm)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
    }
}
