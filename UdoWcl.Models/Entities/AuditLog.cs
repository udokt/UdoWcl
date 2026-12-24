namespace UdoWcl.Models.Entities;

/// <summary>
/// Append-only change trail. Rows are never updated or deleted, and deliberately keep no
/// foreign keys — <see cref="EntityName"/> + <see cref="EntityId"/> form a loose polymorphic
/// pointer so the trail outlives the row it describes (which matters for GDPR deletions).
/// <para>
/// COVERAGE IS PARTIAL. Only loyalty-programme configuration is recorded — <c>RewardScheme</c>,
/// <c>MemberCategory</c> and <c>PointsRule</c> — written automatically by
/// <c>AuditSaveChangesInterceptor</c> on update and delete. Do not assume any other entity is
/// audited here.
/// </para>
/// <para>
/// Points changes are NOT recorded in this table: <c>MemberTransaction</c> already provides a
/// richer, typed, queryable trail via <c>CreatedByUserId</c>, <c>TransactionKind</c> and
/// <c>Notes</c>. Use that instead for "who credited these points".
/// </para>
/// </summary>
public class AuditLog
{
    public int Id { get; set; }
    public int? CompanyId { get; set; }
    public string? UserId { get; set; }
    /// <summary>Create | Update | Delete | Login | ManualPointsAdjustment | etc.</summary>
    public string Action { get; set; } = null!;
    public string EntityName { get; set; } = null!;
    public string? EntityId { get; set; }
    public string? OldValues { get; set; }
    public string? NewValues { get; set; }
    public string? IpAddress { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
