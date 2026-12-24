using UdoWcl.Models.Entities.Base;

namespace UdoWcl.Models.Entities;

public class PointsRule : BaseEntity
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public string Name { get; set; } = null!;
    public string? Description { get; set; }
    /// <summary>PerLitre | PerEuro | Birthday | Registration | Referral</summary>
    public string TriggerType { get; set; } = null!;
    /// <summary>null = applies to all product categories</summary>
    public int? ProductCategoryId { get; set; }
    /// <summary>null = applies to all member tiers</summary>
    public int? MemberCategoryId { get; set; }
    public decimal BasePointsPerUnit { get; set; } = 1;
    public decimal Multiplier { get; set; } = 1.0m;
    /// <summary>litre | euro</summary>
    public string? Unit { get; set; }
    public int BonusPoints { get; set; } = 0;
    /// <summary>Higher priority is evaluated first when multiple rules match</summary>
    public int Priority { get; set; } = 0;
    public DateTime? ValidFrom { get; set; }
    public DateTime? ValidTo { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>Optional link to the scheme that owns this rule.</summary>
    public int? SchemeId { get; set; }

    public Company Company { get; set; } = null!;
    public ProductCategory? ProductCategory { get; set; }
    public MemberCategory? MemberCategory { get; set; }
    public RewardScheme? Scheme { get; set; }
    /// <summary>Fuel code restrictions. Empty = applies to all fuel types.</summary>
    public ICollection<PointsRuleFuelCode> FuelCodes { get; set; } = [];
    /// <summary>Stores where this rule must not match. Empty = applies to every store.</summary>
    public ICollection<PointsRuleExcludedStore> ExcludedStores { get; set; } = [];
}
