using UdoWcl.Models.Entities.Base;

namespace UdoWcl.Models.Entities;

public class ProductCategory : BaseEntity
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    /// <summary>e.g. Unleaded, Diesel, LPG</summary>
    public string Name { get; set; } = null!;
    public string? Description { get; set; }

    public Company Company { get; set; } = null!;
    public ICollection<PointsRule> PointsRules { get; set; } = [];
    public ICollection<Receipt> Receipts { get; set; } = [];
}
