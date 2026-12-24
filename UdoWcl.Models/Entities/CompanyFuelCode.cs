namespace UdoWcl.Models.Entities;

/// <summary>
/// Company-level registry of recognised fuel product codes.
/// When a receipt's FuelCode matches an entry here the receipt is
/// classified as a fuel receipt and PerLitre points rules apply;
/// otherwise PerEuro rules apply.
/// </summary>
public class CompanyFuelCode
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    /// <summary>
    /// When null the code is generic (e.g. the AADE set) and applies to every store in the company.
    /// When set the code is specific to one store (a provider's custom name for the same fuel).
    /// </summary>
    public int? StoreId { get; set; }
    /// <summary>e.g. "ΑΜΟΛΥΒΔΗ", "ΠΕΤΡΕΛΑΙΟ", "LPG", "95", "98"</summary>
    public string FuelCode { get; set; } = null!;
    public string? Description { get; set; }

    public Company Company { get; set; } = null!;
    public Store? Store { get; set; }
}
