using UdoWcl.MobileApp.Helpers;

namespace UdoWcl.Tests;

public class ApiErrorKeysTests
{
    [Theory]
    [InlineData("InvalidOrExpiredOtp", "ApiError_InvalidOrExpiredOtp")]
    [InlineData("InvalidOtp", "ApiError_InvalidOrExpiredOtp")]
    [InlineData("QrParseError", "ApiError_QrParseError")]
    [InlineData("AadeUnavailable", "ApiError_AadeUnavailable")]
    [InlineData("InsufficientPoints", "ApiError_InsufficientPoints")]
    [InlineData("TooManyRequests", "ApiError_TooManyRequests")]
    [InlineData("OtpDeliveryFailed", "ApiError_OtpDeliveryFailed")]
    [InlineData("SessionRefreshUnavailable", "ApiError_SessionRefreshUnavailable")]
    [InlineData("ReceiptPendingAade", "ApiError_ReceiptPendingAade")]
    [InlineData("ReceiptAlreadyQueued", "ApiError_ReceiptAlreadyQueued")]
    public void ForCode_MapsKnownCodes(string code, string expectedKey) =>
        Assert.Equal(expectedKey, ApiErrorKeys.ForCode(code));

    [Theory]
    [InlineData("ReceiptPendingAade")]
    [InlineData("ReceiptAlreadyQueued")]
    [InlineData("AadeUnavailable")]
    public void ForCode_ReceiptQueueKeys_ExistInResources(string code) =>
        Assert.False(string.IsNullOrEmpty(
            UdoWcl.MobileApp.Resources.Strings.AppResources.ResourceManager.GetString(ApiErrorKeys.ForCode(code))));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("NotARealCode")]
    [InlineData("RegisterFailed")]
    [InlineData("UpdateFailed")]
    [InlineData("LoadFailed")]
    [InlineData("UnexpectedError")]
    public void ForCode_FallsBackToGeneric(string? code) =>
        Assert.Equal(ApiErrorKeys.Generic, ApiErrorKeys.ForCode(code));
}
