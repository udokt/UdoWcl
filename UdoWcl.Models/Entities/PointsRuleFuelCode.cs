namespace UdoWcl.Models.Entities;

/// <summary>
/// Scopes a PointsRule to one or more fuel product codes.
/// A rule with no fuel code rows applies to all fuel types.
/// </summary>
public class PointsRuleFuelCode
{
    public int Id { get; set; }
    public int PointsRuleId { get; set; }
    /// <summary>e.g. "95", "98", "DIESEL", "LPG", "SUPER"</summary>
    public string FuelCode { get; set; } = null!;

    public PointsRule Rule { get; set; } = null!;
}
