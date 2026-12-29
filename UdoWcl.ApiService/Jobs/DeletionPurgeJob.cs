using Microsoft.EntityFrameworkCore;
using UdoWcl.Models.Data;

namespace UdoWcl.ApiService.Jobs;

/// <summary>
/// Purges / anonymises members whose 20-day grace period has expired.
/// Runs daily at 02:00 UTC.
/// </summary>
public class DeletionPurgeJob(AppDbContext db, ILogger<DeletionPurgeJob> logger)
{
    public async Task RunAsync()
    {
        var due = await db.Members
            .Where(m => m.IsPendingDeletion && m.DeletionScheduledFor <= DateTime.UtcNow)
            .ToListAsync();

        if (due.Count == 0)
        {
            logger.LogInformation("DeletionPurgeJob: no members due for purge");
            return;
        }

        logger.LogInformation("DeletionPurgeJob: purging {Count} member(s)", due.Count);

        foreach (var member in due)
        {
            try
            {
                await db.PointsExpiries  .Where(e => e.MemberId == member.Id).ExecuteDeleteAsync();
                await db.PendingReceipts  .Where(p => p.MemberId == member.Id).ExecuteDeleteAsync();

                // What the member bought is personal data. The receipts stay for accounting, without lines.
                // A subquery, not a navigation: EF can turn a join here into a delete on receipts.
                await db.ReceiptLines
                    .Where(l => db.Receipts.Any(r => r.Id == l.ReceiptId && r.MemberId == member.Id))
                    .ExecuteDeleteAsync();

                // MemberTransactions and NotificationLogs are NOT deleted: they are the audit
                // trail proving why a coupon/reward/points grant was made to this customer, and
                // must survive for campaign attribution accuracy and tax authority (AADE) audits.
                // Only the PII-bearing fields are redacted in place; all quantitative and
                // attribution facts (points, campaign linkage, snapshots, timestamps) are kept.
                await db.MemberTransactions
                    .Where(t => t.MemberId == member.Id)
                    .ExecuteUpdateAsync(s => s.SetProperty(t => t.Notes, (string?)null));

                await db.NotificationLogs
                    .Where(n => n.MemberId == member.Id)
                    .ExecuteUpdateAsync(s => s.SetProperty(n => n.Recipient, "REDACTED"));

                // Consent events are retained: they are the evidence that marketing consent was
                // withdrawn, which must outlive the account it belonged to. Only the IP, which is
                // PII and carries no evidential weight, is dropped.
                await db.MemberConsentEvents
                    .Where(c => c.MemberId == member.Id && c.IpAddress != null)
                    .ExecuteUpdateAsync(s => s.SetProperty(c => c.IpAddress, (string?)null));

                // ReceiptScanAttempt rows are retained for scan-quality/abuse analytics, but the
                // raw QR payload and raw mobile number the member submitted are PII and must not
                // survive account deletion. The row itself (outcome, reason code, timestamps,
                // resolved IDs) carries no evidential weight tied to the member's identity once redacted.
                await db.ReceiptScanAttempts
                    .Where(a => a.MemberId == member.Id
                             && (a.RawQrPayload != null || a.RawMemberIdentifier != null))
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(a => a.RawQrPayload, (string?)null)
                        .SetProperty(a => a.RawMemberIdentifier, (string?)null));

                // Anonymise the Member row in place.
                // Receipt rows keep their MemberId FK for accounting / AADE compliance.
                member.FirstName            = null;
                member.LastName             = null;
                member.Email                = null;
                member.BirthDate            = null;
                member.Address              = null;
                member.City                 = null;
                member.PostCode             = null;
                member.PushDeviceToken      = null;
                member.PhysicalCardNumber   = null;
                member.ECardNumber          = null;
                member.MobileNumber         = $"DELETED-{member.Id}";
                member.IsActive             = false;
                member.IsPendingDeletion    = false;
                member.DeletionRequestedAt  = null;
                member.DeletionScheduledFor = null;

                await db.SaveChangesAsync();
                logger.LogInformation("DeletionPurgeJob: purged member {MemberId}", member.Id);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "DeletionPurgeJob: failed to purge member {MemberId}", member.Id);
            }
        }
    }
}
