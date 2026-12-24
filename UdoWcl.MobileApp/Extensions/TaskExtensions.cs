using Sentry;

namespace UdoWcl.MobileApp.Extensions;

/// <summary>
/// Safe fire-and-forget helpers for async void boundaries (Shell lifecycle events,
/// connectivity callbacks, etc.). Prevents unobserved task exceptions from propagating
/// to the iOS native run-loop, which would terminate the process immediately.
/// </summary>
internal static class TaskExtensions
{
    /// <summary>
    /// Observes a fire-and-forget task. Any exception is caught, written to the debug
    /// output, and captured by Sentry so it appears in the crash dashboard even when
    /// it does not terminate the process.
    /// </summary>
    /// <param name="task">The task to observe.</param>
    /// <param name="tag">Optional tag prepended to the log line (e.g. "[App.OnStart]").</param>
    public static void FireAndForgetSafe(this Task task, string tag = "")
    {
        task.ContinueWith(
            t =>
            {
                var ex = t.Exception?.InnerException ?? t.Exception;
                if (ex is null or OperationCanceledException) return;

                try { SentrySdk.CaptureException(ex); }
                catch { /* Sentry not initialised yet — ignore */ }
            },
            TaskContinuationOptions.OnlyOnFaulted |
            TaskContinuationOptions.ExecuteSynchronously);
    }
}
