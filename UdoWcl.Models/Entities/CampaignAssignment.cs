namespace UdoWcl.Models.Entities;

/// <summary>
/// Immutable record of the experiment group a member was randomized into when a campaign was
/// dispatched. Written once, in the same SaveChanges as the control holdout, and never updated.
/// <para>
/// This is the authoritative intent-to-treat assignment: <see cref="NotificationLog"/> only
/// records what happened at send time, so a treatment member skipped by the send job (consent
/// withdrawn, deactivated, missing address) would otherwise leave no trace of having been
/// assigned. Recovery/resume re-dispatches from these rows rather than re-querying the audience,
/// so late-joining members can never leak into a running experiment.
/// </para>
/// </summary>
public class CampaignAssignment
{
    public const string GroupTreatment = "Treatment";
    public const string GroupControl = "Control";

    public int Id { get; set; }
    public int CampaignId { get; set; }
    public int MemberId { get; set; }

    /// <summary><see cref="GroupTreatment"/> | <see cref="GroupControl"/>.</summary>
    public string Group { get; set; } = null!;

    /// <summary>UTC instant of randomization.</summary>
    public DateTime AssignedAt { get; set; }

    public Campaign Campaign { get; set; } = null!;
    public Member Member { get; set; } = null!;
}
