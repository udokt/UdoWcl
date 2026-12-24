using System.ComponentModel.DataAnnotations;

namespace UdoWcl.Models.Entities;

public class AppUserRefreshToken
{
    public int Id { get; set; }
    public string AppUserId { get; set; } = null!;
    public AppUser? AppUser { get; set; }

    // SHA-256 hash of the raw refresh token (store only hashes)
    [Required]
    public string TokenHash { get; set; } = null!;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAt { get; set; }
    public DateTime? RevokedAt { get; set; }

    // When rotating: store the hash of the token that replaced this one
    public string? ReplacedByTokenHash { get; set; }
}
