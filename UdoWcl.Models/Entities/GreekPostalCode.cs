namespace UdoWcl.Models.Entities;

/// <summary>
/// Greek postal code lookup entry — seeded from the open dataset at
/// https://github.com/drk1wi/postalcodesGR
/// </summary>
public class GreekPostalCode
{
    /// <summary>5-digit Greek postal code (TK), e.g. "15125".</summary>
    public string Code { get; set; } = null!;
    /// <summary>City / area name (πόλη), e.g. "Μαρούσι".</summary>
    public string City { get; set; } = null!;
    /// <summary>Municipality (δήμος), e.g. "Αμαρουσίου".</summary>
    public string Municipality { get; set; } = null!;
    /// <summary>Regional unit (περιφερειακή ενότητα), e.g. "Βόρειος Τομέας Αθηνών".</summary>
    public string RegionalUnit { get; set; } = null!;
    /// <summary>Region / periphery (περιφέρεια), e.g. "Αττική".</summary>
    public string Region { get; set; } = null!;
}
