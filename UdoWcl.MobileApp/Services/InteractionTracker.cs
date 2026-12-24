namespace UdoWcl.MobileApp.Services;

/// <summary>
/// Records Promotion/SpecialOffer funnel events (Impression/Click/Dismiss) and flushes them to
/// the API in small batches. Best-effort, fire-and-forget: a dropped or failed batch never
/// blocks navigation or surfaces an error to the member — this is telemetry, not a critical path.
/// There is deliberately no "conversion" tracking method — conversions are read back from the
/// existing authoritative records (Redemptions, SpecialOfferCoupons), never duplicated here.
/// </summary>
public interface IInteractionTracker
{
    void TrackImpression(string contentType, int contentId, int? storeId = null);
    void TrackClick(string contentType, int contentId, int? storeId = null);
    void TrackDismiss(string contentType, int contentId, int? storeId = null);

    /// <summary>Forces an immediate flush of any queued events, e.g. when a page disappears.</summary>
    Task FlushAsync();
}

public class InteractionTracker(IContentInteractionApi api) : IInteractionTracker
{
    /// <summary>Flush immediately once a batch reaches this size, without waiting for the debounce.</summary>
    private const int MaxBatchSize = 20;

    /// <summary>How long to wait for more events before flushing a partial batch.</summary>
    private static readonly TimeSpan FlushDebounce = TimeSpan.FromSeconds(3);

    private readonly List<RecordInteractionRequest> _queue = [];
    private readonly object _gate = new();
    private CancellationTokenSource? _debounceCts;

    public void TrackImpression(string contentType, int contentId, int? storeId = null) =>
        Enqueue(contentType, contentId, "Impression", storeId);

    public void TrackClick(string contentType, int contentId, int? storeId = null) =>
        Enqueue(contentType, contentId, "Click", storeId);

    public void TrackDismiss(string contentType, int contentId, int? storeId = null) =>
        Enqueue(contentType, contentId, "Dismiss", storeId);

    private void Enqueue(string contentType, int contentId, string eventType, int? storeId)
    {
        bool flushNow;
        lock (_gate)
        {
            _queue.Add(new RecordInteractionRequest(contentType, contentId, eventType, storeId, DateTime.UtcNow));
            flushNow = _queue.Count >= MaxBatchSize;
        }

        if (flushNow)
            _ = FlushAsync();
        else
            ScheduleDebouncedFlush();
    }

    private void ScheduleDebouncedFlush()
    {
        _debounceCts?.Cancel();
        var cts = new CancellationTokenSource();
        _debounceCts = cts;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(FlushDebounce, cts.Token);
                await FlushAsync();
            }
            catch (TaskCanceledException) { /* superseded by a newer event; that timer will flush */ }
        });
    }

    public async Task FlushAsync()
    {
        List<RecordInteractionRequest> batch;
        lock (_gate)
        {
            if (_queue.Count == 0) return;
            batch = [.. _queue];
            _queue.Clear();
        }

        try
        {
            await api.RecordContentInteractionsAsync(AuthService.CompanyId, batch);
        }
        catch
        {
            // Best-effort telemetry — a lost batch must never surface to the member.
        }
    }
}
