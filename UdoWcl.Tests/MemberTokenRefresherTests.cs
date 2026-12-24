using UdoWcl.MobileApp.Services;
using UdoWcl.Tests.Fakes;

namespace UdoWcl.Tests;

public class MemberTokenRefresherTests
{
    private static MemberAuthResult Auth(string access, string refresh) =>
        new(access, 1, "6912345678", "Test", "Member", 10, 1, refresh, DateTime.UtcNow.AddHours(1));

    [Fact]
    public async Task RefreshAsync_ReturnsNull_WhenNoRefreshTokenStored()
    {
        var tokens = new FakeTokenService { AccessToken = "access" };
        var calls = 0;
        var sut = new MemberTokenRefresher(tokens, (_, _) =>
        {
            calls++;
            return Task.FromResult(RefreshOutcome.Succeeded(Auth("n", "r")));
        });

        var result = await sut.RefreshAsync();

        Assert.Equal(RefreshFailureKind.Rejected, result.Failure);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task RefreshAsync_PersistsRotatedTokens_OnSuccess()
    {
        var tokens = new FakeTokenService { AccessToken = "old-access", RefreshToken = "old-refresh" };
        var sut = new MemberTokenRefresher(tokens, (rt, _) =>
        {
            Assert.Equal("old-refresh", rt);
            return Task.FromResult(RefreshOutcome.Succeeded(Auth("new-access", "new-refresh")));
        });

        var result = await sut.RefreshAsync();

        Assert.True(result.IsSuccess);
        Assert.Equal("new-access", tokens.AccessToken);
        Assert.Equal("new-refresh", tokens.RefreshToken);
    }

    [Theory]
    [InlineData(RefreshFailureKind.Rejected)]
    [InlineData(RefreshFailureKind.Transient)]
    public async Task RefreshAsync_DoesNotPersist_WhenCoreFails(RefreshFailureKind kind)
    {
        var tokens = new FakeTokenService { AccessToken = "old-access", RefreshToken = "old-refresh" };
        var sut = new MemberTokenRefresher(tokens, (_, _) => Task.FromResult(RefreshOutcome.Failed(kind)));

        var result = await sut.RefreshAsync();

        Assert.Equal(kind, result.Failure);
        Assert.Equal("old-access", tokens.AccessToken);
        Assert.Equal("old-refresh", tokens.RefreshToken);
    }

    [Fact]
    public async Task RefreshAsync_SkipsNetwork_WhenKnownStaleAccessTokenAlreadyRotated()
    {
        var tokens = new FakeTokenService { AccessToken = "new-access", RefreshToken = "new-refresh" };
        var calls = 0;
        var sut = new MemberTokenRefresher(tokens, (_, _) =>
        {
            calls++;
            return Task.FromResult(RefreshOutcome.Succeeded(Auth("other", "other-r")));
        });

        var result = await sut.RefreshAsync("stale-access");

        Assert.True(result.IsSuccess);
        Assert.Equal("new-access", result.Result!.Token);
        Assert.Equal("new-refresh", result.Result.RefreshToken);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task RefreshWithoutPersistAsync_DoesNotWriteSessionTokens()
    {
        var tokens = new FakeTokenService { AccessToken = "live-access", RefreshToken = "live-refresh" };
        var sut = new MemberTokenRefresher(tokens, (_, _) =>
            Task.FromResult(RefreshOutcome.Succeeded(Auth("retry-access", "retry-refresh"))));

        var result = await sut.RefreshWithoutPersistAsync("captured-refresh");

        Assert.Equal("retry-access", result.Result!.Token);
        Assert.Equal("live-access", tokens.AccessToken);
        Assert.Equal("live-refresh", tokens.RefreshToken);
    }

    [Fact]
    public async Task RefreshAsync_SecondCaller_UsesFastPath_WhenTokenAlreadyRotated()
    {
        var tokens = new FakeTokenService { AccessToken = "old-access", RefreshToken = "old-refresh" };
        var hold = new TaskCompletionSource();
        var calls = 0;
        var sut = new MemberTokenRefresher(tokens, async (_, _) =>
        {
            Interlocked.Increment(ref calls);
            await hold.Task;
            return RefreshOutcome.Succeeded(Auth("new-access", "new-refresh"));
        });

        var first = sut.RefreshAsync("old-access");
        while (Volatile.Read(ref calls) == 0)
            await Task.Delay(1);

        var second = sut.RefreshAsync("old-access");
        hold.SetResult();

        var r1 = await first;
        var r2 = await second;

        Assert.Equal(1, calls);
        Assert.Equal("new-access", r1.Result!.Token);
        Assert.Equal("new-access", r2.Result!.Token);
        Assert.Equal("new-access", tokens.AccessToken);
        Assert.Equal("new-refresh", tokens.RefreshToken);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, RefreshFailureKind.Rejected)]
    [InlineData(HttpStatusCode.Forbidden, RefreshFailureKind.Rejected)]
    [InlineData(HttpStatusCode.InternalServerError, RefreshFailureKind.Transient)]
    [InlineData(HttpStatusCode.ServiceUnavailable, RefreshFailureKind.Transient)]
    [InlineData(HttpStatusCode.RequestTimeout, RefreshFailureKind.Transient)]
    public void ClassifyHttpStatus_DistinguishesRejectionFromOutage(HttpStatusCode status, RefreshFailureKind expected) =>
        Assert.Equal(expected, MemberTokenRefresher.ClassifyHttpStatus(status));
}
