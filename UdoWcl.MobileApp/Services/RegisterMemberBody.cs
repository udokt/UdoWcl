namespace UdoWcl.MobileApp.Services;

public record RegisterMemberBody(
    string MobileNumber,
    string OtpCode,
    string? FirstName,
    string? LastName,
    string? Email,
    DateTime? BirthDate = null,
    string? Address = null,
    string? City = null,
    string? PostCode = null,
    bool ConsentSms = false,
    bool ConsentEmail = false,
    bool ConsentViber = false,
    string RegSource = "MobileApp"
);
