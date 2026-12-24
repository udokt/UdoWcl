using UdoWcl.MobileApp.Resources.Strings;
using UdoWcl.MobileApp.Services;
using UdoWcl.MobileApp.ViewModels;
using UdoWcl.Tests.Fakes;

namespace UdoWcl.Tests;

public class ScanViewModelTests
{
    private const string Url = "https://aade.example/receipt/1";

    private static FakeTokenService MemberTokens(int points = 50) => new()
    {
        AccessToken = "access-token",
        MemberInfo = new MemberInfo(7, "6912345678", "Test", "Member", AuthService.CompanyId, points)
    };

    private static ScanViewModel Create(FakeScanApi api, FakeTokenService tokens) =>
        new(api, tokens, new FakeScanNavigation(), new FakeExceptionReporter());

    [Fact]
    public async Task CancelLoad_DuringPendingScan_DoesNotCancelPost()
    {
        var api = new FakeScanApi
        {
            FirstHold = new TaskCompletionSource<ApiResult<ReceiptResult>>(TaskCreationOptions.RunContinuationsAsynchronously)
        };
        var tokens = MemberTokens();
        var sut = Create(api, tokens);

        var pending = sut.ProcessBarcodeAsync(Url);
        await api.FirstEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        sut.CancelLoad();

        var scanToken = Assert.Single(api.ScanTokens);
        Assert.False(scanToken.CanBeCanceled);

        api.FirstHold.SetResult(FakeScanApi.SuccessReceipt());
        await pending.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(sut.ScanSuccess);
        Assert.Equal(70, tokens.MemberInfo!.TotalUsablePoints);
        Assert.NotEmpty(api.FollowUpTokens);
        Assert.All(api.FollowUpTokens, token => Assert.True(token.IsCancellationRequested));
    }

    [Fact]
    public async Task Rescan_ReusesSameIdempotencyKey()
    {
        var api = new FakeScanApi();
        var tokens = MemberTokens();
        var sut = Create(api, tokens);

        await sut.ProcessBarcodeAsync(Url);
        sut.ScanAgainCommand.Execute(null);
        await sut.ProcessBarcodeAsync(Url);

        Assert.Equal(2, api.Keys.Count);
        Assert.False(string.IsNullOrEmpty(api.Keys[0]));
        Assert.Equal(api.Keys[0], api.Keys[1]);
        Assert.Equal(70, tokens.MemberInfo!.TotalUsablePoints);
        Assert.True(sut.ScanSuccess);
    }

    [Fact]
    public async Task Rescan_DifferentPayload_UsesNewKey()
    {
        var api = new FakeScanApi();
        var sut = Create(api, MemberTokens());

        await sut.ProcessBarcodeAsync(Url);
        sut.ScanAgainCommand.Execute(null);
        await sut.ProcessBarcodeAsync(Url + "/other");

        Assert.Equal(2, api.Keys.Count);
        Assert.NotEqual(api.Keys[0], api.Keys[1]);
    }

    [Fact]
    public async Task ScanAgain_DuringPendingScan_IgnoresLateUi_AndRescanReusesKey()
    {
        var api = new FakeScanApi
        {
            FirstHold = new TaskCompletionSource<ApiResult<ReceiptResult>>(TaskCreationOptions.RunContinuationsAsynchronously)
        };
        var tokens = MemberTokens();
        var sut = Create(api, tokens);

        var pending = sut.ProcessBarcodeAsync(Url);
        await api.FirstEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        sut.CancelLoad();
        sut.ScanAgainCommand.Execute(null);

        await sut.ProcessBarcodeAsync(Url);
        Assert.True(sut.ScanSuccess);
        Assert.Equal(api.Keys[0], api.Keys[1]);

        api.FirstHold.SetResult(FakeScanApi.SuccessReceipt());
        await pending.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(sut.ShowResult);
        Assert.True(sut.ScanSuccess);
        Assert.Equal(70, tokens.MemberInfo!.TotalUsablePoints);
    }

    [Fact]
    public async Task PendingAade_ShowsPendingState_NotFailure_AndCreditsNothing()
    {
        var api = new FakeScanApi { Result = ApiResult<ReceiptResult>.Failure(ScanViewModel.ReceiptPendingAadeCode) };
        var tokens = MemberTokens();
        var sut = Create(api, tokens);

        await sut.ProcessBarcodeAsync(Url);

        Assert.True(sut.ShowResult);
        Assert.True(sut.IsPending);
        Assert.False(sut.ScanSuccess);
        Assert.Equal(AppResources.Scan_PendingTitle, sut.ResultTitle);
        Assert.Equal(AppResources.Scan_PendingMessage, sut.ResultMessage);
        Assert.NotEqual(AppResources.Scan_FailureTitle, sut.ResultTitle);
        Assert.Equal(0, sut.PointsAwarded);
        Assert.Equal(50, tokens.MemberInfo!.TotalUsablePoints);
        Assert.Empty(api.FollowUpTokens);
    }

    [Theory]
    [InlineData("ReceiptAlreadyQueued")]
    [InlineData("ReceiptNotSent")]
    [InlineData("ReceiptAlreadyExists")]
    public async Task OtherQueueCodes_StayFailures(string code)
    {
        var api = new FakeScanApi { Result = ApiResult<ReceiptResult>.Failure(code) };
        var sut = Create(api, MemberTokens());

        await sut.ProcessBarcodeAsync(Url);

        Assert.False(sut.IsPending);
        Assert.False(sut.ScanSuccess);
        Assert.Equal(AppResources.Scan_FailureTitle, sut.ResultTitle);
    }

    [Fact]
    public async Task ScanAgain_ClearsPendingState()
    {
        var api = new FakeScanApi { Result = ApiResult<ReceiptResult>.Failure(ScanViewModel.ReceiptPendingAadeCode) };
        var sut = Create(api, MemberTokens());

        await sut.ProcessBarcodeAsync(Url);
        sut.ScanAgainCommand.Execute(null);

        Assert.False(sut.IsPending);
        Assert.False(sut.ShowResult);
    }

    [Fact]
    public async Task ViewPending_OpensTransactions()
    {
        var navigation = new FakeScanNavigation();
        var sut = new ScanViewModel(new FakeScanApi(), MemberTokens(), navigation, new FakeExceptionReporter());

        await sut.ViewPendingCommand.ExecuteAsync(null);

        Assert.Equal(1, navigation.TransactionsOpened);
    }
}
