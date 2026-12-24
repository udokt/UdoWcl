namespace UdoWcl.Models.Entities;

/// <summary>
/// Nightly copy of a campaign result that is not yet final. Final results are not copied again;
/// the frozen <see cref="CampaignResult"/> row is the record.
/// </summary>
public class CampaignResultSnapshot
{
    public int Id { get; set; }
    public int CampaignId { get; set; }
    public DateTime ComputedAt { get; set; }
    public int MeasurementVersion { get; set; }
    public string Status { get; set; } = null!;
    public string? EvidenceLabel { get; set; }
    public string? OutcomeKind { get; set; }

    public int SentCount { get; set; }
    public int ControlCount { get; set; }
    public int TreatmentOutcome { get; set; }
    public int ControlOutcome { get; set; }

    public double? RateDifferenceLow { get; set; }
    public double? RateDifferenceHigh { get; set; }
    public decimal? SpendDifferenceLow { get; set; }
    public decimal? SpendDifferenceHigh { get; set; }
    public decimal? NetValueEstimate { get; set; }

    public DateTime? WindowStart { get; set; }
    public DateTime? WindowEnd { get; set; }

    /// <summary>Legacy headline figures, copied so the history shows what the old page displayed.</summary>
    public decimal IncrementalRevenue { get; set; }
    public decimal NetValue { get; set; }

    public Campaign Campaign { get; set; } = null!;
}
