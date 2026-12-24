using UdoWcl.Models.Entities.Base;

namespace UdoWcl.Models.Entities;

public class FaqItem : BaseEntity
{
    public int Id { get; set; }

    /// <summary>Company tenant this FAQ belongs to.</summary>
    public int CompanyId { get; set; }
    public Company? Company { get; set; }

    public string Question { get; set; } = string.Empty;
    public string Answer { get; set; } = string.Empty;

    /// <summary>Ordering within the company.</summary>
    public int SortOrder { get; set; }

    /// <summary>If false the item is hidden from public queries.</summary>
    public bool IsActive { get; set; } = true;
}
