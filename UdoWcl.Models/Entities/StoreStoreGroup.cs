using UdoWcl.Models.Entities.Base;

namespace UdoWcl.Models.Entities;

public class StoreStoreGroup : BaseEntity
{
    public int Id { get; set; }
    public int StoreId { get; set; }
    public int StoreGroupId { get; set; }

    public Store Store { get; set; } = null!;
    public StoreGroup StoreGroup { get; set; } = null!;
}
