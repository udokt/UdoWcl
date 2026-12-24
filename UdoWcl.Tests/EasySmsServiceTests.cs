using System.Net;
using System.Net.Http;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using UdoWcl.ApiService.Services;

namespace UdoWcl.Tests;

public class EasySmsServiceTests
{
    private static EasySmsService CreateSut(Func<HttpRequestMessage, HttpResponseMessage> responder)
    {
        var handler = new StubHttpHandler(responder);
        var http = new HttpClient(handler);
        var options = Options.Create(new EasySmsOptions { ApiKey = "test-key", From = "test" });
        return new EasySmsService(http, options, NullLogger<EasySmsService>.Instance);
    }

    [Fact]
    public async Task SendBulk_HttpFailure_IsSendFailed_NotRejected()
    {
        var sut = CreateSut(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)
        {
            Content = new StringContent("oops", Encoding.UTF8, "text/plain")
        });

        var results = await sut.SendBulkAsync(["6900000001", "6900000002"], "hello");

        Assert.Equal(2, results.Count);
        Assert.All(results, r => Assert.Equal(SmsBulkOutcome.SendFailed, r.Outcome));
        Assert.All(results, r => Assert.Contains("HTTP 500", r.Error, StringComparison.Ordinal));
        Assert.DoesNotContain(results, r => r.Outcome == SmsBulkOutcome.Rejected);
    }

    [Fact]
    public async Task SendBulk_UnparseableSuccessBody_IsUnknown_NotRetryable()
    {
        // A 2xx means the provider received the batch; it may have queued it. Retrying would
        // risk a duplicate SMS, so the outcome is Unknown rather than SendFailed.
        var sut = CreateSut(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("<html>not json</html>", Encoding.UTF8, "text/html")
        });

        var results = await sut.SendBulkAsync(["6900000001"], "hello");

        Assert.Single(results);
        Assert.Equal(SmsBulkOutcome.Unknown, results[0].Outcome);
        Assert.Contains("parsed", results[0].Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SendBulk_ConnectionRefused_IsSendFailed_Retryable()
    {
        var sut = CreateSut(_ => throw new HttpRequestException(
            HttpRequestError.ConnectionError, "Connection refused"));

        var results = await sut.SendBulkAsync(["6900000001", "6900000002"], "hello");

        Assert.Equal(2, results.Count);
        Assert.All(results, r => Assert.Equal(SmsBulkOutcome.SendFailed, r.Outcome));
    }

    [Fact]
    public async Task SendBulk_Timeout_IsUnknown_NotRetryable()
    {
        var sut = CreateSut(_ => throw new TaskCanceledException("The request timed out"));

        var results = await sut.SendBulkAsync(["6900000001"], "hello");

        Assert.Single(results);
        Assert.Equal(SmsBulkOutcome.Unknown, results[0].Outcome);
    }

    [Fact]
    public async Task SendBulk_ResponseDroppedMidway_IsUnknown_NotRetryable()
    {
        var sut = CreateSut(_ => throw new HttpRequestException(
            HttpRequestError.ResponseEnded, "The response ended prematurely"));

        var results = await sut.SendBulkAsync(["6900000001"], "hello");

        Assert.Single(results);
        Assert.Equal(SmsBulkOutcome.Unknown, results[0].Outcome);
    }

    [Fact]
    public async Task SendBulk_ApiStatusNotSuccess_IsSendFailed_NotRejected()
    {
        var sut = CreateSut(_ => Json(new
        {
            status = "0",
            error = "12",
            remarks = "Insufficient balance",
            accepted = "0",
            rejected = "0",
            sms = Array.Empty<object>()
        }));

        var results = await sut.SendBulkAsync(["6900000001", "6900000002"], "hello");

        Assert.Equal(2, results.Count);
        Assert.All(results, r => Assert.Equal(SmsBulkOutcome.SendFailed, r.Outcome));
        Assert.All(results, r => Assert.Equal("Insufficient balance", r.Error));
    }

    [Fact]
    public async Task SendBulk_MissingFromSmsArray_IsRejected()
    {
        var sut = CreateSut(_ => Json(new
        {
            status = "1",
            error = "0",
            remarks = "Success",
            accepted = "1",
            rejected = "1",
            sms = new[] { new { smsId = "abc", msisdn = "306900000001" } }
        }));

        var results = await sut.SendBulkAsync(["6900000001", "6900000002"], "hello");

        Assert.Equal(2, results.Count);
        var accepted = Assert.Single(results, r => r.Outcome == SmsBulkOutcome.Accepted);
        Assert.Equal("6900000001", accepted.Mobile);
        Assert.Equal("abc", accepted.SmsId);

        var rejected = Assert.Single(results, r => r.Outcome == SmsBulkOutcome.Rejected);
        Assert.Equal("6900000002", rejected.Mobile);
        Assert.Equal("Rejected by provider", rejected.Error);
    }

    [Fact]
    public async Task GetChangedDeliveryReports_ParsesSmsArray()
    {
        var sut = CreateSut(req =>
        {
            Assert.Equal(HttpMethod.Post, req.Method);
            Assert.Contains("/api/status/get", req.RequestUri!.AbsoluteUri, StringComparison.Ordinal);
            return Json(new
            {
                status = "1",
                error = "0",
                remarks = "Success",
                total = "2",
                sms = new[]
                {
                    new { smsId = "abc", status = "d" },
                    new { smsId = "def", status = "f" }
                }
            });
        });

        var reports = await sut.GetChangedDeliveryReportsAsync();

        Assert.Equal(2, reports.Count);
        Assert.Equal("abc", reports[0].SmsId);
        Assert.Equal("d", reports[0].Status);
        Assert.Equal("def", reports[1].SmsId);
        Assert.Equal("f", reports[1].Status);
    }

    [Fact]
    public async Task GetChangedDeliveryReports_ParsesLiveTopLevelNumberedFormat()
    {
        // Verbatim shape of a production status/get response (2026-12-09). Reports are
        // top-level numbered properties, not an "sms" array; reading only "sms" silently
        // discarded every report while the provider cursor advanced past them.
        const string body =
            "{\"0\":{\"id\":\"1184326058\",\"smsId\":\"1184326058\",\"status\":\"s\"}," +
            "\"1\":{\"id\":\"1184326400\",\"smsId\":\"1184326400\",\"status\":\"d\"}," +
            "\"2\":{\"id\":\"1184327295\",\"smsId\":\"1184327295\",\"status\":\"f\"}," +
            "\"status\":\"1\",\"remarks\":\"Success\",\"total\":\"3\",\"error\":\"0\"}";
        var sut = CreateSut(_ => RawJson(body));

        var reports = await sut.GetChangedDeliveryReportsAsync();

        Assert.Equal(3, reports.Count);
        Assert.Equal(("1184326058", "s"), (reports[0].SmsId, reports[0].Status));
        Assert.Equal(("1184326400", "d"), (reports[1].SmsId, reports[1].Status));
        Assert.Equal(("1184327295", "f"), (reports[2].SmsId, reports[2].Status));
    }

    [Fact]
    public async Task GetChangedDeliveryReports_NumericSmsId_IsReadAsString()
    {
        var sut = CreateSut(_ => RawJson(
            "{\"0\":{\"smsId\":1184672903,\"status\":\"d\"},\"status\":\"1\",\"total\":\"1\",\"error\":\"0\"}"));

        var report = Assert.Single(await sut.GetChangedDeliveryReportsAsync());

        Assert.Equal("1184672903", report.SmsId);
        Assert.Equal("d", report.Status);
    }

    [Fact]
    public async Task GetChangedDeliveryReports_NoPendingReports_ReturnsEmpty()
    {
        var sut = CreateSut(_ => RawJson(
            "{\"status\":\"1\",\"remarks\":\"Info: No pending reports\",\"total\":\"0\",\"error\":\"0\"}"));

        Assert.Empty(await sut.GetChangedDeliveryReportsAsync());
    }

    [Fact]
    public async Task GetChangedDeliveryReports_ApiStatusNotSuccess_Throws()
    {
        var sut = CreateSut(_ => Json(new
        {
            status = "0",
            error = "101",
            remarks = "Check your credentials",
            sms = Array.Empty<object>()
        }));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => sut.GetChangedDeliveryReportsAsync());
        Assert.Equal("Check your credentials", ex.Message);
    }

    [Theory]
    [InlineData("d", "Delivered")]
    [InlineData("D", "Delivered")]
    [InlineData("f", "Failed")]
    [InlineData("s", "Pending")]
    [InlineData("delivered", "Delivered")]
    public void MapDeliveryStatus_NormalizesProviderCodes(string raw, string expected)
    {
        Assert.Equal(expected, EasySmsService.MapDeliveryStatus(raw));
    }

    [Fact]
    public async Task GetBalance_Success_ReturnsOkAndBalance()
    {
        var sut = CreateSut(req =>
        {
            Assert.Equal(HttpMethod.Post, req.Method);
            Assert.Contains("/api/me/balance", req.RequestUri!.AbsoluteUri, StringComparison.Ordinal);
            return Json(new { status = "1", error = "0", remarks = "Success", balance = "42.50" });
        });

        var result = await sut.GetBalanceAsync();

        Assert.True(result.Ok);
        Assert.Equal(42.50m, result.Balance);
        Assert.Equal(SmsPreflightError.None, result.Error);
    }

    [Fact]
    public async Task GetBalance_CredentialsError101_IsCredentialsOrIp()
    {
        var sut = CreateSut(_ => Json(new
        {
            status = "0",
            error = "101",
            remarks = "IP not whitelisted"
        }));

        var result = await sut.GetBalanceAsync();

        Assert.False(result.Ok);
        Assert.Equal(SmsPreflightError.CredentialsOrIp, result.Error);
        Assert.Equal("IP not whitelisted", result.Message);
    }

    [Fact]
    public async Task GetBalance_ProviderError_IsProviderError()
    {
        var sut = CreateSut(_ => Json(new
        {
            status = "0",
            error = "12",
            remarks = "Some provider error"
        }));

        var result = await sut.GetBalanceAsync();

        Assert.False(result.Ok);
        Assert.Equal(SmsPreflightError.ProviderError, result.Error);
        Assert.Equal("Some provider error", result.Message);
    }

    [Fact]
    public async Task GetBalance_HttpFailure_IsProviderError()
    {
        var sut = CreateSut(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)
        {
            Content = new StringContent("oops", Encoding.UTF8, "text/plain")
        });

        var result = await sut.GetBalanceAsync();

        Assert.False(result.Ok);
        Assert.Equal(SmsPreflightError.ProviderError, result.Error);
    }

    [Fact]
    public async Task GetBalance_MalformedBody_IsProviderError()
    {
        var sut = CreateSut(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("<html>not json</html>", Encoding.UTF8, "text/html")
        });

        var result = await sut.GetBalanceAsync();

        Assert.False(result.Ok);
        Assert.Equal(SmsPreflightError.ProviderError, result.Error);
    }

    [Fact]
    public async Task GetBalance_UnparsableBalance_FailsClosed()
    {
        var sut = CreateSut(_ => Json(new { status = "1", error = "0", remarks = "Success", balance = "N/A" }));

        var result = await sut.GetBalanceAsync();

        Assert.False(result.Ok);
        Assert.Equal(SmsPreflightError.ProviderError, result.Error);
    }

    private static HttpResponseMessage Json(object payload) =>
        RawJson(System.Text.Json.JsonSerializer.Serialize(payload));

    private static HttpResponseMessage RawJson(string json) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
