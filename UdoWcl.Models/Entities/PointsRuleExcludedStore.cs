namespace UdoWcl.Models.Entities;

/// <summary>
/// Stores where a <see cref="PointsRule"/> must not match.
/// A rule with no exclusion rows applies to every store.
/// An excluded store falls through to the next matching rule.
/// </summary>
public class PointsRuleExcludedStore
{
    public int Id { get; set; }
    public int PointsRuleId { get; set; }
    public int StoreId { get; set; }

    public PointsRule Rule { get; set; } = null!;
    public Store Store { get; set; } = null!;
}
