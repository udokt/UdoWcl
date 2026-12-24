namespace UdoWcl.MobileApp.Services;

/// <summary>
/// Receipt-scan calls used by the scan screen. Split out from
/// <see cref="UdoWclMobileApiClient"/> so cancellation and idempotency-key reuse
/// can be unit tested without the MAUI HTTP stack.
/// </summary>
public interface IScanApi
{
    Task<ApiResult<ReceiptResult>> ScanReceiptAsync(
        int companyId, string qrUrl, string mobileNumber, string? idempotencyKey = null, CancellationToken ct = default);

    Task<ApiResult<List<SpecialOfferCycleResult>>> GetMyOpenSpecialOfferCyclesAsync(
        int companyId, CancellationToken ct = default);

    Task<ApiResult<List<SpecialOfferNearMissResult>>> GetSpecialOfferNearMissAsync(
        int companyId, CancellationToken ct = default);
}
