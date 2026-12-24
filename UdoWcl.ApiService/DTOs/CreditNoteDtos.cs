namespace UdoWcl.ApiService.DTOs;

public record CreditNoteGroupsDto(
    IReadOnlyList<CreditNoteGroupOptionDto> Groups,
    int DefaultYear,
    int DefaultMonth,
    int CurrentYear);

public record CreditNoteGroupOptionDto(int Id, string Name);

public record CreditNoteStoreOptionDto(int Id, string Name);

public record CreditNoteReportDto(
    string StoreName,
    string GroupName,
    int Year,
    int Month,
    int TotalCount,
    decimal TotalValue,
    decimal TotalCredit,
    IReadOnlyList<CreditNoteSummaryRowDto> Summary,
    IReadOnlyList<CreditNoteDetailRowDto> Details);

public record CreditNoteSummaryRowDto(
    string CouponName,
    int Count,
    decimal TotalValue,
    decimal CreditValue);

public record CreditNoteDetailRowDto(
    int Sequence,
    string CouponName,
    string? CouponCode,
    DateTime RedeemedAt,
    decimal Value);
