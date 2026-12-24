using UdoWcl.Models.Entities.Base;

namespace UdoWcl.Models.Entities;

public class LegalDocument : BaseEntity
{
    public int Id { get; set; }

    /// <summary>URL-friendly identifier, e.g. "terms", "privacy".</summary>
    public string Slug { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    /// <summary>Full HTML content of the document.</summary>
    public string HtmlContent { get; set; } = string.Empty;

    /// <summary>Display version string, e.g. "Ιανουάριος 2025".</summary>
    public string Version { get; set; } = string.Empty;

    /// <summary>Identity user ID of last editor (nullable).</summary>
    public string? UpdatedByUserId { get; set; }
}
