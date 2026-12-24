namespace UdoWcl.Models.Entities;

public class PointsExpiry
{
    public int Id { get; set; }
    public int MemberId { get; set; }
    /// <summary>Original amount of the lot. Never changes after creation.</summary>
    public int Points { get; set; }
    /// <summary>
    /// Points of this lot not yet spent or expired. Spends consume lots soonest-expiring first
    /// (PointsEngine.ApplyDeltaAsync) and expiry removes only this amount (PointsExpiryJob).
    /// <c>null</c> = legacy lot not yet rebuilt by PointsExpiryBackfillService; such lots are
    /// neither consumed nor expired until the backfill has set them.
    /// </summary>
    public int? RemainingPoints { get; set; }
    public DateTime ExpiresAt { get; set; }
    public bool IsExpired { get; set; } = false;
    public DateTime? ProcessedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Member Member { get; set; } = null!;
}
