using UdoWcl.MobileApp.Services;
using UdoWcl.Tests.Fakes;

namespace UdoWcl.Tests;

public class InteractionTrackerTests
{
    [Fact]
    public async Task FlushAsync_WithEmptyQueue_DoesNotCallApi()
    {
        var api = new FakeContentInteractionApi();
        var tracker = new InteractionTracker(api);

        await tracker.FlushAsync();

        Assert.Equal(0, api.CallCount);
    }

    [Fact]
    public async Task TrackImpression_ThenFlush_SendsEventWithCorrectFields()
    {
        var api = new FakeContentInteractionApi();
        var tracker = new InteractionTracker(api);

        tracker.TrackImpression("Promotion", 5);
        await tracker.FlushAsync();

        var batch = Assert.Single(api.Batches);
        var evt = Assert.Single(batch);
        Assert.Equal("Promotion", evt.ContentType);
        Assert.Equal(5, evt.ContentId);
        Assert.Equal("Impression", evt.EventType);
        Assert.Null(evt.StoreId);
    }

    [Fact]
    public async Task TrackClick_AndTrackDismiss_RecordDistinctEventTypes()
    {
        var api = new FakeContentInteractionApi();
        var tracker = new InteractionTracker(api);

        tracker.TrackClick("SpecialOffer", 7, storeId: 3);
        tracker.TrackDismiss("SpecialOffer", 7, storeId: 3);
        await tracker.FlushAsync();

        var batch = Assert.Single(api.Batches);
        Assert.Equal(2, batch.Count);
        Assert.Contains(batch, e => e.EventType == "Click" && e.StoreId == 3);
        Assert.Contains(batch, e => e.EventType == "Dismiss" && e.StoreId == 3);
        Assert.All(batch, e => Assert.Equal("SpecialOffer", e.ContentType));
        Assert.All(batch, e => Assert.Equal(7, e.ContentId));
    }

    [Fact]
    public async Task MultipleEvents_AreFlushedTogetherInOneBatch()
    {
        var api = new FakeContentInteractionApi();
        var tracker = new InteractionTracker(api);

        tracker.TrackImpression("Promotion", 1);
        tracker.TrackImpression("Promotion", 2);
        tracker.TrackImpression("Promotion", 3);
        await tracker.FlushAsync();

        var batch = Assert.Single(api.Batches);
        Assert.Equal(3, batch.Count);
    }

    [Fact]
    public async Task FlushAsync_ClearsQueue_SoASecondFlushIsANoOp()
    {
        var api = new FakeContentInteractionApi();
        var tracker = new InteractionTracker(api);

        tracker.TrackImpression("Promotion", 1);
        await tracker.FlushAsync();
        Assert.Equal(1, api.CallCount);

        await tracker.FlushAsync();

        Assert.Equal(1, api.CallCount); // no extra (empty) batch sent
    }

    [Fact]
    public async Task ReachingMaxBatchSize_TriggersAutomaticFlush_WithoutManualFlushCall()
    {
        var api = new FakeContentInteractionApi();
        var tracker = new InteractionTracker(api);

        // Must match InteractionTracker's private MaxBatchSize (20): once the queue reaches
        // this size, Enqueue fires an immediate background flush instead of waiting out the
        // debounce window.
        for (var i = 0; i < 20; i++)
            tracker.TrackImpression("Promotion", i);

        // The auto-flush is fire-and-forget, so poll briefly instead of asserting instantly.
        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (api.CallCount == 0 && DateTime.UtcNow < deadline)
            await Task.Delay(20);

        Assert.Equal(1, api.CallCount);
        Assert.Equal(20, api.Batches[0].Count);
    }
}
