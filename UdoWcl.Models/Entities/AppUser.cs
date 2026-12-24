using Microsoft.AspNetCore.Identity;

namespace UdoWcl.Models.Entities;

public class AppUser : IdentityUser
{
    /// <summary>PlatformAdmin | Operator</summary>
    public string UserType { get; set; } = null!;
    public string? FirstName { get; set; }
    public string? LastName { get; set; }
    public int? CompanyId { get; set; }
    public int? StoreId { get; set; }
    public bool IsActive { get; set; } = true;

    /// <summary>
    /// Set when a staff account was deleted but had to be kept (anonymised) because past records
    /// (transactions, redemptions, audit rows...) still reference it. Such users never appear in lists
    /// and can never sign in again.
    /// </summary>
    public DateTime? DeletedAt { get; set; }

    public Company? Company { get; set; }
    public Store? Store { get; set; }
}
