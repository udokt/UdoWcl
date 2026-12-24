namespace UdoWcl.Models.Entities;

public class CampaignAudience
{
    public int Id { get; set; }
    public int CampaignId { get; set; }
    /// <summary>All | Category | Store | PointsRange | BirthMonth | InactiveDays | RegSource | City</summary>
    public string FilterType { get; set; } = null!;
    public string FilterValue { get; set; } = null!;

    public Campaign Campaign { get; set; } = null!;
}
