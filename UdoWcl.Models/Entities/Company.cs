using UdoWcl.Models.Entities.Base;

namespace UdoWcl.Models.Entities;

public class Company : BaseEntity
{
    public int Id { get; set; }
    public string Name { get; set; } = null!;
    public string VatNumber { get; set; } = null!;
    public string Email { get; set; } = null!;
    public string Phone { get; set; } = null!;
    public string? LogoUrl { get; set; }
    public string? PrimaryColour { get; set; }
    public string? SecondaryColour { get; set; }
    public string? ProgramName { get; set; }
    public bool IsActive { get; set; } = true;

    public ICollection<Store> Stores { get; set; } = [];
    public ICollection<Member> Members { get; set; } = [];
    public ICollection<MemberCategory> MemberCategories { get; set; } = [];
    public ICollection<ProductCategory> ProductCategories { get; set; } = [];
    public ICollection<PointsRule> PointsRules { get; set; } = [];
    public ICollection<RewardType> RewardTypes { get; set; } = [];
    public ICollection<Campaign> Campaigns { get; set; } = [];
}
