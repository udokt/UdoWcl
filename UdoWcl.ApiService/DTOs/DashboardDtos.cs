namespace UdoWcl.ApiService.DTOs;

/// <summary>
/// Homepage figures for one company and one reporting period. Periods follow Greek calendar days.
/// <see cref="From"/>/<see cref="To"/> are the exact UTC bounds (To exclusive); <see cref="FirstDay"/>/<see cref="LastDay"/>
/// are the inclusive Greek dates for display. <see cref="FinalOn"/> is the first Greek date on which
/// late scans can no longer add receipts dated inside the period.
/// <see cref="PendingReceipts"/> counts receipts still being retried with AADE that were queued since the period started.
/// </summary>
public sealed record DashboardOverviewResponse(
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

/// <summary>A count for the selected period and the period of equal length before it.</summary>
public sealed record DashboardCountMetric(long Current, long Previous);

/// <summary>A euro amount for the selected period and the period of equal length before it.</summary>
public sealed record DashboardMoneyMetric(decimal Current, decimal Previous);

/// <summary>
/// Share of decided scans in the period that failed. A scan is decided when it was accepted or
/// rejected on the spot, or when it was queued for AADE and has since been accepted or given up.
/// <see cref="RatePercent"/> is null when no scan was decided, so an empty period is not a perfect 0%.
/// Repeat scans of an already known receipt (<see cref="Repeats"/>) and queue entries still waiting
/// are left out. <see cref="Reasons"/> breaks <see cref="Rejected"/> down by reason code, largest first.
/// </summary>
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

/// <summary>Rejected scans for one reason code. "AadeGivenUp" = queued for AADE, never accepted.</summary>
public sealed record DashboardReasonCount(string ReasonCode, int Count);

/// <summary>
/// Scans in the period that were queued for AADE, and where their queue entries stand now.
/// <see cref="Scans"/> can exceed the sum when a queue entry no longer exists (e.g. GDPR deletion).
/// </summary>
public sealed record DashboardAadeQueue(int Scans, int Accepted, int Waiting, int GivenUp);
