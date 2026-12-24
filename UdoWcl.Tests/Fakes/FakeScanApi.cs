using UdoWcl.MobileApp.Services;

namespace UdoWcl.Tests.Fakes;

public sealed class FakeScanApi : IScanApi
{
    private readonly object _gate = new();
    private int _calls;

    public List<string?> Keys { get; } = [];
    public List<CancellationToken> ScanTokens { get; } = [];
    public List<CancellationToken> FollowUpTokens { get; } = [];
    public TaskCompletionSource<bool> FirstEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource<ApiResult<ReceiptResult>>? FirstHold { get; set; }
    public ApiResult<ReceiptResult> Result { get; set; } = SuccessReceipt();

    public static ApiResult<ReceiptResult> SuccessReceipt(int points = 20) =>
        ApiResult<ReceiptResult>.Success(new ReceiptResult("r1", 12.50m, 8, points, "aade", DateTime.UtcNow));

    public Task<ApiResult<ReceiptResult>> ScanReceiptAsync(
        int companyId, string qrUrl, string mobileNumber, string? idempotencyKey = null, CancellationToken ct = default)
    {
        int n;
        TaskCompletionSource<ApiResult<ReceiptResult>>? hold;
        lock (_gate)
        {
            n = ++_calls;
            Keys.Add(idempotencyKey);
            ScanTokens.Add(ct);
            hold = n == 1 ? FirstHold : null;
        }

        if (n == 1)
            FirstEntered.TrySetResult(true);

        return hold is null ? Task.FromResult(Result) : hold.Task;
    }

    public Task<ApiResult<List<SpecialOfferCycleResult>>> GetMyOpenSpecialOfferCyclesAsync(
        int companyId, CancellationToken ct = default)
    {
        lock (_gate) FollowUpTokens.Add(ct);
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(ApiResult<List<SpecialOfferCycleResult>>.Success([]));
    }

    public Task<ApiResult<List<SpecialOfferNearMissResult>>> GetSpecialOfferNearMissAsync(
        int companyId, CancellationToken ct = default)
    {
        lock (_gate) FollowUpTokens.Add(ct);
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(ApiResult<List<SpecialOfferNearMissResult>>.Success([]));
    }
}

public sealed class FakeScanNavigation : IScanNavigation
{
    public int TransactionsOpened { get; private set; }

    public Task OpenSpecialOfferAsync(SpecialOfferCycleResult cycle) => Task.CompletedTask;

    public Task OpenTransactionsAsync()
    {
        TransactionsOpened++;
        return Task.CompletedTask;
    }
}

public sealed class FakeExceptionReporter : IExceptionReporter
{
    public void Capture(Exception exception) { }
}
