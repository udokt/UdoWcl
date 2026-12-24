namespace UdoWcl.MobileApp.Services;

/// <summary>
/// One Promotion/SpecialOffer funnel event (Impression/Click/Dismiss) queued by
/// <see cref="IInteractionTracker"/> and flushed in a batch. There is deliberately no
/// "Conversion" EventType — conversions are read back from Redemptions/SpecialOfferCoupons,
/// never duplicated here.
/// </summary>
public record RecordInteractionRequest(
    string ContentType, int ContentId, string EventType, int? StoreId = null, DateTime? OccurredAt = null);

public record RecordInteractionBatchRequest(List<RecordInteractionRequest> Interactions);

/// <summary>
/// Narrow API surface used by <see cref="IInteractionTracker"/>, kept separate from the full
/// <see cref="UdoWclMobileApiClient"/> so the tracker's batching/debounce logic can be unit
/// tested (see UdoWcl.Tests) without pulling in MAUI-only dependencies (HttpClient/Connectivity/
/// Polly wiring), the same way <see cref="IMemberAuthApi"/> keeps <c>AuthService</c> testable.
/// </summary>
public interface IContentInteractionApi
{
    Task<ApiResult<object>> RecordContentInteractionsAsync(
        int companyId, List<RecordInteractionRequest> interactions, CancellationToken ct = default);
}
