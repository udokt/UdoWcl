using Android.Views;
using AndroidX.Camera.View;
using AndroidX.Core.Content;
using BarcodeScanning;
using View = Android.Views.View;

namespace UdoWcl.MobileApp;

/// <summary>
/// Drives the scanner zoom through CameraX directly. BarcodeScanning.Native.Maui only learns the
/// zoom range from a ZoomState observer that never fires on some devices (e.g. Moto g85 on the
/// CameraX camera-pipe backend), leaving MaxZoomFactor at -1 so RequestZoomFactor is ignored.
/// CameraController.setLinearZoom takes the slider's 0..1 value as-is, so no range is needed.
/// </summary>
internal static class AndroidCameraZoom
{
    private const int MaxAttempts = 15;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(200);

    // Newer requests supersede pending retries of older ones.
    private static int _generation;

    public static void Apply(CameraView cameraView, float linearZoom)
    {
        var generation = ++_generation;
        TryApply(cameraView, Math.Clamp(linearZoom, 0f, 1f), generation, attempt: 1);
    }

    private static void TryApply(CameraView cameraView, float linearZoom, int generation, int attempt)
    {
        if (generation != _generation || !cameraView.CameraEnabled)
            return;

        var platformView = cameraView.Handler?.PlatformView as View;
        var controller = FindPreviewView(platformView)?.Controller;
        if (platformView is null || controller is null)
        {
            Retry(cameraView, linearZoom, generation, attempt);
            return;
        }

        try
        {
            // Before the camera is attached CameraX queues the value and applies it on attach;
            // once attached it fails while the camera is still opening, hence the retry.
            var future = controller.SetLinearZoom(linearZoom);
            if (future is null)
            {
                Retry(cameraView, linearZoom, generation, attempt);
                return;
            }
            future.AddListener(new Java.Lang.Runnable(() =>
            {
                try
                {
                    future.Get();
                }
                catch (Exception)
                {
                    Retry(cameraView, linearZoom, generation, attempt);
                }
            }), ContextCompat.GetMainExecutor(platformView.Context!));
        }
        catch (Exception)
        {
            Retry(cameraView, linearZoom, generation, attempt);
        }
    }

    private static void Retry(CameraView cameraView, float linearZoom, int generation, int attempt)
    {
        if (attempt >= MaxAttempts)
            return;

        cameraView.Dispatcher.DispatchDelayed(RetryDelay,
            () => TryApply(cameraView, linearZoom, generation, attempt + 1));
    }

    private static PreviewView? FindPreviewView(View? view)
    {
        if (view is PreviewView previewView)
            return previewView;

        if (view is ViewGroup group)
        {
            for (var i = 0; i < group.ChildCount; i++)
            {
                var found = FindPreviewView(group.GetChildAt(i));
                if (found is not null)
                    return found;
            }
        }

        return null;
    }
}
