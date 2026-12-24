using UdoWcl.Models.Entities.Base;

namespace UdoWcl.Models.Entities;

public class StoreGroup : BaseEntity
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public string Name { get; set; } = null!;
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;

    public Company Company { get; set; } = null!;
    public ICollection<StoreStoreGroup> StoreStoreGroups { get; set; } = [];
}
