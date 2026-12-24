namespace UdoWcl.ApiService.Options;

/// <summary>
/// Config-driven App Store / Play Console reviewer login bypass (H-04).
/// When both <see cref="Mobile"/> and <see cref="Otp"/> are set, MemberLogin (and the
/// pre-login VerifyOtp check) will always succeed for this mobile+otp pair, without
/// creating or reading any OtpRequests row. A matching active Member is seeded at
/// startup by DbSeeder so the login can actually complete.
/// </summary>
public class ReviewerOptions
{
    public string? Mobile { get; set; }
    public string? Otp { get; set; }
    public int CompanyId { get; set; } = 1;
    public string FirstName { get; set; } = "App";
    public string LastName { get; set; } = "Reviewer";

    /// <summary>Feature is on only when both Mobile and Otp are configured (no separate flag).</summary>
    public bool IsEnabled => !string.IsNullOrWhiteSpace(Mobile) && !string.IsNullOrWhiteSpace(Otp);
}
