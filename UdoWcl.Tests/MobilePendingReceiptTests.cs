using System.Text.Json;
using UdoWcl.MobileApp.Resources.Strings;
using Api = UdoWcl.ApiService.DTOs;
using Mobile = UdoWcl.MobileApp.Services;

namespace UdoWcl.Tests;

public class MobilePendingReceiptTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [Fact]
    public void ScanRequest_OptsInToPendingState_AndApiReadsIt()
    {
        var json = JsonSerializer.Serialize(new Mobile.ScanReceiptRequest("url", "6912345678", 1, "key"), Web);

        var api = JsonSerializer.Deserialize<Api.ScanReceiptRequest>(json, Web);

        Assert.NotNull(api);
        Assert.True(api.SupportsPendingState);
    }

    [Fact]
    public void PendingDto_RoundTripsFromApiToMobile()
    {
        var scannedAt = new DateTime(2025, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var dto = new Api.PendingReceiptDto(9, scannedAt, "Store A", Api.PendingReceiptStatus.Credited, 42, scannedAt, null);

        var mobile = JsonSerializer.Deserialize<Mobile.PendingReceiptResult>(JsonSerializer.Serialize(dto, Web), Web);

        Assert.NotNull(mobile);
        Assert.Equal(9, mobile.Id);
        Assert.Equal("Store A", mobile.StoreName);
        Assert.Equal(Mobile.PendingReceiptResult.StatusCredited, mobile.Status);
        Assert.Equal(42, mobile.PointsAwarded);
    }

    [Fact]
    public void StatusConstants_MatchApi()
    {
        Assert.Equal(Api.PendingReceiptStatus.Waiting, Mobile.PendingReceiptResult.StatusWaiting);
        Assert.Equal(Api.PendingReceiptStatus.Credited, Mobile.PendingReceiptResult.StatusCredited);
        Assert.Equal(Api.PendingReceiptStatus.GaveUp, Mobile.PendingReceiptResult.StatusGaveUp);
        Assert.Equal(Api.PendingReceiptStatus.Rejected, Mobile.PendingReceiptResult.StatusRejected);
    }

    private static Mobile.PendingReceiptResult Receipt(string status, int? points = null, string? reason = null) =>
        new(1, DateTime.UtcNow, null, status, points, null, reason);

    [Fact]
    public void StatusText_PerStatus()
    {
        Assert.Equal(AppResources.PendingReceipt_Waiting, Receipt("Waiting").StatusText);
        Assert.Equal(string.Format(AppResources.PendingReceipt_Credited, 15), Receipt("Credited", 15).StatusText);
        Assert.Equal(AppResources.PendingReceipt_GaveUp, Receipt("GaveUp").StatusText);
        Assert.Equal(AppResources.PendingReceipt_Rejected, Receipt("Rejected").StatusText);
        Assert.Equal(AppResources.ApiError_DailyReceiptLimitReached,
            Receipt("Rejected", reason: "DailyReceiptLimitReached").StatusText);
    }

    [Fact]
    public void UnknownStatus_RendersAsWaiting()
    {
        var receipt = Receipt("SomethingNew");

        Assert.Equal(AppResources.PendingReceipt_Waiting, receipt.StatusText);
        Assert.Equal("⏳", receipt.StatusIcon);
    }
}
