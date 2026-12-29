using Microsoft.EntityFrameworkCore;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Services;

/// <summary>
/// A requested consent change. Channels left <c>null</c> are untouched, which lets a caller
/// change one channel without implicitly restating (and re-dating) the others.
/// </summary>
public sealed record ConsentDecision
{
    public bool? Sms { get; init; }
    public bool? Email { get; init; }
    public bool? Viber { get; init; }

    public required ConsentSource Source { get; init; }
    public ConsentActorType ActorType { get; init; } = ConsentActorType.Member;
    public string? ActorUserId { get; init; }

    /// <summary>Overrides the event timestamp. Only for imported/backdated decisions.</summary>
    public DateTime? OccurredAt { get; init; }

    public string? IpAddress { get; init; }
    public string? Notes { get; init; }

    /// <summary>
    /// When false, no policy slug/version is stamped on the event. Use for decisions the member
    /// did not make against this platform's policy (e.g. imported consents).
    /// </summary>
    public bool CapturePolicyVersion { get; init; } = true;

    /// <summary>
    /// When true, an event is written even if the value did not change. Enrolment moments
    /// (registration, profile completion, import) must record the declared position — including
    /// an explicit "no" — rather than letting it look like an untouched default.
    /// </summary>
    public bool RecordUnchanged { get; init; }
}

public interface IConsentService
{
    /// <summary>
    /// The single authoritative primitive for mutating marketing consent.
    /// <para>
    /// Updates the <see cref="Member"/> flags, <c>ConsentDate</c> and the per-channel
    /// <c>*OptOutDate</c>, and appends one <see cref="MemberConsentEvent"/> per actual change.
    /// Does NOT call <c>SaveChangesAsync</c> — the caller commits, so the flag change and its
    /// history row are written in the same transaction and can never drift apart.
    /// </para>
    /// </summary>
    /// <returns>The events appended (already attached to the member).</returns>
    Task<IReadOnlyList<MemberConsentEvent>> ApplyAsync(
        Member member, ConsentDecision decision, CancellationToken ct = default);

    /// <summary>Full consent history for a member, newest first.</summary>
    Task<IReadOnlyList<MemberConsentEvent>> GetHistoryAsync(
        int companyId, int memberId, CancellationToken ct = default);
}

public class ConsentService(AppDbContext db) : IConsentService
{
    /// <summary>Slug of the legal document whose version is stamped onto consent events.</summary>
    public const string PolicyDocumentSlug = "terms";

    public async Task<IReadOnlyList<MemberConsentEvent>> ApplyAsync(
        Member member, ConsentDecision decision, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(member);
        ArgumentNullException.ThrowIfNull(decision);

        var occurredAt = Normalize(decision.OccurredAt ?? DateTime.UtcNow);

        string? policySlug = null;
        string? policyVersion = null;
        if (decision.CapturePolicyVersion)
        {
            var version = await db.LegalDocuments
                .Where(d => d.Slug == PolicyDocumentSlug)
                .Select(d => d.Version)
                .FirstOrDefaultAsync(ct);

            if (!string.IsNullOrWhiteSpace(version))
            {
                policySlug = PolicyDocumentSlug;
                policyVersion = version;
            }
        }

        var events = new List<MemberConsentEvent>(3);

        Append(ConsentChannel.Sms, decision.Sms, member.ConsentSms);
        Append(ConsentChannel.Email, decision.Email, member.ConsentEmail);
        Append(ConsentChannel.Viber, decision.Viber, member.ConsentViber);

        return events;

        void Append(ConsentChannel channel, bool? requested, bool current)
        {
            if (requested is not { } granted)
                return;

            var changed = granted != current;
            if (!changed && !decision.RecordUnchanged)
                return;

            switch (channel)
            {
                case ConsentChannel.Sms:
                    member.ConsentSms = granted;
                    if (!granted) member.SmsOptOutDate = occurredAt;
                    break;
                case ConsentChannel.Email:
                    member.ConsentEmail = granted;
                    if (!granted) member.EmailOptOutDate = occurredAt;
                    break;
                case ConsentChannel.Viber:
                    member.ConsentViber = granted;
                    if (!granted) member.ViberOptOutDate = occurredAt;
                    break;
            }

            // ConsentDate tracks the most recent opt-in on any channel, so it must never move
            // backwards when an older decision is imported.
            if (granted && (member.ConsentDate is null || occurredAt > member.ConsentDate))
                member.ConsentDate = occurredAt;

            var evt = new MemberConsentEvent
            {
                CompanyId = member.CompanyId,
                Channel = channel,
                Granted = granted,
                OccurredAt = occurredAt,
                Source = decision.Source,
                ActorType = decision.ActorType,
                ActorUserId = decision.ActorUserId,
                PolicyDocumentSlug = policySlug,
                PolicyVersion = policyVersion,
                IpAddress = decision.IpAddress,
                Notes = decision.Notes
            };

            // Added through the navigation collection, not MemberId: the member may not have an
            // identity yet (e.g. registration), and EF resolves the FK on insert either way.
            member.ConsentEvents.Add(evt);
            events.Add(evt);
        }
    }

    public async Task<IReadOnlyList<MemberConsentEvent>> GetHistoryAsync(
        int companyId, int memberId, CancellationToken ct = default)
        => await db.MemberConsentEvents
            .AsNoTracking()
            .Where(e => e.MemberId == memberId && e.CompanyId == companyId)
            .OrderByDescending(e => e.OccurredAt)
            .ThenByDescending(e => e.Id)
            .ToListAsync(ct);

    /// <summary>PostgreSQL <c>timestamptz</c> requires UTC kind; imported values often carry Unspecified.</summary>
    private static DateTime Normalize(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };
}
