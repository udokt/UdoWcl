using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.DTOs;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;
using UdoWcl.Models.Qivos;

namespace UdoWcl.ApiService.Services.Qivos;

public class QivosMigrationService(
    QivosDbContext qivosDb, AppDbContext appDb, IConsentService consentService,
    PointsExpiryBackfillService expiryBackfill)
{
    private const int MaxRawErrors = 50;

    // Maps a legacy Qivos store name to a Store.Id. The first customer's map was removed when
    // UdoWcl was split off; fill it per migration (unmatched names are imported without a store).
    // The import also still assumes CompanyId 1 and maps the "Professional" category to category 1.
    private static readonly Dictionary<string, int> StoreNameToId =
        new(StringComparer.OrdinalIgnoreCase);

    public async Task<QivosMigrationResultDto> RunAsync(bool dryRun = false)
    {
        var errorSummary = new Dictionary<string, int>(StringComparer.Ordinal);
        var firstErrors  = new List<string>();
        int total = 0, inserted = 0, skipped = 0;

        // ── Pre-load valid FK sets ────────────────────────────────────────────
        var validStoreIds    = await appDb.Stores.Select(s => s.Id).ToHashSetAsync();
        var validCategoryIds = await appDb.MemberCategories.Select(c => c.Id).ToHashSetAsync();

        // ── Idempotency sets ─────────────────────────────────────────────────
        var existingMobiles  = await appDb.Members
            .Where(m => m.CompanyId == 1)
            .Select(m => m.MobileNumber)
            .ToHashSetAsync();

        var existingQivosIds = await appDb.Members
            .Where(m => m.QivosId != null)
            .Select(m => m.QivosId!.Value)
            .ToHashSetAsync();

        var qivosMembers = await qivosDb.Members.ToListAsync();
        total = qivosMembers.Count;

        foreach (var qm in qivosMembers)
        {
            // ── 1. Mobile normalization ───────────────────────────────────────
            var mobile = NormalizeMobile(qm.TelephoneNumber);
            if (mobile == null)
            {
                RecordError(errorSummary, firstErrors,
                    "InvalidMobile",
                    $"QivosId {qm.MemberQid}: cannot normalize '{qm.TelephoneNumber}'");
                skipped++;
                continue;
            }

            // ── 2. Idempotency ────────────────────────────────────────────────
            if (existingMobiles.Contains(mobile))
            {
                RecordError(errorSummary, firstErrors,
                    "DuplicateMobile",
                    $"QivosId {qm.MemberQid}: mobile {mobile} already exists");
                skipped++;
                continue;
            }
            if (existingQivosIds.Contains(qm.MemberQid))
            {
                skipped++;
                continue;
            }

            // ── 3. FK pre-validation ──────────────────────────────────────────
            var regStoreId = GetStoreId(qm.RegistrationStore);
            if (regStoreId.HasValue && !validStoreIds.Contains(regStoreId.Value))
            {
                RecordError(errorSummary, firstErrors,
                    "InvalidStoreId",
                    $"QivosId {qm.MemberQid}: store '{qm.RegistrationStore}' maps to id {regStoreId} which does not exist");
                // Non-fatal: set to null and continue inserting
                regStoreId = null;
            }

            int? categoryId = IsProfessional(qm.MemberCategory) ? 1 : null;
            if (categoryId.HasValue && !validCategoryIds.Contains(categoryId.Value))
            {
                RecordError(errorSummary, firstErrors,
                    "InvalidCategoryId",
                    $"QivosId {qm.MemberQid}: CategoryId {categoryId} does not exist — will be set to null");
                // Non-fatal: set to null and continue inserting
                categoryId = null;
            }

            // ── 4. Dry-run: stop here ─────────────────────────────────────────
            if (dryRun)
            {
                inserted++; // counts "would insert"
                existingMobiles.Add(mobile);
                continue;
            }

            // ── 5. Insert member ──────────────────────────────────────────────
            try
            {
                var member = new Member
                {
                    QivosId            = qm.MemberQid,
                    CompanyId          = 1,
                    MobileNumber       = mobile,
                    FirstName          = qm.FirstName,
                    LastName           = qm.LastName,
                    Email              = qm.Email,
                    PhysicalCardNumber = qm.CardNumber,
                    BirthDate          = qm.DateOfBirth?.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
                    City               = qm.City,
                    Region             = qm.Region,
                    RegDate            = qm.RegistrationDate?.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc) ?? DateTime.UtcNow,
                    RegSource          = "MobileApp",
                    RegStoreId         = regStoreId,
                    CategoryId         = categoryId,
                    TotalUsablePoints  = qm.PointBalance > 0 ? qm.PointBalance.Value : 0,
                    LifeTimePoints     = qm.PointBalance > 0 ? qm.PointBalance.Value : 0,
                    ProfileCompleted   = false,
                    IsActive           = true,
                    CreatedAt          = DateTime.UtcNow
                };

                appDb.Members.Add(member);
                await ApplyImportedConsentAsync(member, qm);
                await appDb.SaveChangesAsync();

                if (qm.PointBalance > 0)
                {
                    appDb.MemberTransactions.Add(new MemberTransaction
                    {
                        MemberId        = member.Id,
                        TransactionKind = "ManualAdjustment",
                        Points          = qm.PointBalance.Value,
                        Value           = 0,
                        Notes           = "εκ μεταφοράς",
                        CreatedAt       = DateTime.UtcNow
                    });
                    await appDb.SaveChangesAsync();
                }

                appDb.ChangeTracker.Clear();
                inserted++;
                existingMobiles.Add(mobile);
                existingQivosIds.Add(qm.MemberQid);
            }
            catch (Exception ex)
            {
                // Unwrap to innermost message — avoids EF stack noise
                var msg = Unwrap(ex);
                RecordError(errorSummary, firstErrors,
                    "DbError",
                    $"QivosId {qm.MemberQid} ({mobile}): {msg}");
                skipped++;

                // Detach the failed entity so the context is clean for the next record
                appDb.ChangeTracker.Clear();
            }
        }

        return new QivosMigrationResultDto(total, inserted, skipped, dryRun, errorSummary, firstErrors);
    }

    // -- Point Expiry Migration -----------------------------------------------------------------------

    public async Task<QivosMigrationResultDto> RunPointsExpiryAsync(bool dryRun = false)
    {
        var errorSummary = new Dictionary<string, int>(StringComparer.Ordinal);
        var firstErrors  = new List<string>();
        int total = 0, inserted = 0, skipped = 0;

        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var qivosToMemberId = await appDb.Members
            .Where(m => m.QivosId != null)
            .Select(m => new { QivosId = m.QivosId!.Value, m.Id })
            .ToDictionaryAsync(m => m.QivosId, m => m.Id);

        var existingPairs = (await appDb.PointsExpiries
            .Select(e => new { e.MemberId, e.ExpiresAt, e.Points })
            .ToListAsync())
            .Select(x => (x.MemberId, DateTime.SpecifyKind(x.ExpiresAt, DateTimeKind.Utc), x.Points))
            .ToHashSet();

        var logs = await qivosDb.PointLogs
            .Where(l => l.ExpirationDate != null
                     && l.Points > 0
                     && l.ExpiredDate == null
                     && l.ExpirationDate!.Value >= today)
            .ToListAsync();

        total = logs.Count;
        var importedMemberIds = new HashSet<int>();

        foreach (var log in logs)
        {
            if (!qivosToMemberId.TryGetValue(log.MemberQid, out var memberId))
            {
                RecordError(errorSummary, firstErrors, "MemberNotMigrated",
                    $"MemberQid {log.MemberQid}: no matching UdoWcl member -- run members migration first");
                skipped++; continue;
            }

            var expiresAt = log.ExpirationDate!.Value.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            var key = (memberId, expiresAt, log.Points);

            if (existingPairs.Contains(key)) { skipped++; continue; }
            if (dryRun) { inserted++; existingPairs.Add(key); continue; }

            try
            {
                appDb.PointsExpiries.Add(new PointsExpiry
                {
                    MemberId    = memberId,
                    Points      = log.Points,
                    ExpiresAt   = expiresAt,
                    IsExpired   = false,
                    ProcessedAt = null,
                    CreatedAt   = DateTime.UtcNow
                });
                await appDb.SaveChangesAsync();
                appDb.ChangeTracker.Clear();
                inserted++; existingPairs.Add(key);
                importedMemberIds.Add(memberId);
            }
            catch (Exception ex)
            {
                RecordError(errorSummary, firstErrors, "DbError",
                    $"MemberQid {log.MemberQid} (MemberId {memberId}): {Unwrap(ex)}");
                skipped++; appDb.ChangeTracker.Clear();
            }
        }

        // Imported lots start un-rebuilt (NULL RemainingPoints); replay these members' ledgers so
        // spends made since the member migration are attributed to them before expiry sees them.
        if (!dryRun && importedMemberIds.Count > 0)
        {
            var rebuild = await expiryBackfill.RebuildMembersAsync(importedMemberIds, dryRun: false);
            foreach (var error in rebuild.Errors)
                RecordError(errorSummary, firstErrors, "RemainingPointsRebuildFailed", error);
        }

        return new QivosMigrationResultDto(total, inserted, skipped, dryRun, errorSummary, firstErrors);
    }

    // ── Helpers

    /// <summary>
    /// Records the consent state inherited from Qivos as one event per channel.
    /// <para>
    /// These are deliberately NOT first-party consent evidence. The legacy schema only carries a
    /// current flag plus an opt-out date, so there is no real history to import: each event is a
    /// single snapshot marked <see cref="ConsentSource.Migration"/>. No policy version is stamped
    /// — the member never saw this platform's policy, and recording one would manufacture
    /// evidence they never gave. Where the exact moment is unknown the timestamp is inferred and
    /// <c>Notes</c> says so, so an auditor can tell an exact date from an approximated one.
    /// </para>
    /// </summary>
    private async Task ApplyImportedConsentAsync(Member member, QivosMember qm)
    {
        var registrationDate = qm.RegistrationDate?.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

        await ApplyChannelAsync(ConsentChannel.Sms, qm.SmsOptOut, qm.SmsOptOutDate);
        await ApplyChannelAsync(ConsentChannel.Email, qm.EmailOptOut, qm.EmailOptOutDate);
        await ApplyChannelAsync(ConsentChannel.Viber, qm.ViberOptOut, qm.ViberOptOutDate);

        async Task ApplyChannelAsync(ConsentChannel channel, string? optOutFlag, DateTime? optOutDate)
        {
            // Default-deny: an absent flag is treated as "no consent", never as an opt-in.
            var hasFlag = !string.IsNullOrWhiteSpace(optOutFlag);
            var granted = optOutFlag?.Equals("NO", StringComparison.OrdinalIgnoreCase) ?? false;

            // The opt-out date is only meaningful while the channel is still opted out. Carrying
            // it onto a re-opted-in channel is what produced the contradictory legacy rows.
            var exactDate = !granted ? optOutDate : null;
            var occurredAt = exactDate ?? registrationDate ?? DateTime.UtcNow;

            var provenance = exactDate is not null
                ? "Imported from Qivos; timestamp is the source opt-out date"
                : registrationDate is not null
                    ? "Imported from Qivos; timestamp inferred from registration date"
                    : "Imported from Qivos; timestamp inferred from import time";

            if (!hasFlag)
                provenance += "; source flag was absent, defaulted to no consent";

            await consentService.ApplyAsync(member, new ConsentDecision
            {
                Sms = channel == ConsentChannel.Sms ? granted : null,
                Email = channel == ConsentChannel.Email ? granted : null,
                Viber = channel == ConsentChannel.Viber ? granted : null,
                Source = ConsentSource.Migration,
                ActorType = ConsentActorType.System,
                OccurredAt = occurredAt,
                Notes = provenance,
                CapturePolicyVersion = false,
                RecordUnchanged = true
            });
        }
    }

    private static void RecordError(
        Dictionary<string, int> summary,
        List<string> firstErrors,
        string key,
        string detail)
    {
        summary[key] = summary.TryGetValue(key, out var n) ? n + 1 : 1;
        if (firstErrors.Count < MaxRawErrors)
            firstErrors.Add($"[{key}] {detail}");
    }

    private static string Unwrap(Exception ex)
    {
        var inner = ex;
        while (inner.InnerException != null) inner = inner.InnerException;
        // Trim at first newline to avoid multi-line stack traces in the DTO
        var msg = inner.Message;
        var nl  = msg.IndexOf('\n');
        return nl > 0 ? msg[..nl].Trim() : msg.Trim();
    }

    private static string? NormalizeMobile(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var s = raw.Trim();
        if (s.StartsWith("+30"))   s = s[3..];
        else if (s.StartsWith("0030")) s = s[4..];
        return s.Length == 10 && s.StartsWith("69") ? s : null;
    }

    private static int? GetStoreId(string? storeName)
    {
        if (string.IsNullOrWhiteSpace(storeName)) return null;
        return StoreNameToId.TryGetValue(storeName.Trim(), out var id) ? id : null;
    }

    private static bool IsProfessional(string? category) =>
        !string.IsNullOrWhiteSpace(category) &&
        category.Equals("Professional", StringComparison.OrdinalIgnoreCase);
}
