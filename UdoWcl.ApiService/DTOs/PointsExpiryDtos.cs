namespace UdoWcl.ApiService.DTOs;

/// <summary>Outcome of a <c>PointsExpiryBackfillService</c> run.</summary>
/// <param name="PointsReleasedFromExpiry">
/// Points in still-open lots that the old logic would have expired but that were in fact already
/// spent (sum of Points - RemainingPoints over open lots).
/// </param>
/// <param name="Anomalies">First 200 anomalies.</param>
/// <param name="Errors">First 50 per-member errors.</param>
public record PointsExpiryBackfillResultDto(
    bool IsDryRun,
    int MembersProcessed,
    int LotsUpdated,
    long PointsReleasedFromExpiry,
    int AnomalyCount,
    List<PointsExpiryBackfillAnomalyDto> Anomalies,
    List<string> Errors);

/// <summary>
/// The replayed open lots held more points than the member's current balance, so the
/// soonest-expiring lots were trimmed by <paramref name="ExcessTrimmed"/>. Typically the member had
/// already lost points to the old over-expiry logic - candidates for a later correction.
/// </summary>
public record PointsExpiryBackfillAnomalyDto(int MemberId, int CompanyId, int ExcessTrimmed, string Reason);