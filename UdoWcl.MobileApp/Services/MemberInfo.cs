namespace UdoWcl.MobileApp.Services;

public record MemberInfo(
    int MemberId,
    string MobileNumber,
    string? FirstName,
    string? LastName,
    int CompanyId,
    int TotalUsablePoints,
    int? CategoryId = null
);
