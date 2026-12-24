namespace UdoWcl.Models.Entities;

/// <summary>
/// Scopes a SpecialOffer to one or more fuel product codes.
/// An offer with no fuel code rows applies to all fuel types.
/// </summary>
public class SpecialOfferFuelCode
{
    public int Id { get; set; }
    public int SpecialOfferId { get; set; }
    /// <summary>e.g. "95", "98", "DIESEL", "LPG", "SUPER"</summary>
    public string FuelCode { get; set; } = null!;

    public SpecialOffer Offer { get; set; } = null!;
}
