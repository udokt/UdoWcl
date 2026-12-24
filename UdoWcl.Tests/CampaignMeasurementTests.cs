using UdoWcl.ApiService.Services;

namespace UdoWcl.Tests;

public class CampaignMeasurementTests
{
    [Fact]
    public void RateDifference_KnownSample_MatchesNewcombeWilson()
    {
        // 20/40 versus 10/40. Hand-checked 95% Newcombe–Wilson interval.
        var range = CampaignMeasurement.RateDifference(20, 40, 10, 40);

        Assert.NotNull(range);
        Assert.Equal(0.0379, range!.Value.Low, 3);
        Assert.Equal(0.4333, range.Value.High, 3);
        Assert.True(range.Value.Low > 0);
    }

    [Fact]
    public void RateDifference_EqualRates_ContainsZero()
    {
        var range = CampaignMeasurement.RateDifference(20, 40, 20, 40);

        Assert.NotNull(range);
        Assert.True(range!.Value.Low < 0);
        Assert.True(range.Value.High > 0);
    }

    [Fact]
    public void RateDifference_EmptyGroup_IsNull()
    {
        Assert.Null(CampaignMeasurement.RateDifference(1, 0, 1, 10));
        Assert.Null(CampaignMeasurement.RateDifference(1, 10, 0, 0));
    }

    [Fact]
    public void SpendDifference_ZeroVariance_IsThePointDifference()
    {
        var treated = CampaignMeasurement.SpendOf(4, [10m, 10m, 10m, 10m]);
        var control = CampaignMeasurement.SpendOf(4, [0m, 0m, 0m, 0m]);

        var range = CampaignMeasurement.SpendDifference(treated, control);

        Assert.Equal((10m, 10m), range);
    }

    [Fact]
    public void SpendDifference_IncludesMembersWithNoReceipt()
    {
        var spend = CampaignMeasurement.SpendOf(4, [40m]);

        Assert.Equal(10m, spend.Mean);
    }

    [Fact]
    public void SpendDifference_SmallGroup_IsNull()
    {
        var one = CampaignMeasurement.SpendOf(1, [10m]);
        var two = CampaignMeasurement.SpendOf(2, [10m, 10m]);

        Assert.Null(CampaignMeasurement.SpendDifference(one, two));
    }

    [Theory]
    [InlineData(10, 10, 20, "Insufficient")]
    [InlineData(30, 30, 19, "Insufficient")]
    [InlineData(30, 29, 40, "Insufficient")]
    public void Evidence_NotEnoughData(int treated, int control, int conversions, string expected)
    {
        var label = CampaignMeasurement.Evidence(treated, control, conversions, (0.1, 0.2));

        Assert.Equal(expected, label);
    }

    [Fact]
    public void Evidence_LabelsFollowTheRateInterval()
    {
        Assert.Equal("LikelyPositive", CampaignMeasurement.Evidence(30, 30, 20, (0.01, 0.2)));
        Assert.Equal("LikelyNegative", CampaignMeasurement.Evidence(30, 30, 20, (-0.2, -0.01)));
        Assert.Equal("NoClearDifference", CampaignMeasurement.Evidence(30, 30, 20, (-0.1, 0.1)));
        Assert.Equal("Insufficient", CampaignMeasurement.Evidence(30, 30, 20, null));
    }

    [Fact]
    public void ResolveStatus_OpenEndedNeverFinal_AndGraceIsRequired()
    {
        var end = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

        Assert.Equal("OpenEnded", CampaignMeasurement.ResolveStatus(null, end.AddDays(3), end, false));
        Assert.Equal("Running", CampaignMeasurement.ResolveStatus(end, end.AddHours(-1), end, false));
        Assert.Equal("Ended", CampaignMeasurement.ResolveStatus(end, end.AddHours(12), end, false));
        Assert.Equal("Ended", CampaignMeasurement.ResolveStatus(end, end.AddDays(2), end, true));
        Assert.Equal("Final", CampaignMeasurement.ResolveStatus(end, end.AddDays(2), end, false));
    }

    [Fact]
    public void BeforePeriod_MatchesElapsedDays_NotTheFullWindow()
    {
        var start = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        var end = start.AddDays(30);
        var now = start.AddDays(10);

        var before = CampaignMeasurement.BeforePeriod(start, end, now);

        Assert.Equal(TimeSpan.FromDays(10), before.Length);
        Assert.Equal(start.AddDays(-10), before.Start);
        Assert.Equal(start, before.End);
        Assert.Equal(10, CampaignMeasurement.WholeDays(before.Length));
    }

    [Fact]
    public void TakeUpAndNetCost_MatchTheOfferReport()
    {
        Assert.Null(SpecialOfferReportService.TakeUpPercent(5, 4));
        Assert.Equal(60.0m, SpecialOfferReportService.TakeUpPercent(6, 4));
        Assert.Equal(6m, SpecialOfferReportService.NetOfferCost(10m, 4m, 0));
        Assert.Null(SpecialOfferReportService.NetOfferCost(10m, 4m, 1));
        Assert.Equal("Used", SpecialOfferReportService.PurchaseOutcome([
            ("Used", null, false),
            ("Cancelled", "SiblingUsed", false)
        ]));
        Assert.Equal("LostToOtherOffer", SpecialOfferReportService.PurchaseOutcome([
            ("Cancelled", "SiblingUsed", false)
        ]));
    }

    [Fact]
    public void TCrit95_AtThirtyDegrees_IsNearTheTableValue()
    {
        // Two-sided 95% t critical value at df = 30 is 2.0423.
        Assert.Equal(2.0423, CampaignMeasurement.TCrit95(30), 3);
    }

    [Fact]
    public void PlanHoldout_SmallHoldout_AddsAWarningWithoutChangingCounts()
    {
        var plan = CampaignService.PlanHoldout(40, 10);

        Assert.Equal(4, plan.HoldoutCount);
        Assert.Contains("below 500", plan.Warning);
        Assert.Contains("below 30", plan.Warning);
    }

    [Fact]
    public void PlanHoldout_LargeHoldout_DoesNotAddTheSmallGroupWarning()
    {
        var plan = CampaignService.PlanHoldout(1000, 10);

        Assert.Equal(100, plan.HoldoutCount);
        Assert.Null(plan.Warning);
    }
}
