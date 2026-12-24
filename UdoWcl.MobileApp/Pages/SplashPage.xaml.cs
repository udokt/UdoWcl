using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Maui.Controls;

namespace UdoWcl.MobileApp.Pages;

public partial class SplashPage : ContentPage
{
    private CancellationTokenSource? _rotationCts;

    public SplashPage()
    {
        InitializeComponent();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        // Start continuous rotation of the arc spinner
        _rotationCts = new CancellationTokenSource();
        _ = StartSpinnerAsync(_rotationCts.Token);
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        try
        {
            _rotationCts?.Cancel();
        }
        catch { }
        finally
        {
            // Reset rotation so next time it starts from 0
            if (ArcSpinner is not null)
                ArcSpinner.Rotation = 0;
            _rotationCts?.Dispose();
            _rotationCts = null;
        }
    }

    private async Task StartSpinnerAsync(CancellationToken token)
    {
        if (ArcSpinner == null) return;

        try
        {
            while (!token.IsCancellationRequested)
            {
                // Rotate to 360 degrees, then reset to 0 and repeat for smooth continuous spin
                await ArcSpinner.RotateToAsync(360, 1000, Easing.Linear).ConfigureAwait(false);
                if (token.IsCancellationRequested) break;
                // Must come back to UI thread to set Rotation property
                await MainThread.InvokeOnMainThreadAsync(() => ArcSpinner.Rotation = 0);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            // Swallow any animation exceptions — spinner is purely visual
        }
    }
}

