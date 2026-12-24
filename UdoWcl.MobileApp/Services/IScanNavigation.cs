namespace UdoWcl.MobileApp.Services;

/// <summary>
/// Opens routes reachable from the scan result. Kept off <c>ScanViewModel</c> so the
/// view model does not reference Shell and can be unit tested.
/// </summary>
public interface IScanNavigation
{
    Task OpenSpecialOfferAsync(SpecialOfferCycleResult cycle);

    /// <summary>Opens the history page, whose header lists receipts still waiting for AADE.</summary>
    Task OpenTransactionsAsync();
}
