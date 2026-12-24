namespace UdoWcl.ApiService.DTOs;

// ── Paged wrapper ────────────────────────────────────────────────────────────

public record QivosPagedResult<T>(IEnumerable<T> Items, int TotalCount, int Page, int PageSize)
{
    public int TotalPages => (int)Math.Ceiling(TotalCount / (double)PageSize);
}

// ── Stats ────────────────────────────────────────────────────────────────────

public record QivosStatsDto(
    // Members
    int TotalMembers,
    int ActiveLast30Days,
    int ActiveLast60Days,
    int ActiveLast90Days,
    // Consent
    int ConsentAll,      // opted in to all 3 (sms + email + vibe)
    int ConsentPartial,  // opted in to 1 or 2
    int ConsentNone,     // opted out of everything
    // Category
    int ProfessionalMembers,
    // Breakdown by category
    IEnumerable<QivosCategoryCountDto> CategoryBreakdown
);

public record QivosCategoryCountDto(string Category, int Count);

// ── Member ───────────────────────────────────────────────────────────────────

public record QivosMemberSummaryDto(
    Guid MemberQid,
    string? FirstName,
    string? LastName,
    string? TelephoneNumber,
    string? Email,
    string? CardNumber,
    string? MemberCategory,
    int? PointBalance,
    int? LifetimePoints,
    DateOnly? RegistrationDate
);

public record QivosMemberDetailDto(
    Guid MemberQid,
    string? FirstName,
    string? LastName,
    string? Gender,
    string? TelephoneNumber,
    string? Email,
    string? CardNumber,
    DateOnly? DateOfBirth,
    string? City,
    string? Region,
    DateOnly? RegistrationDate,
    string? RegistrationStore,
    string? MemberCategory,
    int? PointBalance,
    int? LifetimePoints,
    string? SmsOptOut,
    DateTime? SmsOptOutDate,
    string? ViberOptOut,
    DateTime? ViberOptOutDate,
    string? EmailOptOut,
    DateTime? EmailOptOutDate
);

// ── PointLog ─────────────────────────────────────────────────────────────────

public record QivosPointLogDto(
    int? LoyaltyMemberId,
    DateTime LogDate,
    int Points,
    string? PointSource,
    DateOnly? ExpirationDate,
    int ExpiredPoints,
    DateTime? ExpiredDate,
    string? Remarks,
    string? InvoiceNumber,
    DateTime? InvoiceDate,
    string? StoreCode,
    string? TransactionStore
);

// ── Coupon ───────────────────────────────────────────────────────────────────

public record QivosCouponDto(
    int CouponId,
    string CouponCode,
    string? CouponSetTitle,
    DateOnly CouponGivenDate,
    DateOnly? CouponUsedDate,
    bool IsUsed
);

// ── Transaction ──────────────────────────────────────────────────────────────

public record QivosTransactionDto(
    int Id,
    string? ScanInvoiceId,
    DateTime? InvoiceDate,
    DateTime ScanDate,
    decimal? CashAmount,
    decimal? GrandTotal,
    string? StoreCode,
    string? TransactionStore,
    string? FuelCode,
    string? QrCodeUrl
);

// ── Migration ────────────────────────────────────────────────────────────────────────────────────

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
