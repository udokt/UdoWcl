using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Polly;
using Polly.CircuitBreaker;
using Polly.Timeout;
using UdoWcl.ApiService.EngineNo9;
using Xunit;

namespace UdoWcl.Tests;

public class ReceiptProviderHttpClientTests
{
    private const string AadeUrl = "https://www1.aade.gr/tameiakes/myweb/q1.php?SIG=x";

    // What SocketsHttpHandler throws when ConnectTimeout expires.
    private static TaskCanceledException ConnectTimeout() =>
        new("The operation was canceled.", new TimeoutException("A connection could not be established within the configured ConnectTimeout."));

    public static TheoryData<Exception> TransportFailures() => new()
    {
        new HttpRequestException("No such host is known."),
        ConnectTimeout(),
        new TimeoutRejectedException("attempt timed out"),
        new BrokenCircuitException("circuit open"),
        new IOException("connection reset")
    };

    [Theory]
    [MemberData(nameof(TransportFailures))]
    public async Task SelectAsync_TransportFailure_ThrowsProviderUnavailable_ForAadeHost(Exception failure)
    {
        var selector = new QrSelector(new HandlerFactory(new ThrowingHandler(failure)));

        var ex = await Assert.ThrowsAsync<ReceiptProviderUnavailableException>(
            () => selector.SelectAsync(AadeUrl, TestContext.Current.CancellationToken));

        Assert.True(ex.IsAade);
        Assert.Same(failure, ex.InnerException);
    }

    [Fact]
    public async Task SelectAsync_TransportFailure_OnNonAadeHost_IsNotAade()
    {
        var selector = new QrSelector(new HandlerFactory(new ThrowingHandler(new HttpRequestException("refused"))));

        var ex = await Assert.ThrowsAsync<ReceiptProviderUnavailableException>(
            () => selector.SelectAsync("https://einvoice.s1ecos.gr/v/abc", TestContext.Current.CancellationToken));

        Assert.False(ex.IsAade);
    }

    [Fact]
    public async Task SelectAsync_FailureOnRedirectHop_ReportsTheHopHost()
    {
        var handler = new ScriptedHandler(req => req.RequestUri!.Host == "short.example"
            ? new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri(AadeUrl) } }
            : throw new HttpRequestException("refused"));
        var selector = new QrSelector(new HandlerFactory(handler));

        var ex = await Assert.ThrowsAsync<ReceiptProviderUnavailableException>(
            () => selector.SelectAsync("https://short.example/r", TestContext.Current.CancellationToken));

        Assert.True(ex.IsAade);
        Assert.Equal("www1.aade.gr", ex.Uri.Host);
    }

    [Fact]
    public async Task SelectAsync_CallerCancellation_IsNotReportedAsUnavailable()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var selector = new QrSelector(new HandlerFactory(new ThrowingHandler(new TaskCanceledException("caller"))));

        var ex = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => selector.SelectAsync(AadeUrl, cts.Token));

        Assert.IsNotType<ReceiptProviderUnavailableException>(ex);
    }

    [Fact]
    public async Task SelectAsync_UnexpectedException_IsNotReportedAsUnavailable()
    {
        var selector = new QrSelector(new HandlerFactory(new ThrowingHandler(new InvalidOperationException("bug"))));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => selector.SelectAsync(AadeUrl, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void IsTransient_ConnectTimeout_IsRetried()
    {
        Assert.True(ReceiptProviderHttpClient.IsTransient(
            Outcome.FromException<HttpResponseMessage>(ConnectTimeout()), CancellationToken.None));
    }

    [Fact]
    public void IsTransient_CallerCancellation_IsNotRetried()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.False(ReceiptProviderHttpClient.IsTransient(
            Outcome.FromException<HttpResponseMessage>(ConnectTimeout()), cts.Token));
        Assert.False(ReceiptProviderHttpClient.IsTransient(
            Outcome.FromException<HttpResponseMessage>(new TaskCanceledException()), CancellationToken.None));
    }

    [Fact]
    public void IsTransient_KeepsStandardTransientRules()
    {
        Assert.True(ReceiptProviderHttpClient.IsTransient(
            Outcome.FromException<HttpResponseMessage>(new HttpRequestException()), CancellationToken.None));
        Assert.True(ReceiptProviderHttpClient.IsTransient(
            Outcome.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)), CancellationToken.None));
        Assert.False(ReceiptProviderHttpClient.IsTransient(
            Outcome.FromResult(new HttpResponseMessage(HttpStatusCode.OK)), CancellationToken.None));
    }

    [Fact]
    public void Registration_ProducesValidPipeline_AndTwoConnectAttemptsFitTheBudget()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        // Mirrors ServiceDefaults, whose handler the registration must replace.
        services.ConfigureHttpClientDefaults(h => h.AddStandardResilienceHandler());
        services.AddReceiptProviderHttpClient();
        using var sp = services.BuildServiceProvider();

        // Creating the client builds the pipeline, which validates the resilience options.
        sp.GetRequiredService<IHttpClientFactory>().CreateClient(QrSelector.HttpClientName);

        Assert.True(ReceiptProviderHttpClient.ConnectTimeout < ReceiptProviderHttpClient.AttemptTimeout);
        Assert.True(2 * ReceiptProviderHttpClient.ConnectTimeout + ReceiptProviderHttpClient.RetryDelay
                    < ReceiptProviderHttpClient.TotalTimeout);
    }

    private sealed class ThrowingHandler(Exception exception) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => Task.FromException<HttpResponseMessage>(exception);
    }

    private sealed class ScriptedHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => Task.FromResult(respond(request));
    }

    private sealed class HandlerFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
}
