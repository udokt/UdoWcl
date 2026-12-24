using CommunityToolkit.Maui.Extensions;
using CommunityToolkit.Maui.Views;
using Mapsui;
using UdoWcl.MobileApp.Extensions;
using Mapsui.Layers;
using Mapsui.Projections;
using Mapsui.Styles;
using Mapsui.UI.Maui;
using Mapsui.Widgets.ButtonWidgets;
using UdoWcl.MobileApp.Popups;
using UdoWcl.MobileApp.Services;
using UdoWcl.MobileApp.ViewModels;

namespace UdoWcl.MobileApp.Pages;

public partial class MapPage : ContentPage
{
    private readonly MapViewModel _vm;
    private MemoryLayer? _pinLayer;
    private readonly Dictionary<IFeature, StoreResult> _featureStore = [];
    private bool _mapInitialized;

    public MapPage(MapViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        BindingContext = vm;

        // OSM tiles — no API key required, but the request must carry a unique, identifiable
        // User-Agent and be cached locally or OSM serves an "Access blocked" tile instead.
        StoresMap.Map.Layers.Add(MapTileLayerFactory.CreateOpenStreetMapLayer());
        StoresMap.Map.Navigator.RotationLock = true;
        StoresMap.Map.Widgets.Clear();

        // The tile usage policy also requires visible attribution.
        StoresMap.Map.Widgets.Enqueue(new HyperlinkWidget
        {
            Text = "© OpenStreetMap contributors",
            Url = "https://www.openstreetmap.org/copyright",
            TextSize = 10,
            TextColor = Mapsui.Styles.Color.Black,
            BackColor = Mapsui.Styles.Color.White,
            Opacity = 0.7f
        });

        // Tap handler
        StoresMap.Info += OnMapInfo;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        LoadSafeAsync().FireAndForgetSafe("[MapPage.OnAppearing]");
    }

    private async Task LoadSafeAsync()
    {
        if (_mapInitialized) return;
        await _vm.LoadAsync();
        BuildPinLayer();
        NavigateToCenter();
        _mapInitialized = true;
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        try { _vm.CancelLoad(); } catch { }
    }

    private void BuildPinLayer()
    {
        _featureStore.Clear();
        if (_pinLayer is not null)
        {
            StoresMap.Map.Layers.Remove(_pinLayer);
            _pinLayer = null;
        }

        var features = new List<IFeature>();

        foreach (var store in _vm.Stores)
        {
            if (!store.Latitude.HasValue || !store.Longitude.HasValue) continue;

            var (x, y) = SphericalMercator.FromLonLat(store.Longitude.Value, store.Latitude.Value);
            var feature = new PointFeature(new MPoint(x, y));
            feature.Styles.Clear(); // remove default white circle

            feature.Styles.Add(new ImageStyle
            {
                Image = new Mapsui.Styles.Image
                {
                    Source = "embedded://UdoWcl.MobileApp.udo_map.png"
                },
                SymbolScale = 1.5,
                RelativeOffset = new RelativeOffset(0, 0.5)   // pin tip on the location
            });

            _featureStore[feature] = store;
            features.Add(feature);
        }

        _pinLayer = new MemoryLayer("Stores")
        {
            Features = features,
            Style = null   // suppress the default white circle drawn at layer level
        };

        StoresMap.Map.Layers.Add(_pinLayer);
        StoresMap.Map.RefreshData();
    }

    private void NavigateToCenter()
    {
        void DoNavigate() => MainThread.BeginInvokeOnMainThread(() =>
        {
            if (_vm.StoreBounds is var (minLat, maxLat, minLon, maxLon))
            {
                // Fit all store pins in view with padding
                var (x1, y1) = SphericalMercator.FromLonLat(minLon, minLat);
                var (x2, y2) = SphericalMercator.FromLonLat(maxLon, maxLat);
                var box = new Mapsui.MRect(
                    Math.Min(x1, x2), Math.Min(y1, y2),
                    Math.Max(x1, x2), Math.Max(y1, y2));

                // If all stores are at the same point, zoom to city scale instead
                if (box.Width < 1 && box.Height < 1)
                {
                    var (cx, cy) = SphericalMercator.FromLonLat(_vm.CenterLon, _vm.CenterLat);
                    StoresMap.Map.Navigator.CenterOnAndZoomTo(new MPoint(cx, cy), 2445.98, 0);
                }
                else
                {
                    // Expand the box by 20% padding before fitting
                    var padX = box.Width  * 0.2;
                    var padY = box.Height * 0.2;
                    var padded = box.Grow(padX, padY);
                    StoresMap.Map.Navigator.ZoomToBox(padded, MBoxFit.Fit, 0L);
                }
            }
            else
            {
                // No mapped stores — fall back to default center (Athens)
                var (cx, cy) = SphericalMercator.FromLonLat(_vm.CenterLon, _vm.CenterLat);
                StoresMap.Map.Navigator.CenterOnAndZoomTo(new MPoint(cx, cy), 2445.98, 0);
            }
        });

        if (StoresMap.Width > 0 && StoresMap.Height > 0)
        {
            DoNavigate();
        }
        else
        {
            void OnSizeChanged(object? s, EventArgs _)
            {
                if (StoresMap.Width <= 0 || StoresMap.Height <= 0) return;
                StoresMap.SizeChanged -= OnSizeChanged;
                DoNavigate();
            }
            StoresMap.SizeChanged += OnSizeChanged;
        }
    }

    private async void OnMapInfo(object? sender, MapInfoEventArgs e)
    {
        try
        {
            // GetMapInfo is a delegate: Func<IEnumerable<ILayer>, MapInfo>
            if (_pinLayer is null) return;
            var mapInfo = e.GetMapInfo(new[] { _pinLayer });
            if (mapInfo?.Feature is null) return;
            if (!_featureStore.TryGetValue(mapInfo.Feature, out var store)) return;

            var offers = await _vm.GetOffersForStoreAsync(store.Id);

            bool openMaps = false;
            await this.ShowPopupAsync(new StoreInfoPopup(store, () => openMaps = true, offers));

            if (openMaps && store.Latitude.HasValue && store.Longitude.HasValue)
            {
                var location = new Microsoft.Maui.Devices.Sensors.Location(
                    store.Latitude!.Value, store.Longitude!.Value);
                var options = new Microsoft.Maui.ApplicationModel.MapLaunchOptions
                {
                    Name = store.BusinessName
                };
                await Microsoft.Maui.ApplicationModel.Map.Default.OpenAsync(location, options);
            }
        }
        catch (Exception ex)
        {
            Sentry.SentrySdk.CaptureException(ex);
        }
    }
}



