namespace UdoWcl.Web.Models;

public sealed record DashboardOverviewModel(
    string Period,
    DateTimeOffset From,
    DateTimeOffset To,
    DateOnly FirstDay,
    DateOnly LastDay,
    bool IsProvisional,
    DateOnly FinalOn,
    int RegisteredMembers,
    DashboardCountMetric NewRegistrations,
    DashboardCountMetric QualifyingTransactions,
    DashboardMoneyMetric MemberSales,
    DashboardRateMetric ReceiptRejection,
    DashboardCountMetric PointsIssued,
    DashboardCountMetric PointsRedeemed,
    int PendingReceipts);

public sealed record DashboardCountMetric(long Current, long Previous);

public sealed record DashboardMoneyMetric(decimal Current, decimal Previous);

public sealed record DashboardRateMetric(
    int Rejected,
    int Attempts,
    int PreviousRejected,
    int PreviousAttempts,
    decimal? RatePercent,
    decimal? PreviousRatePercent,
    int Repeats,
    DashboardAadeQueue QueuedForAade,
    IReadOnlyList<DashboardReasonCount> Reasons);

public sealed record DashboardReasonCount(string ReasonCode, int Count);

public sealed record DashboardAadeQueue(int Scans, int Accepted, int Waiting, int GivenUp);

/// <summary>
/// A period-over-period change ready for display. <see cref="Tone"/> is good, bad or neutral —
/// it describes whether the change is desirable, not its direction.
/// </summary>
public sealed record DashboardDelta(string Text, string Tone, string Title);
