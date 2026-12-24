namespace UdoWcl.Models.Entities;

public class BannedVat
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public int StoreId { get; set; }
    public string VatNumber { get; set; } = null!;
    public string? Comment { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string? CreatedByUserId { get; set; }

    public Company Company { get; set; } = null!;
    public Store Store { get; set; } = null!;
}
