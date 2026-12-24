namespace UdoWcl.Models.Entities;

/// <summary>Marketing channel a consent decision applies to.</summary>
public enum ConsentChannel
{
    Sms = 0,
    Email = 1,
    Viber = 2
}

/// <summary>Where a consent decision originated.</summary>
public enum ConsentSource
{
    /// <summary>Captured during member registration.</summary>
    Registration = 0,
    /// <summary>Captured on the /join/{token} profile completion page.</summary>
    ProfileCompletion = 1,
    /// <summary>Changed by the member themselves (mobile app / web profile).</summary>
    MemberSelfService = 2,
    /// <summary>Changed on the member's behalf by an operator or platform admin.</summary>
    Operator = 3,
    /// <summary>Revoked automatically as a consequence of an account deletion request.</summary>
    AccountDeletion = 4,
    /// <summary>Inherited state imported from the legacy Qivos platform — not first-party evidence.</summary>
    Migration = 5,
    /// <summary>
    /// Reconstructed from the consent flags that existed before this history table did. Records
    /// a state, not a decision: the exact moment and actor are unknown.
    /// </summary>
    Backfill = 6,
    /// <summary>Revoked by the member via the unsubscribe link in a marketing email.</summary>
    EmailUnsubscribe = 7
}

/// <summary>Who performed the consent change.</summary>
public enum ConsentActorType
{
    Member = 0,
    AppUser = 1,
    System = 2
}

/// <summary>
/// Append-only record of a single consent decision for a single channel.
/// <para>
/// Rows are never updated. <see cref="Member"/>'s <c>ConsentSms</c>/<c>ConsentEmail</c>/
/// <c>ConsentViber</c> booleans are only a materialised view of the latest event per channel —
/// this table is the authoritative history, and any current state must be explainable by it.
/// Write rows exclusively through <c>ConsentService</c>, never by hand, so the flags, the
/// opt-out timestamps and the history can never drift apart.
/// </para>
/// <para>
/// <see cref="PolicyDocumentSlug"/>/<see cref="PolicyVersion"/> snapshot the legal document in
/// force at the moment of the decision, because the document itself is mutable and would
/// otherwise retroactively rewrite what the member agreed to. They are deliberately NULL for
/// <see cref="ConsentSource.Migration"/> rows: a member imported from a legacy system never saw
/// this platform's policy, and stamping a version onto them would manufacture false evidence.
/// </para>
/// </summary>
public class MemberConsentEvent
{
    public long Id { get; set; }
    public int MemberId { get; set; }
    public int CompanyId { get; set; }

    public ConsentChannel Channel { get; set; }

    /// <summary>True = opted in, false = opted out.</summary>
    public bool Granted { get; set; }

    /// <summary>
    /// When the decision was made. Normally the server time of the request, but may be an
    /// imported or inferred value for <see cref="ConsentSource.Migration"/> rows — in which case
    /// <see cref="Notes"/> says so.
    /// </summary>
    public DateTime OccurredAt { get; set; } = DateTime.UtcNow;

    public ConsentSource Source { get; set; }

    public ConsentActorType ActorType { get; set; }

    /// <summary>Identity user ID when <see cref="ActorType"/> is <see cref="ConsentActorType.AppUser"/>.</summary>
    public string? ActorUserId { get; set; }

    /// <summary>Slug of the legal document in force, e.g. "terms". NULL when none applied.</summary>
    public string? PolicyDocumentSlug { get; set; }

    /// <summary>Version string of the legal document in force at the time of the decision.</summary>
    public string? PolicyVersion { get; set; }

    /// <summary>Request IP. Redacted on GDPR purge; the decision itself is retained as evidence.</summary>
    public string? IpAddress { get; set; }

    /// <summary>Free-text provenance note — used to flag inferred or imported timestamps.</summary>
    public string? Notes { get; set; }

    public Member Member { get; set; } = null!;
}
