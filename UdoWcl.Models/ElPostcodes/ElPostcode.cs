namespace UdoWcl.Models.ElPostcodes;

/// <summary>
/// Greek postal code in the externally loaded <c>elpostcodes.postcode</c> table.
/// </summary>
public class ElPostcode
{
    /// <summary>5-digit code. Primary key.</summary>
    public string Code { get; set; } = null!;

    /// <summary>Place / area name. Blank when <see cref="NotFound"/> is true.</summary>
    public string? Place { get; set; }

    /// <summary>True when the code was recorded but has no place or streets.</summary>
    public bool NotFound { get; set; }

    public ICollection<ElStreet> Streets { get; set; } = [];
}
