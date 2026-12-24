namespace UdoWcl.Models.Entities;

/// <summary>
/// Per-campaign measurement summary produced post-hoc by the nightly measurement job.
/// One row per campaign (keyed unique on CampaignId). Stores both the raw counts and the
/// derived lift figures so the dashboard never recomputes and results stay auditable.
/// </summary>
public class CampaignResult
{
    public int Id { get; set; }
    public int CampaignId { get; set; }

    /// <summary>When the nightly job produced this summary.</summary>
    public DateTime ComputedAt { get; set; } = DateTime.UtcNow;

    /// <summary>The promoted PointsRule's active window (the implicit attribution window).</summary>
    public DateTime? WindowStart { get; set; }
    public DateTime? WindowEnd { get; set; }

    // ── Raw counts ────────────────────────────────────────────────────────────
    /// <summary>NotificationLog rows with Status = "Sent" (treatment group size).</summary>
    public int SentCount { get; set; }
    /// <summary>NotificationLog rows with Status = "ControlHoldout" (control group size).</summary>
    public int ControlCount { get; set; }
    /// <summary>Distinct treatment members with an attributed earn.</summary>
    public int TreatmentConverted { get; set; }
    /// <summary>Distinct control members who bought the promoted rule's product.</summary>
    public int ControlConverted { get; set; }

    // ── Derived figures ───────────────────────────────────────────────────────
    public double TreatmentRate { get; set; }
    public double ControlRate { get; set; }
    public double IncrementalConversions { get; set; }
    public decimal IncrementalRevenue { get; set; }
    public int PointsCost { get; set; }
    public decimal PointsCostEuro { get; set; }
    public decimal NetValue { get; set; }

    /// <summary>False when the sample was too small for the lift figure to be trusted.</summary>
    public bool IsSignificant { get; set; }

    // ── Evidence (version 1+). Null until the evidence step has run. ─────────
    // Legacy columns above keep the original formula. Offer campaigns must be read
    // from these fields; the legacy revenue columns are not the offer result.
    public int? MeasurementVersion { get; set; }
    /// <summary>Running | Ended | OpenEnded | Final.</summary>
    public string? Status { get; set; }
    /// <summary>Insufficient | NoClearDifference | LikelyPositive | LikelyNegative.</summary>
    public string? EvidenceLabel { get; set; }
    /// <summary>CouponUsed | RuleEarn. Which rate the difference interval describes.</summary>
    public string? OutcomeKind { get; set; }
    public double? RateDifferenceLow { get; set; }
    public double? RateDifferenceHigh { get; set; }
    public decimal? SpendDifferenceLow { get; set; }
    public decimal? SpendDifferenceHigh { get; set; }
    /// <summary>Null when offer cost is unknown or there is no held-out group.</summary>
    public decimal? NetValueEstimate { get; set; }
    /// <summary>Set once, when the result freezes. Later runs leave the new fields alone.</summary>
    public DateTime? FinalizedAt { get; set; }

    public Campaign Campaign { get; set; } = null!;
}
