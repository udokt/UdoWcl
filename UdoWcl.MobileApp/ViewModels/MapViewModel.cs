using CommunityToolkit.Mvvm.ComponentModel;
using UdoWcl.MobileApp.Helpers;
using UdoWcl.MobileApp.Services;

namespace UdoWcl.MobileApp.ViewModels;

public partial class MapViewModel(
    UdoWclMobileApiClient api,
    TokenService tokenService) : ObservableObject
{
    private System.Threading.CancellationTokenSource _cts = new();

    public void CancelLoad()
    {
        try
        {
            _cts?.Cancel();
            _cts?.Dispose();
        }
        catch { }
        _cts = new System.Threading.CancellationTokenSource();
    }
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string? errorMessage;
    [ObservableProperty] private bool hasStores;

    /// <summary>True once loading finished with no error and no stores were found.</summary>
    public bool ShowEmptyState => !IsBusy && !HasStores && string.IsNullOrEmpty(ErrorMessage);

    // Loaded stores exposed so the page code-behind can build pins
    public List<StoreResult> Stores { get; private set; } = [];

    // Default center: Athens, Greece
    public double CenterLat { get; private set; } = 37.98;
    public double CenterLon { get; private set; } = 23.72;

    // Bounding box of all mapped stores (null = use default center)
    public (double MinLat, double MaxLat, double MinLon, double MaxLon)? StoreBounds { get; private set; }

    /// <summary>
    /// The special offers available at a single store, for the store detail popup. Best-effort:
    /// any failure returns an empty list so the popup simply omits the offers section.
    /// </summary>
    public async Task<IReadOnlyList<SpecialOfferSummaryResult>> GetOffersForStoreAsync(
        int storeId, System.Threading.CancellationToken ct = default)
    {
        try
        {
            var result = await api.GetAvailableSpecialOffersAsync(AuthService.CompanyId, storeId, ct);
            return result.IsSuccess && result.Data is not null ? result.Data : [];
        }
        catch { return []; }
    }

    public async Task LoadAsync()
    {
        IsBusy = true;
        ErrorMessage = null;
        OnPropertyChanged(nameof(ShowEmptyState));
        try
        {
            var ct = _cts.Token;
            var token = await tokenService.GetTokenAsync();
            // Authorization header now attached per-request by AuthHeaderHandler

            var result = await api.GetStoresAsync(AuthService.CompanyId, ct);
            if (!result.IsSuccess)
            {
                ErrorMessage = ApiErrorLocalizer.Localize(result.Error);
                return;
            }

            Stores = (result.Data ?? [])
                .Where(s => s.IsActive)
                .ToList();
            HasStores = Stores.Count > 0;

            var mapped = Stores.Where(s => s.Latitude.HasValue && s.Longitude.HasValue).ToList();
            if (mapped.Count > 0)
            {
                var minLat = mapped.Min(s => s.Latitude!.Value);
                var maxLat = mapped.Max(s => s.Latitude!.Value);
                var minLon = mapped.Min(s => s.Longitude!.Value);
                var maxLon = mapped.Max(s => s.Longitude!.Value);
                CenterLat = (minLat + maxLat) / 2.0;
                CenterLon = (minLon + maxLon) / 2.0;
                StoreBounds = (minLat, maxLat, minLon, maxLon);
            }
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(ShowEmptyState));
        }
    }
}
