using UdoWcl.Models.Entities.Base;

namespace UdoWcl.Models.Entities;

public class TaxMachine : BaseEntity
{
    public string SerialNumber { get; set; } = null!;
    public int StoreId { get; set; }
    public bool IsActive { get; set; } = true;

    public Store Store { get; set; } = null!;
    public ICollection<Receipt> Receipts { get; set; } = [];
    public ICollection<PendingReceipt> PendingReceipts { get; set; } = [];
}
