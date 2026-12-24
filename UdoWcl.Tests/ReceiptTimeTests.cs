using UdoWcl.ApiService.EngineNo9;

namespace UdoWcl.Tests;

public class ReceiptTimeTests
{
    [Theory]
    [InlineData(2026, 1, 15, 12, 0, 10)]
    [InlineData(2026, 7, 15, 12, 0, 9)]
    public void FromAthensLocal_UsesSeasonalUtcOffset(
        int year, int month, int day, int hour, int minute, int expectedUtcHour)
    {
        var local = new DateTime(year, month, day, hour, minute, 0, DateTimeKind.Unspecified);

        var utc = ReceiptTime.FromAthensLocal(local);

        Assert.Equal(DateTimeKind.Utc, utc.Kind);
        Assert.Equal(new DateTime(year, month, day, expectedUtcHour, minute, 0, DateTimeKind.Utc), utc);
    }

    [Fact]
    public void GetAthensDayUtcRange_UsesAthensCalendarDateAcrossUtcMidnight()
    {
        var utc = new DateTime(2026, 7, 15, 21, 30, 0, DateTimeKind.Utc);

        var (startUtc, endUtc) = ReceiptTime.GetAthensDayUtcRange(utc);

        Assert.Equal(new DateTime(2026, 7, 15, 21, 0, 0, DateTimeKind.Utc), startUtc);
        Assert.Equal(new DateTime(2026, 7, 16, 21, 0, 0, DateTimeKind.Utc), endUtc);
        Assert.Equal(new DateOnly(2026, 7, 16), ReceiptTime.GetAthensDate(utc));
    }

    [Theory]
    [InlineData(2026, 3, 29, 23)]
    [InlineData(2026, 10, 25, 25)]
    public void GetAthensDayUtcRange_AccountsForDaylightSavingTransitions(
        int year, int month, int day, int expectedHours)
    {
        var localNoonUtc = ReceiptTime.FromAthensLocal(
            new DateTime(year, month, day, 12, 0, 0, DateTimeKind.Unspecified));

        var (startUtc, endUtc) = ReceiptTime.GetAthensDayUtcRange(localNoonUtc);

        Assert.Equal(TimeSpan.FromHours(expectedHours), endUtc - startUtc);
    }
}
