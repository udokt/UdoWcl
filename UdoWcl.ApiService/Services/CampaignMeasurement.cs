namespace UdoWcl.ApiService.Services;

/// <summary>
/// Pure campaign-evidence calculations. Take-up and offer net cost stay in
/// <see cref="SpecialOfferReportService"/> so both reports share one definition.
/// </summary>
public static class CampaignMeasurement
{
    public const int Version = 1;
    public const int MinGroupForEvidence = 30;
    public const int MinConversionsForEvidence = 20;
    public static readonly TimeSpan FinalGrace = TimeSpan.FromHours(24);

    /// <summary>95% normal quantile used by Newcombe–Wilson.</summary>
    public const double Z95 = 1.959963984540054;

    public const string StatusRunning = "Running";
    public const string StatusEnded = "Ended";
    public const string StatusOpenEnded = "OpenEnded";
    public const string StatusFinal = "Final";

    public const string EvidenceInsufficient = "Insufficient";
    public const string EvidenceNoClearDifference = "NoClearDifference";
    public const string EvidenceLikelyPositive = "LikelyPositive";
    public const string EvidenceLikelyNegative = "LikelyNegative";

    public const string OutcomeCouponUsed = "CouponUsed";
    public const string OutcomeRuleEarn = "RuleEarn";

    /// <summary>Stable code. The page localises it. Means the holdout measures the message, not the offer.</summary>
    public const string NoteMessageNotOffer = "MessageNotOffer";

    public const string RateMethod = "Newcombe-Wilson";
    public const string SpendMethod = "Welch";

    /// <summary>
    /// 95% Newcombe–Wilson interval for the difference of two independent proportions (p1 − p2).
    /// Null when either group is empty.
    /// </summary>
    public static (double Low, double High)? RateDifference(int successes1, int n1, int successes2, int n2)
    {
        if (n1 <= 0 || n2 <= 0) return null;
        var x1 = Math.Clamp(successes1, 0, n1);
        var x2 = Math.Clamp(successes2, 0, n2);
        var p1 = (double)x1 / n1;
        var p2 = (double)x2 / n2;
        var (l1, u1) = Wilson(p1, n1);
        var (l2, u2) = Wilson(p2, n2);
        var d = p1 - p2;
        var low = d - Math.Sqrt(Square(p1 - l1) + Square(u2 - p2));
        var high = d + Math.Sqrt(Square(u1 - p1) + Square(p2 - l2));
        return (low, high);
    }

    /// <summary>
    /// 95% Welch interval for the difference of two means (mean1 − mean2).
    /// Null when either group has fewer than 2 members (no sample variance).
    /// </summary>
    public static (decimal Low, decimal High)? SpendDifference(MemberSpend a, MemberSpend b)
    {
        if (a.Count < 2 || b.Count < 2) return null;
        var diff = a.Mean - b.Mean;
        var se2 = (double)(a.Variance / a.Count + b.Variance / b.Count);
        if (se2 < 0) se2 = 0;
        var se = Math.Sqrt(se2);
        if (se == 0) return (diff, diff);

        var df = WelchDf((double)a.Variance, a.Count, (double)b.Variance, b.Count);
        var margin = (decimal)(TCrit95(df) * se);
        return (diff - margin, diff + margin);
    }

    /// <summary>
    /// Per-member spend, including members with no receipt (their spend is zero).
    /// <paramref name="visitorSpends"/> is one total per member who had at least one receipt.
    /// </summary>
    public static MemberSpend SpendOf(int assigned, IEnumerable<decimal> visitorSpends)
    {
        if (assigned <= 0) return new MemberSpend(0, 0, 0);
        decimal sum = 0, sumSq = 0;
        foreach (var spend in visitorSpends)
        {
            sum += spend;
            sumSq += spend * spend;
        }

        var mean = sum / assigned;
        var variance = 0m;
        if (assigned > 1)
        {
            var ss = sumSq - assigned * mean * mean;
            if (ss < 0) ss = 0;
            variance = ss / (assigned - 1);
        }

        return new MemberSpend(assigned, mean, variance);
    }

    /// <summary>
    /// "Not enough data" when either group is under 30 or conversions are under 20.
    /// Otherwise the rate interval decides the label. A missing interval is not enough data.
    /// </summary>
    public static string Evidence(int treatmentN, int controlN, int conversions, (double Low, double High)? rateRange)
    {
        if (treatmentN < MinGroupForEvidence
            || controlN < MinGroupForEvidence
            || conversions < MinConversionsForEvidence
            || rateRange is null)
            return EvidenceInsufficient;

        if (rateRange.Value.Low > 0) return EvidenceLikelyPositive;
        if (rateRange.Value.High < 0) return EvidenceLikelyNegative;
        return EvidenceNoClearDifference;
    }

    /// <summary>
    /// Running while the window is open. Open-ended never becomes final.
    /// Final only after the window, a one-day grace, and no coupon still open.
    /// </summary>
    public static string ResolveStatus(DateTime? validTo, DateTime now, DateTime windowEnd, bool hasOpenCoupons)
    {
        if (validTo is null) return StatusOpenEnded;
        if (now < windowEnd) return StatusRunning;
        if (now >= windowEnd.Add(FinalGrace) && !hasOpenCoupons) return StatusFinal;
        return StatusEnded;
    }

    /// <summary>
    /// Before-period of the same length as the days elapsed so far. A full pre-period
    /// compared with a partly elapsed window is not a fair comparison.
    /// </summary>
    public static (DateTime Start, DateTime End, TimeSpan Length) BeforePeriod(
        DateTime windowStart, DateTime windowEnd, DateTime now)
    {
        var elapsedEnd = now < windowEnd ? now : windowEnd;
        var length = elapsedEnd - windowStart;
        if (length < TimeSpan.Zero) length = TimeSpan.Zero;
        return (windowStart - length, windowStart, length);
    }

    public static int WholeDays(TimeSpan length) =>
        length.TotalDays < 0 ? 0 : (int)Math.Floor(length.TotalDays);

    private static (double Low, double High) Wilson(double p, int n)
    {
        var z2 = Z95 * Z95;
        var denom = 1 + z2 / n;
        var center = (p + z2 / (2 * n)) / denom;
        var margin = Z95 * Math.Sqrt(p * (1 - p) / n + z2 / (4.0 * n * n)) / denom;
        return (center - margin, center + margin);
    }

    private static double WelchDf(double v1, int n1, double v2, int n2)
    {
        var a = v1 / n1;
        var b = v2 / n2;
        var den = a * a / (n1 - 1) + b * b / (n2 - 1);
        if (den <= 0) return double.PositiveInfinity;
        return (a + b) * (a + b) / den;
    }

    /// <summary>Cornish–Fisher approximation of the two-sided 95% Student-t critical value.</summary>
    public static double TCrit95(double df)
    {
        if (double.IsPositiveInfinity(df) || df > 1_000_000) return Z95;
        var z = Z95;
        var z2 = z * z;
        var z3 = z2 * z;
        var z5 = z3 * z2;
        var z7 = z5 * z2;
        return z
            + (z3 + z) / (4 * df)
            + (5 * z5 + 16 * z3 + 3 * z) / (96 * df * df)
            + (3 * z7 + 19 * z5 + 17 * z3 - 15 * z) / (384 * df * df * df);
    }

    private static double Square(double v) => v * v;

    public readonly record struct MemberSpend(int Count, decimal Mean, decimal Variance);
}
