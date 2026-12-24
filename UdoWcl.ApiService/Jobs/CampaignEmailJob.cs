using System.Net;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using UdoWcl.ApiService.Services;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Jobs;

/// <summary>
/// Hangfire background job that sends an email campaign in rate-limited batches,
/// reusing a single SMTP connection per batch. Mirrors <see cref="CampaignSmsJob"/>:
/// consent is re-checked at send time, a "Pending" intent row is committed before each
/// batch is handed to SMTP (so a crash or Hangfire retry never re-emails anyone), resumed
/// runs skip recipients that already have a terminal log, and every message carries a
/// one-click unsubscribe link.
/// </summary>
public class CampaignEmailJob(
    AppDbContext db,
    IEmailSender emailSender,
    IOptions<EmailSettings> emailOptions,
    ILogger<CampaignEmailJob> logger,
    IUnsubscribeLinkService? unsubscribeLinks = null)
{
    // Job-level exclusive guard: two concurrent runs for the same arguments could otherwise
    // both pass the resume checks and email the same recipients twice.
    [DisableConcurrentExecution(timeoutInSeconds: 30 * 60)]
    public async Task RunAsync(int campaignId, List<int> memberIds)
    {
        var campaign = await db.Campaigns.FindAsync(campaignId);
        if (campaign is null)
        {
            logger.LogWarning("CampaignEmailJob: campaign {Id} not found", campaignId);
            return;
        }

        if (!campaign.Channel.Equals("Email", StringComparison.OrdinalIgnoreCase))
        {
            logger.LogWarning("CampaignEmailJob: campaign {Id} is not an email campaign", campaignId);
            return;
        }

        if (campaign.Status.Equals("Cancelled", StringComparison.OrdinalIgnoreCase))
        {
            logger.LogInformation("CampaignEmailJob: campaign {Id} was cancelled — aborting", campaignId);
            return;
        }

        logger.LogInformation("CampaignEmailJob: starting campaign {Id} — {Name} ({Count} recipients)",
            campaignId, campaign.Name, memberIds.Count);

        // Consent is re-checked here, not only at dispatch: a member who unsubscribed between
        // queueing and sending must not be emailed.
        var members = await db.Members
            .Include(m => m.Receipts)
            .Include(m => m.Category)
            .Where(m => memberIds.Contains(m.Id)
                     && m.IsActive
                     && !m.IsPendingDeletion
                     && m.ConsentEmail
                     && !string.IsNullOrEmpty(m.Email))
            .OrderBy(m => m.Id)
            .ToListAsync();

        if (members.Count == 0)
        {
            if (!campaign.Status.Equals("Cancelled", StringComparison.OrdinalIgnoreCase))
            {
                campaign.Status = "Sent";
                campaign.SentAt = DateTime.UtcNow;
                await db.SaveChangesAsync();
            }
            logger.LogInformation("CampaignEmailJob: no eligible recipients for campaign {Id}", campaignId);
            return;
        }

        // Crash reconciliation: "Pending" rows from a prior run were handed to SMTP but their
        // outcome was never recorded. They may have been delivered, so they are never resent.
        var stalePending = await db.NotificationLogs
            .Where(n => n.CampaignId == campaign.Id && n.Status == "Pending")
            .ToListAsync();
        if (stalePending.Count > 0)
        {
            foreach (var stale in stalePending)
            {
                stale.Status = "Unknown";
                stale.ErrorMessage ??= "Send interrupted — outcome unknown, not resent to avoid a duplicate email";
            }
            campaign.SendFailedCount += stalePending.Count;
            await db.SaveChangesAsync();
            logger.LogWarning(
                "CampaignEmailJob: campaign {Id} reconciled {Count} orphaned Pending recipient(s) to Unknown (not resent)",
                campaignId, stalePending.Count);
        }

        // Resume support: skip anyone who already has a terminal log for this campaign, and any
        // address that has already been (or may have been) emailed under another member.
        var priorLogs = await db.NotificationLogs
            .Where(n => n.CampaignId == campaign.Id
                     && (n.Status == "Sent" || n.Status == "Failed"
                         || n.Status == "Unknown" || n.Status == "ControlHoldout"))
            .Select(n => new { n.MemberId, n.Status, n.Recipient })
            .ToListAsync();
        var alreadyProcessed = priorLogs.Select(p => p.MemberId).ToHashSet();
        var emailedAddresses = priorLogs
            .Where(p => p.Status is "Sent" or "Unknown")
            .Select(p => p.Recipient)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (alreadyProcessed.Count > 0)
        {
            var before = members.Count;
            members = members.Where(m => !alreadyProcessed.Contains(m.Id)).ToList();
            logger.LogInformation(
                "CampaignEmailJob: resuming campaign {Id} — {Skipped} of {Total} recipients already processed",
                campaignId, before - members.Count, before);
        }

        campaign.Status = "Sending";
        await db.SaveChangesAsync();

        // Seed from persisted counters so a resumed run keeps accumulating.
        int totalSent   = campaign.AcceptedCount;
        int totalFailed = campaign.SendFailedCount;
        int batchSize   = Math.Max(1, emailOptions.Value.BatchSize);

        var subject = campaign.Subject ?? "Message";
        var warnedNoUnsubscribe = false;

        foreach (var batch in members.Chunk(batchSize))
        {
            await db.Entry(campaign).ReloadAsync();
            if (campaign.Status.Equals("Cancelled", StringComparison.OrdinalIgnoreCase))
            {
                logger.LogInformation("CampaignEmailJob: campaign {Id} cancelled mid-send — stopping remaining batches", campaignId);
                return;
            }

            var now = DateTime.UtcNow;
            var pendingByAddress = new Dictionary<string, NotificationLog>(StringComparer.OrdinalIgnoreCase);
            var messages = new List<BulkEmailMessage>(batch.Length);

            // 1) Pre-persist intent so a crash after SMTP accepted the message can never cause a resend.
            foreach (var member in batch)
            {
                var address = member.Email!.Trim();
                var log = new NotificationLog
                {
                    MemberId   = member.Id,
                    CampaignId = campaign.Id,
                    Channel    = "Email",
                    Recipient  = address,
                    Subject    = campaign.Subject,
                    Body       = campaign.Content,
                    CreatedAt  = now
                };
                log.CaptureMemberSnapshot(member, now);
                db.NotificationLogs.Add(log);

                // Two members sharing one mailbox: send once, record the other honestly as not sent.
                if (!emailedAddresses.Add(address))
                {
                    log.Status       = "Failed";
                    log.ErrorMessage = "Duplicate email address — already sent to another member";
                    totalFailed++;
                    continue;
                }

                log.Status = "Pending";
                pendingByAddress[address] = log;

                var unsubscribeUrl = unsubscribeLinks?.BuildEmailUnsubscribeUrl(member.Id);
                if (unsubscribeUrl is null && !warnedNoUnsubscribe)
                {
                    warnedNoUnsubscribe = true;
                    logger.LogWarning(
                        "CampaignEmailJob: ApiBaseUrl is not configured — campaign {Id} is being sent without an unsubscribe link",
                        campaignId);
                }

                var body = unsubscribeUrl is null
                    ? campaign.Content
                    : AppendUnsubscribeFooter(campaign.Content, unsubscribeUrl);
                messages.Add(new BulkEmailMessage(address, subject, body, unsubscribeUrl));
            }

            campaign.SendFailedCount = totalFailed;
            await db.SaveChangesAsync();

            if (messages.Count == 0)
                continue;

            // 2) Submit
            var results = await emailSender.SendBatchAsync(messages);

            // 3) Record outcomes in place
            var outcomeAt = DateTime.UtcNow;
            var resultByAddress = results
                .GroupBy(r => r.To.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            foreach (var (address, log) in pendingByAddress)
            {
                if (resultByAddress.TryGetValue(address, out var result) && result.Success)
                {
                    log.Status       = "Sent";
                    log.ErrorMessage = null;
                    log.SentAt       = outcomeAt;
                    totalSent++;
                }
                else
                {
                    log.Status       = "Failed";
                    log.ErrorMessage = result?.Error ?? "No result from email sender";
                    totalFailed++;
                }
            }

            campaign.AcceptedCount   = totalSent;
            campaign.SendFailedCount = totalFailed;

            // Save after every batch — progress is durable even if the job is interrupted later
            await db.SaveChangesAsync();

            logger.LogInformation(
                "CampaignEmailJob: batch complete for campaign {Id} — running total: {Sent} sent, {Failed} failed",
                campaignId, totalSent, totalFailed);
        }

        await db.Entry(campaign).ReloadAsync();
        if (campaign.Status.Equals("Cancelled", StringComparison.OrdinalIgnoreCase))
        {
            logger.LogInformation("CampaignEmailJob: campaign {Id} cancelled after last batch — leaving status Cancelled", campaignId);
            return;
        }

        campaign.Status = totalSent == 0 ? "Failed" : "Sent";
        campaign.SentAt = DateTime.UtcNow;
        await db.SaveChangesAsync();

        logger.LogInformation(
            "CampaignEmailJob: campaign {Id} complete — {Sent} sent, {Failed} failed",
            campaignId, totalSent, totalFailed);
    }

    /// <summary>Appends the unsubscribe footer inside <c>&lt;/body&gt;</c> when present, otherwise at the end.</summary>
    internal static string AppendUnsubscribeFooter(string html, string unsubscribeUrl)
    {
        var footer =
            "<p style=\"font-size:12px;color:#888;margin-top:24px\">" +
            "Λαμβάνετε αυτό το email επειδή έχετε συναινέσει σε προωθητικές ενημερώσεις. " +
            $"<a href=\"{WebUtility.HtmlEncode(unsubscribeUrl)}\">Διαγραφή από τη λίστα</a></p>";

        var bodyEnd = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
        return bodyEnd >= 0 ? html.Insert(bodyEnd, footer) : html + footer;
    }
}

