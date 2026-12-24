namespace UdoWcl.Models.Entities;

/// <summary>
/// A single-use token sent via SMS to a POS-registered member so they can
/// complete their profile at /join/{Token} without needing an OTP.
/// The token remains valid until the member submits the profile form
/// (IsUsed = false means still open).
/// </summary>
public class MemberProfileToken
{
    public Guid Token { get; set; } = Guid.NewGuid();
    public int MemberId { get; set; }
    public int CompanyId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    /// <summary>Set to true when the member successfully submits the profile form.</summary>
    public bool IsUsed { get; set; } = false;

    public Member Member { get; set; } = null!;
}
