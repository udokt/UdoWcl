using Microsoft.Extensions.Logging.Abstractions;
using UdoWcl.MobileApp.Services;
using UdoWcl.Tests.Fakes;

namespace UdoWcl.Tests;

public class PendingLogoutRetryServiceTests
{
    private static MemberAuthResult Auth(string access, string refresh) =>
        new(access, 1, "6912345678", "Test", "Member", 10, 1, refresh, DateTime.UtcNow.AddHours(1));

    private sealed class Probe
    {
        public int RefreshCalls;
    }

    private static PendingLogoutRetryService CreateSut(
        FakeTokenService tokens,
        Func<string, string?, CancellationToken, Task<PendingLogoutRetryService.LogoutAttempt>> logout,
        out Probe probe,
        Func<string, CancellationToken, Task<RefreshOutcome>>? refresh = null)
    {
        var observed = new Probe();
        probe = observed;
        var refresher = new MemberTokenRefresher(tokens, (token, ct) =>
        {
            observed.RefreshCalls++;
            return refresh?.Invoke(token, ct)
                ?? Task.FromResult(RefreshOutcome.Failed(RefreshFailureKind.Rejected));
        });
        return new PendingLogoutRetryService(
            tokens,
            refresher,
            NullLogger<PendingLogoutRetryService>.Instance,
            logout);
    }

    [Fact]
    public async Task TryRetryAsync_RevokesCapturedRefreshToken_AndClearsPending()
    {
        var tokens = new FakeTokenService();
        await tokens.SetPendingLogoutAsync("old-access", "old-refresh");
        string? sentRefresh = null;
        var sut = CreateSut(tokens, (access, refresh, _) =>
        {
            Assert.Equal("old-access", access);
            sentRefresh = refresh;
            return Task.FromResult(PendingLogoutRetryService.LogoutAttempt.Success);
        }, out var probe);

        await sut.TryRetryAsync();

        Assert.Equal("old-refresh", sentRefresh);
        Assert.Null(tokens.PendingLogout);
        Assert.Equal(0, probe.RefreshCalls);
    }

    [Fact]
    public async Task TryRetryAsync_DoesNotRefresh_WhenANewerSessionExists()
    {
        var tokens = new FakeTokenService { AccessToken = "new-access", RefreshToken = "new-refresh" };
        await tokens.SetPendingLogoutAsync("old-access", "old-refresh");
        var logoutCalls = 0;
        var sut = CreateSut(tokens, (_, refresh, _) =>
        {
            logoutCalls++;
            Assert.Equal("old-refresh", refresh);
            return Task.FromResult(PendingLogoutRetryService.LogoutAttempt.Rejected);
        }, out var probe);

        await sut.TryRetryAsync();

        Assert.Equal(1, logoutCalls);
        Assert.Equal(0, probe.RefreshCalls);
        Assert.Null(tokens.PendingLogout);
        Assert.Equal("new-refresh", tokens.RefreshToken);
    }

    [Fact]
    public async Task TryRetryAsync_DoesNotRefresh_WhenLoginLandsDuringLogout()
    {
        var tokens = new FakeTokenService();
        await tokens.SetPendingLogoutAsync("old-access", "old-refresh");
        var sut = CreateSut(tokens, async (_, _, _) =>
        {
            await tokens.SetTokenAsync("new-access");
            await tokens.SetRefreshTokenAsync("new-refresh");
            return PendingLogoutRetryService.LogoutAttempt.Failed;
        }, out var probe);

        await sut.TryRetryAsync();

        Assert.Equal(0, probe.RefreshCalls);
        Assert.Equal("new-refresh", tokens.RefreshToken);
    }

    [Fact]
    public async Task TryRetryAsync_RefreshesAndRevokesRotatedToken_WhenNoNewerSession()
    {
        var tokens = new FakeTokenService();
        await tokens.SetPendingLogoutAsync("old-access", "old-refresh");
        var sent = new List<(string Access, string? Refresh)>();
        var sut = CreateSut(
            tokens,
            (access, refresh, _) =>
            {
                sent.Add((access, refresh));
                return Task.FromResult(sent.Count == 1
                    ? PendingLogoutRetryService.LogoutAttempt.Rejected
                    : PendingLogoutRetryService.LogoutAttempt.Success);
            },
            out var probe,
            (_, _) => Task.FromResult(RefreshOutcome.Succeeded(Auth("rotated-access", "rotated-refresh"))));

        await sut.TryRetryAsync();

        Assert.Equal(1, probe.RefreshCalls);
        Assert.Equal(("rotated-access", "rotated-refresh"), sent[1]);
        Assert.Null(tokens.PendingLogout);
        Assert.Null(tokens.AccessToken);
    }

    [Fact]
    public async Task TryRetryAsync_PersistsRotatedToken_WhenLogoutFailsAfterRefresh()
    {
        var tokens = new FakeTokenService();
        await tokens.SetPendingLogoutAsync("old-access", "old-refresh");
        var sut = CreateSut(
            tokens,
            (_, _, _) => Task.FromResult(PendingLogoutRetryService.LogoutAttempt.Failed),
            out _,
            (_, _) => Task.FromResult(RefreshOutcome.Succeeded(Auth("rotated-access", "rotated-refresh"))));

        await sut.TryRetryAsync();

        Assert.Equal("rotated-access", tokens.PendingLogout!.Value.AccessToken);
        Assert.Equal("rotated-refresh", tokens.PendingLogout.Value.RefreshToken);
    }
}
