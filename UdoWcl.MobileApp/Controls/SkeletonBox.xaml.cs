using System.Threading;
using System.Threading.Tasks;
using Microsoft.Maui.Controls;

namespace UdoWcl.MobileApp.Controls;

public partial class SkeletonBox : ContentView
{
    private CancellationTokenSource? _cts;
    private readonly List<VisualElement> _watchedAncestors = [];

    public SkeletonBox()
    {
        InitializeComponent();
    }

    protected override void OnHandlerChanged()
    {
        base.OnHandlerChanged();
        WatchAncestors();
        UpdateAnimationState();
    }

    protected override void OnParentChanged()
    {
        base.OnParentChanged();
        WatchAncestors();
        UpdateAnimationState();
    }

    protected override void OnPropertyChanged(string? propertyName = null)
    {
        base.OnPropertyChanged(propertyName);
        if (propertyName is nameof(IsVisible) or nameof(Window))
            UpdateAnimationState();
    }

    /// <summary>
    /// IsVisible does not propagate to children in MAUI: a skeleton inside a hidden
    /// container still gets a handler and would keep a FadeTo loop running on the UI
    /// thread for the whole session, making taps and navigation feel sluggish.
    /// Watch the ancestor chain so the loop only runs while actually on screen.
    /// </summary>
    private void WatchAncestors()
    {
        foreach (var ancestor in _watchedAncestors)
            ancestor.PropertyChanged -= OnAncestorPropertyChanged;
        _watchedAncestors.Clear();

        for (Element? e = Parent; e is not null; e = e.Parent)
        {
            if (e is not VisualElement ve) continue;
            ve.PropertyChanged += OnAncestorPropertyChanged;
            _watchedAncestors.Add(ve);
        }
    }

    private void OnAncestorPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IsVisible))
            UpdateAnimationState();
    }

    private bool IsEffectivelyVisible()
    {
        if (!IsVisible) return false;
        foreach (var ancestor in _watchedAncestors)
        {
            if (!ancestor.IsVisible) return false;
        }
        return true;
    }

    private void UpdateAnimationState()
    {
        if (Handler is not null && Window is not null && IsEffectivelyVisible())
            StartAnimation();
        else
            StopAnimation();
    }

    private void StartAnimation()
    {
        if (_cts is not null) return; // already running
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _ = AnimateLoop(token);
    }

    private void StopAnimation()
    {
        if (_cts is null) return;
        try
        {
            _cts?.Cancel();
            _cts?.Dispose();
        }
        catch { }
        _cts = null;
        // Ensure opacity resets
        MainThread.BeginInvokeOnMainThread(() => this.Opacity = 1);
    }

    private async Task AnimateLoop(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                await MainThread.InvokeOnMainThreadAsync(async () =>
                {
                    await this.FadeTo(0.6, 600, Easing.Linear);
                    await this.FadeTo(1.0, 600, Easing.Linear);
                });
                await Task.Delay(200, token);
            }
        }
        catch (OperationCanceledException) { }
        catch { }
    }
}
