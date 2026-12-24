using Microsoft.Extensions.Http.Resilience;
using Polly;

namespace UdoWcl.ApiService.EngineNo9;

/// <summary>
/// Registers the named HttpClient (<see cref="QrSelector.HttpClientName"/>) used to fetch
/// receipts from the QR providers (AADE, Epsilon, S1, ...).
/// </summary>
public static class ReceiptProviderHttpClient
{
    // A provider that stops accepting connections (AADE outages) must fail fast: without a
    // connect timeout a dead host used up the whole attempt timeout, and the HttpClient timeout
    // then cancelled the retry before it could connect.
    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(8);
    public static readonly TimeSpan TotalTimeout   = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan RetryDelay     = TimeSpan.FromMilliseconds(500);

    public static IServiceCollection AddReceiptProviderHttpClient(this IServiceCollection services)
    {
        // Auto-redirect is disabled: QrSelector and the EngineNo9 providers follow redirects
        // manually (SecureFetch) so every hop can be validated as HTTPS before it's trusted,
        // and the same fetched response is reused for parsing instead of being re-requested.
        //
        // The shared service-defaults resilience handler is replaced so this client can retry
        // connect timeouts and fit two attempts inside the total budget. Receipt fetches are
        // idempotent GETs, so retrying is safe. Pipelines are keyed per host so an AADE outage
        // cannot open the circuit for the other providers. The resilience handler disables
        // HttpClient.Timeout, so TotalRequestTimeout is the overall limit for a fetch.
#pragma warning disable EXTEXP0001 // RemoveAllResilienceHandlers is experimental
        services.AddHttpClient(QrSelector.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                ConnectTimeout    = ConnectTimeout
            })
            .RemoveAllResilienceHandlers()
            .AddStandardResilienceHandler(o =>
            {
                o.TotalRequestTimeout.Timeout = TotalTimeout;
                o.AttemptTimeout.Timeout      = AttemptTimeout;
                o.Retry.MaxRetryAttempts      = 1;
                o.Retry.BackoffType           = DelayBackoffType.Constant;
                o.Retry.Delay                 = RetryDelay;
                o.Retry.ShouldHandle          = args => ValueTask.FromResult(IsTransient(args.Outcome, args.Context.CancellationToken));
                o.CircuitBreaker.ShouldHandle = args => ValueTask.FromResult(IsTransient(args.Outcome, args.Context.CancellationToken));
            })
            .SelectPipelineByAuthority();
#pragma warning restore EXTEXP0001

        return services;
    }

    /// <summary>
    /// The standard transient predicate plus <see cref="SocketsHttpHandler.ConnectTimeout"/>
    /// expiry, which surfaces as an <see cref="OperationCanceledException"/> wrapping a
    /// <see cref="TimeoutException"/> and is not treated as transient by default.
    /// </summary>
    public static bool IsTransient(Outcome<HttpResponseMessage> outcome, CancellationToken cancellationToken) =>
        HttpClientResiliencePredicates.IsTransient(outcome)
        || (outcome.Exception is OperationCanceledException { InnerException: TimeoutException }
            && !cancellationToken.IsCancellationRequested);
}
