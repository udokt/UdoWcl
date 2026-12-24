namespace UdoWcl.MobileApp.Services;

public record MemberAuthResult(
    string Token,
    int MemberId,
    string MobileNumber,
    string? FirstName,
    string? LastName,
    int TotalUsablePoints,
    int CompanyId,
    string? RefreshToken,
    DateTime AccessTokenExpiresAt
);
