using UdoWcl.MobileApp.Pages;

namespace UdoWcl.MobileApp.Services;

public sealed class ShellScanNavigation : IScanNavigation
{
    public Task OpenSpecialOfferAsync(SpecialOfferCycleResult cycle) =>
        Shell.Current.GoToAsync(nameof(SpecialOfferDetailPage), new Dictionary<string, object>
        {
            ["cycle"] = cycle
        });

    public Task OpenTransactionsAsync() =>
        Shell.Current.GoToAsync(nameof(TransactionsPage));
}
