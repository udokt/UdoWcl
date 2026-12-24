namespace UdoWcl.Models.Entities;

/// <summary>
/// Append-only record of a single tier (MemberCategory) change for a member. Rows are never
/// updated. <see cref="Member.CategoryId"/> is only a materialised view of the member's current
/// tier — this table is the authoritative history, so any historical or causal tier analysis
/// ("when did this member reach Gold?", "how many members downgraded last quarter?") can be
/// reconstructed without replaying the whole <see cref="MemberTransaction"/> ledger. Write rows
/// exclusively through <see cref="Services.IPointsEngine.CheckTierAsync"/> — never assign
/// <see cref="Member.CategoryId"/> directly — so the current tier and the history can never
/// drift apart.
/// </summary>
public class MemberTierHistory
{
    public long Id { get; set; }
    public int MemberId { get; set; }
    public int CompanyId { get; set; }

    /// <summary>Null means the member had no tier before this change.</summary>
    public int? PreviousCategoryId { get; set; }

    /// <summary>Null means the member lost/dropped out of every tier (e.g. rolling window expired).</summary>
    public int? NewCategoryId { get; set; }

    public DateTime ChangedAt { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Why the tier changed, e.g. the triggering <c>MemberTransaction.TransactionKind</c>
    /// ("PointsEarned", "ManualAdjustment", "BirthdayBonus", "PointsExpired") or "ForcedEvaluation".
    /// </summary>
    public string Reason { get; set; } = null!;

    public Member Member { get; set; } = null!;
    public MemberCategory? PreviousCategory { get; set; }
    public MemberCategory? NewCategory { get; set; }
}
