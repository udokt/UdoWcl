using CommunityToolkit.Maui.Views;
using UdoWcl.MobileApp.Helpers;
using UdoWcl.MobileApp.Resources.Strings;
using UdoWcl.MobileApp.Services;

namespace UdoWcl.MobileApp.Popups;

public partial class StoreInfoPopup : Popup
{
    private readonly Action _onOpenMaps;

    public StoreInfoPopup(StoreResult store, Action onOpenMaps,
        IReadOnlyList<SpecialOfferSummaryResult>? offers = null)
    {
        InitializeComponent();
        _onOpenMaps = onOpenMaps;

        BusinessNameLabel.Text = store.BusinessName;
        AddressCityLabel.Text  = $"{store.Address}, {store.City}";

        if (!string.IsNullOrWhiteSpace(store.Phone))
            PhoneLabel.Text = store.Phone;
        else
            PhoneRow.IsVisible = false;

        if (!string.IsNullOrWhiteSpace(store.Description))
        {
            DescriptionLabel.Text    = store.Description;
            DescriptionRow.IsVisible = true;
        }

        BuildOffers(offers);
    }

    private void BuildOffers(IReadOnlyList<SpecialOfferSummaryResult>? offers)
    {
        if (offers is null || offers.Count == 0) return;

        foreach (var offer in offers)
        {
            var title = new Label
            {
                Text = offer.ProductName,
                FontSize = 14,
                FontAttributes = FontAttributes.Bold,
                LineBreakMode = LineBreakMode.TailTruncation,
                MaxLines = 1
            };
            title.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

            var triggerText = SpecialOfferTextFormatter.FormatTrigger(offer.TriggerType, offer.TriggerThreshold);
            var detail = new Label
            {
                // e.g. "Fuel 30L+ · €2.00", localized client-side.
                Text = $"{triggerText} · €{offer.CashPrice:0.##}",
                FontSize = 12
            };
            detail.SetDynamicResource(Label.TextColorProperty, "TextSecondary");

            var stack = new VerticalStackLayout { Spacing = 2 };
            stack.Add(title);
            stack.Add(detail);

            var card = new Border
            {
                StrokeThickness = 1,
                Padding = new Thickness(12, 10),
                Content = stack,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 12 }
            };
            card.SetDynamicResource(Border.StrokeProperty, "Accent");

            OffersList.Add(card);
        }

        OffersSection.IsVisible = true;
    }

    // Invoke callback then close — caller checks the flag after ShowPopupAsync returns
    private void OnOpenMapsClicked(object sender, EventArgs e)
    {
        _onOpenMaps.Invoke();
        _ = this.TryCloseAsync();
    }

    private void OnCloseTapped(object sender, EventArgs e) => _ = this.TryCloseAsync();
}
