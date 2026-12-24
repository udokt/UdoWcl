using UdoWcl.Models.Entities.Base;

namespace UdoWcl.Models.Entities;

/// <summary>
/// A "choice" deal: one qualifying purchase unlocks every option (a <see cref="SpecialOffer"/>
/// with <see cref="SpecialOffer.PackageId"/> = this id) and the member picks one at POS
/// (e.g. "25 L → large windscreen fluid for €4 OR small one for €1").
///
/// The package owns the unlock rule — trigger, fuel codes, window, tier, active flag and
/// per-member limits — and copies it onto every option, so the issuing engine, POS and the
/// mobile apps keep reading plain offers. Options keep their own product, price, unit cost,
/// display priority and per-station stock / on-off switch. Station membership is shared:
/// every option has a participation row for every station in the package.
/// </summary>
public class SpecialOfferPackage : BaseEntity
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public string Name { get; set; } = null!;
    public string? Description { get; set; }

    // ── Shared unlock rule (copied onto every option) ─────────────────────────────

    /// <summary>MinLitres | MinSpend</summary>
    public string TriggerType { get; set; } = "MinLitres";
    public decimal TriggerThreshold { get; set; }

    /// <summary>Fuel code restrictions. Empty = all fuel types.</summary>
    public List<string> FuelCodes { get; set; } = [];

    /// <summary>Per-member caps, counted across all options of the package.</summary>
    public int? MaxUsesEver { get; set; }
    public int? UsesPerWindowCount { get; set; }
    public int? UsesPerWindowDays { get; set; }

    /// <summary>Counted in qualifying purchases (cycles), not in individual option coupons.</summary>
    public int? MaxIssuesEver { get; set; }

    public int? MemberCategoryId { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime? ValidFrom { get; set; }
    public DateTime? ValidTo { get; set; }

    /// <summary>See <see cref="SpecialOffer.CouponValidHours"/>.</summary>
    public int? CouponValidHours { get; set; }

    /// <summary>PostgreSQL system column (xmin) used as an optimistic concurrency token.</summary>
    public uint Version { get; set; }

    public Company Company { get; set; } = null!;
    public MemberCategory? MemberCategory { get; set; }
    public ICollection<SpecialOffer> Options { get; set; } = [];
}
