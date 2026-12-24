using Microsoft.EntityFrameworkCore;
using Hangfire;
using UdoWcl.ApiService.Services;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Jobs;

/// <summary>
/// Hangfire background job that sends an SMS campaign in durable, chunked batches.
/// It performs a zero-cost provider pre-flight (balance / IP-whitelist) before spending
/// any credits, then submits each chunk via <see cref="ISmsSender.SendBulkAsync"/> and
/// persists <see cref="NotificationLog"/> rows plus running counters after every chunk,
/// so progress survives a mid-run failure and the Blazor progress panel can observe it.
/// Mirrors <see cref="CampaignEmailJob"/>.
/// </summary>
public class CampaignSmsJob(
    AppDbContext db,
    ISmsSender smsSender,
    ISmsBalanceChecker balanceChecker,
    ILogger<CampaignSmsJob> logger)
{
    /// <summary>Recipients submitted per chunk. Provider also chunks internally; this bounds the durable-progress granularity.</summary>
    private const int ChunkSize = 500;

    // Job-level exclusive guard: prevents two concurrent dispatches of the same job from
    // both passing the initial status checks and double-submitting a chunk. Mirrors the
    // pattern on SmsDeliveryReportJob.
    [DisableConcurrentExecution(timeoutInSeconds: 30 * 60)]
    public async Task RunAsync(int campaignId, List<int> memberIds)
    {
        var campaign = await db.Campaigns.FindAsync(campaignId);
        if (campaign is null)
        {
            logger.LogWarning("CampaignSmsJob: campaign {Id} not found", campaignId);
            return;
        }

        if (!campaign.Channel.Equals("Sms", StringComparison.OrdinalIgnoreCase))
        {
            logger.LogWarning("CampaignSmsJob: campaign {Id} is not an SMS campaign", campaignId);
            return;
        }

        if (campaign.Status.Equals("Cancelled", StringComparison.OrdinalIgnoreCase))
        {
            logger.LogInformation("CampaignSmsJob: campaign {Id} was cancelled — aborting", campaignId);
            return;
        }

        logger.LogInformation("CampaignSmsJob: starting campaign {Id} — {Name} ({Count} recipients)",
            campaignId, campaign.Name, memberIds.Count);

        var members = await db.Members
            .Include(m => m.Receipts)
            .Include(m => m.Category)
            .Where(m => memberIds.Contains(m.Id)
                     && m.IsActive
                     && !m.IsPendingDeletion
                     && m.ConsentSms
                     && !string.IsNullOrEmpty(m.MobileNumber))
            .ToListAsync();

        if (members.Count == 0)
        {
            campaign.Status = "Sent";
            campaign.SentAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            logger.LogInformation("CampaignSmsJob: no eligible recipients for campaign {Id}", campaignId);
            return;
        }

        // Crash reconciliation: a prior run may have persisted "Pending" intent rows and
        // then died before recording the provider outcome. We must NEVER resend those (the
        // provider may already have accepted and charged them), so relabel any leftover
        // Pending rows to a terminal "Unknown". They carry no ProviderMessageId, so the
        // delivery-report job cannot reconcile them — Unknown is their honest end state.
        var stalePending = await db.NotificationLogs
            .Where(n => n.CampaignId == campaign.Id && n.Status == "Pending")
            .ToListAsync();
        if (stalePending.Count > 0)
        {
            foreach (var stale in stalePending)
                stale.Status = "Unknown";
            await db.SaveChangesAsync();
            logger.LogWarning(
                "CampaignSmsJob: campaign {Id} reconciled {Count} orphaned Pending recipient(s) to Unknown (not resent)",
                campaignId, stalePending.Count);
        }

        // ── Resume support ────────────────────────────────────────────────────────
        // If this job is retried after a partial run, skip members that already have a
        // *terminal* NotificationLog for this campaign so we never double-send. Members
        // whose only log is "Retry" (a transient provider/transport failure) are kept so a
        // retry re-attempts them. "ControlHoldout" members are never contacted.
        var alreadyProcessed = await db.NotificationLogs
            .Where(n => n.CampaignId == campaign.Id
                     && (n.Status == "Sent" || n.Status == "Failed"
                         || n.Status == "Unknown" || n.Status == "ControlHoldout"))
            .Select(n => n.MemberId)
            .ToHashSetAsync();

        if (alreadyProcessed.Count > 0)
        {
            var before = members.Count;
            members = members.Where(m => !alreadyProcessed.Contains(m.Id)).ToList();
            logger.LogInformation(
                "CampaignSmsJob: resuming campaign {Id} — {Skipped} of {Total} recipients already processed",
                campaignId, before - members.Count, before);
        }

        if (members.Count == 0)
        {
            await db.Entry(campaign).ReloadAsync();
            if (!campaign.Status.Equals("Cancelled", StringComparison.OrdinalIgnoreCase))
            {
                campaign.Status = campaign.AcceptedCount == 0 ? "Failed" : "Sent";
                campaign.SentAt = DateTime.UtcNow;
                await db.SaveChangesAsync();
            }
            logger.LogInformation("CampaignSmsJob: all recipients for campaign {Id} already processed", campaignId);
            return;
        }

        // ── Pre-flight ────────────────────────────────────────────────────────────
        // Zero-cost check: confirm the API key + IP whitelist are valid and there is
        // some balance BEFORE spending any credits. A credentials/IP failure here would
        // otherwise fail the entire bulk send with no useful signal.
        var balance = await balanceChecker.GetBalanceAsync();
        if (!balance.Ok)
        {
            // A transient provider/transport outage (ProviderError) must NOT permanently fail
            // the campaign — throw so Hangfire retries the whole job once the provider recovers.
            // Only a credentials/IP problem (CredentialsOrIp), which will not fix itself, is
            // recorded as a terminal Failed so an operator can intervene.
            if (balance.Error == SmsPreflightError.ProviderError)
            {
                campaign.PreflightFailed = true;
                campaign.PreflightReason = balance.Error.ToString();
                campaign.PreflightMessage = balance.Message;
                await db.SaveChangesAsync();
                logger.LogWarning("CampaignSmsJob: pre-flight transient failure for campaign {Id} — {Error}: {Message}; throwing to trigger Hangfire retry",
                    campaignId, balance.Error, balance.Message);
                throw new InvalidOperationException(
                    $"CampaignSmsJob: transient pre-flight failure for campaign {campaignId} ({balance.Message}); retrying.");
            }

            campaign.Status = "Failed";
            campaign.SendFailedCount = members.Count;
            campaign.PreflightFailed = true;
            campaign.PreflightReason = balance.Error.ToString();
            campaign.PreflightMessage = balance.Message;
            await db.SaveChangesAsync();
            logger.LogError("CampaignSmsJob: pre-flight failed for campaign {Id} — {Error}: {Message}",
                campaignId, balance.Error, balance.Message);
            return;
        }

        campaign.Status = "Sending";
        campaign.PreflightFailed = false;
        campaign.PreflightReason = null;
        campaign.PreflightMessage = null;
        await db.SaveChangesAsync();

        // Seed running totals from prior counters so a resumed run keeps accumulating
        // rather than resetting the persisted progress. "Retry" rows are intentionally not
        // reflected in any of these counters — they are a non-terminal, in-flight state.
        int totalSent     = campaign.AcceptedCount;
        int totalRejected = campaign.RejectedCount;
        int totalFailed   = campaign.SendFailedCount;

        // Existing "Retry" rows (transient failures from a prior run) that we are about to
        // re-attempt. We reuse the same row rather than inserting a duplicate log per member.
        var existingRetryLogs = await db.NotificationLogs
            .Where(n => n.CampaignId == campaign.Id && n.Status == "Retry")
            .ToDictionaryAsync(n => n.MemberId, n => n);

        // Number of recipients still in a transient-failure state after this run. If any
        // remain we throw at the end so Hangfire retries the whole job rather than finalizing
        // the campaign as Sent and permanently omitting them.
        int retryRemaining = 0;

        foreach (var chunk in members.Chunk(ChunkSize))
        {
            await db.Entry(campaign).ReloadAsync();
            if (campaign.Status.Equals("Cancelled", StringComparison.OrdinalIgnoreCase))
            {
                logger.LogInformation("CampaignSmsJob: campaign {Id} cancelled mid-send — stopping remaining chunks", campaignId);
                return;
            }

            var now = DateTime.UtcNow;

            // ── 1) Pre-persist intent ───────────────────────────────────────────────
            // Write a "Pending" NotificationLog for every recipient in this chunk and
            // commit BEFORE submitting to the provider. If the process dies between here
            // and the provider call — or after it but before we record the outcome — these
            // durable rows make resume skip the recipients instead of resending them.
            // This is what converts the send from at-least-once to at-most-once.
            var pendingLogs = new Dictionary<int, NotificationLog>(chunk.Length);
            foreach (var member in chunk)
            {
                if (existingRetryLogs.TryGetValue(member.Id, out var retryLog))
                {
                    // Re-attempt of a transient failure: reuse the existing row.
                    retryLog.Status       = "Pending";
                    retryLog.ErrorMessage = null;
                    retryLog.Recipient    = member.MobileNumber;
                    retryLog.CreatedAt    = now;
                    retryLog.CaptureMemberSnapshot(member, now);
                    pendingLogs[member.Id] = retryLog;
                }
                else
                {
                    var log = new NotificationLog
                    {
                        MemberId   = member.Id,
                        CampaignId = campaign.Id,
                        Channel    = "Sms",
                        Recipient  = member.MobileNumber,
                        Subject    = campaign.Subject,
                        Body       = campaign.Content,
                        Status     = "Pending",
                        CreatedAt  = now
                    };
                    log.CaptureMemberSnapshot(member, now);
                    db.NotificationLogs.Add(log);
                    pendingLogs[member.Id] = log;
                }
            }
            await db.SaveChangesAsync();

            // ── 2) Submit ───────────────────────────────────────────────────────────
            var mobiles = chunk.Select(m => m.MobileNumber).ToList();
            var bulkResults = await smsSender.SendBulkAsync(mobiles, campaign.Content);

            // easysms may return full MSISDN (e.g. "306981878818") but we store national format ("6981878818").
            var resultByMobile = bulkResults
                .GroupBy(r => StripCountryCode(r.Mobile))
                .ToDictionary(g => g.Key, g => g.First());

            // ── 3) Record outcomes ──────────────────────────────────────────────────
            // Update the pre-persisted rows in place with the provider result. A recipient
            // with no matching result stays a hard "Failed" (never silently resent).
            var outcomeAt = DateTime.UtcNow;
            foreach (var member in chunk)
            {
                resultByMobile.TryGetValue(StripCountryCode(member.MobileNumber), out var result);
                var log = pendingLogs[member.Id];

                switch (result?.Outcome)
                {
                    case SmsBulkOutcome.Accepted:
                        log.Status            = "Sent";
                        log.ErrorMessage      = null;
                        log.ProviderMessageId = result.SmsId;
                        log.SentAt            = outcomeAt;
                        totalSent++;
                        break;
                    case SmsBulkOutcome.Rejected:
                        log.Status            = "Failed";
                        log.ErrorMessage      = result.Error ?? "Rejected by provider";
                        log.ProviderMessageId = null;
                        log.SentAt            = null;
                        totalRejected++;
                        break;
                    case SmsBulkOutcome.SendFailed:
                        // Transient transport/API failure — the batch was NOT queued by the
                        // provider (see EasySmsService.FailChunk). Mark retryable; the job
                        // throws at the end so Hangfire re-runs and re-attempts this recipient.
                        log.Status            = "Retry";
                        log.ErrorMessage      = result.Error ?? "SMS send failed (transient)";
                        log.ProviderMessageId = null;
                        log.SentAt            = null;
                        retryRemaining++;
                        break;
                    case SmsBulkOutcome.Unknown:
                        // The provider may have queued (and charged) this message but its answer
                        // was lost. Terminal "Unknown" — resume skips it, so it is never resent.
                        log.Status            = "Unknown";
                        log.ErrorMessage      = result.Error ?? "Provider outcome unknown — not retried to avoid a duplicate SMS";
                        log.ProviderMessageId = null;
                        log.SentAt            = null;
                        totalFailed++;
                        break;
                    default:
                        // Batch was submitted but the provider did not acknowledge this number.
                        log.Status            = "Failed";
                        log.ErrorMessage      = "No provider result";
                        log.ProviderMessageId = null;
                        log.SentAt            = null;
                        totalFailed++;
                        break;
                }
            }

            campaign.AcceptedCount   = totalSent;
            campaign.RejectedCount   = totalRejected;
            campaign.SendFailedCount = totalFailed;

            // Save after every chunk — progress is durable even if the job is interrupted later
            await db.SaveChangesAsync();

            logger.LogInformation(
                "CampaignSmsJob: chunk complete for campaign {Id} — running total: {Sent} sent, {Rejected} rejected, {Failed} failed",
                campaignId, totalSent, totalRejected, totalFailed);
        }

        await db.Entry(campaign).ReloadAsync();
        if (campaign.Status.Equals("Cancelled", StringComparison.OrdinalIgnoreCase))
        {
            logger.LogInformation("CampaignSmsJob: campaign {Id} cancelled after last chunk — leaving status Cancelled", campaignId);
            return;
        }

        // Transient failures: leave the campaign non-terminal and throw so Hangfire retries
        // the whole job. Resume re-attempts only the "Retry" rows (terminal rows are skipped),
        // so accepted/rejected recipients are never contacted again. This prevents a transient
        // outage from becoming a permanent omission finalized as a false "Sent".
        if (retryRemaining > 0)
        {
            campaign.Status = "Sending";
            await db.SaveChangesAsync();
            logger.LogWarning(
                "CampaignSmsJob: campaign {Id} has {Retry} recipient(s) in transient-failure state — throwing to trigger Hangfire retry",
                campaignId, retryRemaining);
            throw new InvalidOperationException(
                $"CampaignSmsJob: {retryRemaining} recipient(s) failed transiently for campaign {campaignId}; retrying.");
        }

        campaign.Status = totalSent == 0 ? "Failed" : "Sent";
        campaign.SentAt = DateTime.UtcNow;
        await db.SaveChangesAsync();

        logger.LogInformation(
            "CampaignSmsJob: campaign {Id} complete — {Sent} sent, {Rejected} rejected, {Failed} failed",
            campaignId, totalSent, totalRejected, totalFailed);
    }

    /// <summary>Strip Greek country code prefix from MSISDN so it matches nationally-stored numbers.</summary>
    private static string StripCountryCode(string msisdn) =>
        msisdn.StartsWith("30", StringComparison.Ordinal) && msisdn.Length == 12
            ? msisdn[2..]
            : msisdn;
}
