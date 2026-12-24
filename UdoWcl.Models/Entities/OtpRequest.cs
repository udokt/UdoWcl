namespace UdoWcl.Models.Entities;

public class OtpRequest
{
    public int Id { get; set; }
    public string MobileNumber { get; set; } = null!;
    public string OtpCode { get; set; } = null!;
    /// <summary>MemberRegister | MemberLogin | PasswordReset</summary>
    public string Purpose { get; set; } = null!;
    public bool IsUsed { get; set; } = false;
    public DateTime ExpiresAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    /// <summary>easysms.gr smsId for this OTP send, used to correlate provider delivery reports.</summary>
    public string? ProviderMessageId { get; set; }
    /// <summary>Wrong guesses made against this code. The code is invalidated once it reaches
    /// <c>OtpSecurity:MaxAttemptsPerCode</c> (Enforce mode). Also feeds the per-mobile lockout.</summary>
    public int FailedAttempts { get; set; }
    /// <summary>When the last wrong guess against this code was made; drives the per-mobile lockout window.</summary>
    public DateTime? LastFailedAt { get; set; }
}
