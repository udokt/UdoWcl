using UdoWcl.Models.Entities.Base;

namespace UdoWcl.Models.Entities;

public class Store : BaseEntity
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public string BusinessName { get; set; } = null!;
    public string VatNumber { get; set; } = null!;
    public string ZipCode { get; set; } = null!;
    public string Address { get; set; } = null!;
    public string City { get; set; } = null!;
    public string Region { get; set; } = null!;
    public string Phone { get; set; } = null!;
    public string Email { get; set; } = null!;
    public string? Description { get; set; }
    public string? OwnerFirstName { get; set; }
    public string? OwnerLastName { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public bool IsActive { get; set; } = true;

    public Company Company { get; set; } = null!;
    public ICollection<TaxMachine> TaxMachines { get; set; } = [];
    public ICollection<Member> RegisteredMembers { get; set; } = [];
    public ICollection<StoreStoreGroup> StoreStoreGroups { get; set; } = [];
}
