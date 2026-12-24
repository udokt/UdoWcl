namespace UdoWcl.Models.Entities;

using UdoWcl.Models.Enums;

/// <summary>Outcome of a single receipt scan attempt.</summary>
public enum ScanAttemptOutcome
{
    Accepted = 0,
    Rejected = 1
}

/// <summary>
/// Append-only audit record of every receipt scan attempt (accepted or rejected), used to
/// investigate scanning issues raised by stores/members and to spot abuse patterns.
/// <para>
/// Written directly from <c>ReceiptService.ScanAsync</c> for every outcome — not just failures —
/// so acceptance rates and rejection-reason trends can be measured over time.
/// </para>
/// <para>
/// Deliberately keeps the raw QR payload and the raw member identifier supplied by the caller,
/// since investigating a scan failure often requires re-parsing the exact QR the member scanned.
/// These two fields are PII/quasi-PII: when a member is GDPR-deleted, <c>DeletionPurgeJob</c>
/// nulls them out on this member's rows (see its handling of other PII-bearing audit tables such
/// as <see cref="MemberConsentEvent"/>). Rows are otherwise never updated.
/// </para>
/// </summary>
public class ReceiptScanAttempt
{
    public long Id { get; set; }

    public int CompanyId { get; set; }

    /// <summary>Resolved member, when the mobile number in the request matched one.</summary>
    public int? MemberId { get; set; }

    /// <summary>Resolved store, when the receipt's tax machine could be matched to one.</summary>
    public int? StoreId { get; set; }

    /// <summary>aade | epsilonnet | parochos | s1ecos | eskap — null when the QR could not be parsed at all.</summary>
    public string? Provider { get; set; }

    public ScanAttemptOutcome Outcome { get; set; }

    /// <summary>Stable code identifying success ("Accepted") or the specific rejection reason
    /// (e.g. "TaxMachineNotRegistered", "MemberNotFound") — mirrors the error codes returned
    /// by <c>ReceiptService.ScanAsync</c>.</summary>
    public string ReasonCode { get; set; } = null!;

    /// <summary>The receipt's own date/time as parsed from the QR — null when parsing failed
    /// before that could be extracted.</summary>
    public DateTime? EventTimeUtc { get; set; }

    /// <summary>Server receive time — always trustworthy, even when <see cref="EventTimeUtc"/> is not available.</summary>
    public DateTime IngestedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>PosTerminal | AndroidApp | IosApp | WebOperator | WebMember</summary>
    public ScanSource ScanSource { get; set; }

    /// <summary>The Id of the Receipt row created when this attempt was accepted. Null on rejection.</summary>
    public string? ReceiptId { get; set; }

    /// <summary>Raw QR URL as submitted by the caller. Redacted (set to null) on GDPR deletion of the member.</summary>
    public string? RawQrPayload { get; set; }

    /// <summary>Raw mobile number as submitted by the caller. Redacted (set to null) on GDPR deletion of the member.</summary>
    public string? RawMemberIdentifier { get; set; }
}
