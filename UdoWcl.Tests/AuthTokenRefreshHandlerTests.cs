using System.Net;
using System.Text;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Logging.Abstractions;
using UdoWcl.MobileApp.Messages;
using UdoWcl.MobileApp.Services;
using UdoWcl.Tests.Fakes;

namespace UdoWcl.Tests;

public class AuthTokenRefreshHandlerTests
{
    [Fact]
    public async Task SendAsync_KeepsSession_WhenRefreshIsTransient()
    {
        var tokens = new FakeTokenService { AccessToken = "old-access", RefreshToken = "old-refresh" };
        var refresher = new MemberTokenRefresher(tokens, (_, _) =>
            Task.FromResult(RefreshOutcome.Failed(RefreshFailureKind.Transient)));
        var inner = new RecordingHandler(HttpStatusCode.Unauthorized);
        var received = 0;
        var recipient = new object();
        WeakReferenceMessenger.Default.Register<UnauthorizedMessage>(recipient, (_, _) => received++);
        try
        {
            using var client = CreateClient(tokens, refresher, inner);

            using var response = await client.SendAsync(AuthedRequest("old-access"));
            var body = await response.Content.ReadAsStringAsync();

            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Contains("SessionRefreshUnavailable", body, StringComparison.Ordinal);
            Assert.Equal("old-access", tokens.AccessToken);
            Assert.Equal("old-refresh", tokens.RefreshToken);
            Assert.Equal(0, tokens.ClearAllCount);
            Assert.Equal(0, received);
            Assert.Equal(1, inner.Calls);
        }
        finally
        {
            WeakReferenceMessenger.Default.UnregisterAll(recipient);
        }
    }

    [Fact]
    public async Task SendAsync_LogsOut_WhenRefreshIsRejected()
    {
        var tokens = new FakeTokenService { AccessToken = "old-access", RefreshToken = "old-refresh" };
        var refresher = new MemberTokenRefresher(tokens, (_, _) =>
            Task.FromResult(RefreshOutcome.Failed(RefreshFailureKind.Rejected)));
        var inner = new RecordingHandler(HttpStatusCode.Unauthorized);
        var received = 0;
        var recipient = new object();
        WeakReferenceMessenger.Default.Register<UnauthorizedMessage>(recipient, (_, _) => received++);
        try
        {
            using var client = CreateClient(tokens, refresher, inner);

            using var response = await client.SendAsync(AuthedRequest("old-access"));

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Null(tokens.AccessToken);
            Assert.Null(tokens.RefreshToken);
            Assert.Equal(1, tokens.ClearAllCount);
            Assert.Equal(1, received);
            Assert.Equal(1, inner.Calls);
        }
        finally
        {
            WeakReferenceMessenger.Default.UnregisterAll(recipient);
        }
    }

    [Fact]
    public async Task SendAsync_RetriesRequest_WhenRefreshSucceeds()
    {
        var tokens = new FakeTokenService { AccessToken = "old-access", RefreshToken = "old-refresh" };
        var refresher = new MemberTokenRefresher(tokens, (_, _) =>
            Task.FromResult(RefreshOutcome.Succeeded(
                new MemberAuthResult("new-access", 1, "6912345678", "Test", "Member", 1, 1, "new-refresh", DateTime.UtcNow))));
        var inner = new RecordingHandler(HttpStatusCode.Unauthorized, HttpStatusCode.OK);
        using var client = CreateClient(tokens, refresher, inner);

        using var response = await client.SendAsync(AuthedRequest("old-access"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, inner.Calls);
        Assert.Equal("new-access", inner.AuthorizationParameters[1]);
        Assert.Equal("new-access", tokens.AccessToken);
        Assert.Equal(0, tokens.ClearAllCount);
    }

    private static HttpClient CreateClient(ITokenService tokens, MemberTokenRefresher refresher, HttpMessageHandler inner)
    {
        var handler = new AuthTokenRefreshHandler(tokens, refresher, NullLogger<AuthTokenRefreshHandler>.Instance)
        {
            InnerHandler = inner
        };
        return new HttpClient(handler) { BaseAddress = new Uri("https://example.test/") };
    }

    private static HttpRequestMessage AuthedRequest(string accessToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "api/members/me");
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);
        return request;
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        private readonly Queue<HttpStatusCode> _codes;

        public RecordingHandler(params HttpStatusCode[] codes) => _codes = new Queue<HttpStatusCode>(codes);

        public int Calls { get; private set; }
        public List<string?> AuthorizationParameters { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            AuthorizationParameters.Add(request.Headers.Authorization?.Parameter);
            var code = _codes.Count > 0 ? _codes.Dequeue() : HttpStatusCode.OK;
            return Task.FromResult(new HttpResponseMessage(code)
            {
                RequestMessage = request,
                Content = new StringContent("{}", Encoding.UTF8, "application/json")
            });
        }
    }
}
