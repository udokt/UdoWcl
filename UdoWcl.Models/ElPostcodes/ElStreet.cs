namespace UdoWcl.Models.ElPostcodes;

/// <summary>
/// Street row in the externally loaded <c>elpostcodes.street</c> table.
/// </summary>
public class ElStreet
{
    public long Id { get; set; }

    public string Postcode { get; set; } = null!;

    public string? Street { get; set; }

    public string? NumberRange { get; set; }

    public ElPostcode? ElPostcode { get; set; }
}
