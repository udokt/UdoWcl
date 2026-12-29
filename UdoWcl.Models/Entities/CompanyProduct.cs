namespace UdoWcl.Models.Entities;

/// <summary>
/// A distinct product name seen on the company's receipts, shared by every line that carries it.
/// Removing a name clears <see cref="Name"/> and <see cref="NormalizedName"/> but keeps the row, so the
/// next scan matches <see cref="NameHash"/> and the name does not come back.
/// </summary>
public class CompanyProduct
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    /// <summary>SHA-256 (hex) of the normalised name; unique per company. See <c>ProductNameNormalizer</c>.</summary>
    public string NameHash { get; set; } = null!;
    /// <summary>Name as first seen. Null once removed.</summary>
    public string? Name { get; set; }
    /// <summary>Normalised name, for searching. Null once removed.</summary>
    public string? NormalizedName { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Company Company { get; set; } = null!;
}
