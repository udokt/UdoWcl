namespace UdoWcl.Models.Entities;

/// <summary>
/// One row per campaign per experiment group, written by the nightly evidence step.
/// Counts purchases (cycles), not coupon rows, and keeps the before-period the same
/// length as the days elapsed in the window. Overwritten each night until the result is final.
/// </summary>
public class CampaignGroupMeasure
{
    public int Id { get; set; }
    public int CampaignId { get; set; }

    /// <summary><see cref="CampaignAssignment.GroupTreatment"/> | <see cref="CampaignAssignment.GroupControl"/>.</summary>
    public string Group { get; set; } = null!;

    public int AssignedCount { get; set; }
    public int DeliveredCount { get; set; }

    /// <summary>Qualifying purchases (one per cycle), not coupon rows.</summary>
    public int QualifyingPurchases { get; set; }
    public int MembersQualified { get; set; }

    public int UsedPurchases { get; set; }
    public int ExpiredPurchases { get; set; }
    public int OpenPurchases { get; set; }
    public int LostToOtherPurchases { get; set; }
    public int VoidedPurchases { get; set; }

    /// <summary>Distinct members who used a coupon. Zero for a fuel-rule campaign.</summary>
    public int MembersUsed { get; set; }

    public decimal CashCollected { get; set; }
    public decimal ProductCost { get; set; }
    public int UnknownCostCount { get; set; }

    /// <summary>Members who saw or opened the offer card in the app. Context only, not a result.</summary>
    public int OfferCardViewers { get; set; }

    public int Visits { get; set; }
    public decimal Spend { get; set; }
    public decimal Litres { get; set; }

    public int BeforeVisits { get; set; }
    public decimal BeforeSpend { get; set; }
    public decimal BeforeLitres { get; set; }

    /// <summary>Length of the equal before-period, in whole days.</summary>
    public int BeforeDays { get; set; }

    public DateTime ComputedAt { get; set; }

    public Campaign Campaign { get; set; } = null!;
}
