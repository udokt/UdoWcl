namespace UdoWcl.Web.Models;

public record QivosMigrationResultDto(
    int Total,
    int Inserted,
    int Skipped,
    bool IsDryRun,
    /// <summary>Error type label → count of affected records.</summary>
    Dictionary<string, int> ErrorSummary,
    /// <summary>First 50 raw error samples for detail inspection.</summary>
    List<string> FirstErrors
);

public record PointsExpiryBackfillResultDto(
    bool IsDryRun,
    int MembersProcessed,
    int LotsUpdated,
    long PointsReleasedFromExpiry,
    int AnomalyCount,
    List<PointsExpiryBackfillAnomalyDto> Anomalies,
    List<string> Errors
);

public record PointsExpiryBackfillAnomalyDto(int MemberId, int CompanyId, int ExcessTrimmed, string Reason);
