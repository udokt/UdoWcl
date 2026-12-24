using Hangfire;
using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.Services;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Jobs;

/// <summary>
/// Polls easysms.gr <c>api/status/get</c> and stores handset delivery reports on
/// <c>NotificationLog</c>. Ops-only: never overwrites submit <c>Status</c>, so
/// attribution/measurement keep using Sent vs ControlHoldout.
///
/// EasySMS advances the status cursor on each successful poll, so this job must
/// persist matched rows before the next run. DisableConcurrentExecution prevents
/// overlapping polls from dropping reports.
///
/// Also backfills the provider smsId onto tax-audit <c>RedemptionConfirmation</c>
/// rows (correlated from the in-house <c>OtpRequest</c>) on every 10-minute run.
/// </summary>
public class SmsDeliveryReportJob(AppDbContext db, ISmsSender smsSender, ILogger<SmsDeliveryReportJob> logger)
{
    [DisableConcurrentExecution(timeoutInSeconds: 9 * 60)]
    public async Task RunAsync()
    {
        // Backfill the OTP smsId onto tax-audit RedemptionConfirmation rows first. The
        // in-house OtpRequest captures the provider smsId at send time, but the audit
        // evidence row is written in the same challenge flow without it; correlate them
        // here so the audit report shows the provider message id. Runs every poll,
        // independently of whether there are new delivery reports below.
        await BackfillRedemptionConfirmationMessageIdsAsync();

        IReadOnlyList<SmsDeliveryReport> reports;
        try
        {
            reports = await smsSender.GetChangedDeliveryReportsAsync();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "SmsDeliveryReportJob: failed to poll EasySMS status/get");
            throw;
        }

        if (reports.Count == 0)
        {
            logger.LogInformation("SmsDeliveryReportJob: no changed delivery reports");
            return;
        }

        var bySmsId = reports
            .Where(r => !string.IsNullOrWhiteSpace(r.SmsId))
            .GroupBy(r => r.SmsId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Last().Status, StringComparer.Ordinal);

        var smsIds = bySmsId.Keys.ToList();
        var logs = await db.NotificationLogs
            .Where(n => n.ProviderMessageId != null && smsIds.Contains(n.ProviderMessageId))
            .ToListAsync();

        var now = DateTime.UtcNow;
        var updated = 0;
        var unchanged = 0;

        foreach (var log in logs)
        {
            var mapped = EasySmsService.MapDeliveryStatus(bySmsId[log.ProviderMessageId!]);
            if (string.IsNullOrWhiteSpace(mapped))
            {
                unchanged++;
                continue;
            }

            if (string.Equals(log.DeliveryStatus, mapped, StringComparison.Ordinal))
            {
                unchanged++;
                continue;
            }

            log.DeliveryStatus = mapped;
            log.DeliveryStatusUpdatedAt = now;
            if (mapped == "Delivered")
                log.DeliveredAt ??= now;
            updated++;
        }

        // Heartbeat for SmsHealthMonitorJob: any "delivered" report (campaign or OTP, matched
        // or not) proves EasySMS is actually reaching handsets.
        var deliveredSeen = reports.Any(r => string.Equals(r.Status, "d", StringComparison.OrdinalIgnoreCase));
        if (deliveredSeen)
        {
            var heartbeat = await db.SystemAlertStates.FindAsync(SmsHealthKeys.Delivery);
            if (heartbeat is null)
            {
                heartbeat = new SystemAlertState { Key = SmsHealthKeys.Delivery, CreatedAt = now };
                db.SystemAlertStates.Add(heartbeat);
            }
            heartbeat.LastHealthySignalAt = now;
        }

        if (updated > 0 || deliveredSeen)
            await db.SaveChangesAsync();

        var unmatched = smsIds.Count - logs.Select(l => l.ProviderMessageId).Distinct().Count();
        logger.LogInformation(
            "SmsDeliveryReportJob: {Reports} report(s), {Updated} updated, {Unchanged} unchanged, {Unmatched} unmatched smsId(s)",
            reports.Count, updated, unchanged, unmatched);
    }

    /// <summary>
    /// Copies the provider smsId captured on the in-house <c>OtpRequest</c> onto any
    /// tax-audit <c>RedemptionConfirmation</c> that still has a null <c>ProviderMessageId</c>.
    /// The challenge flow writes the audit row without it; we correlate on mobile number and
    /// the closest OTP send at/before the SMS timestamp (purpose "RedemptionConfirm").
    /// </summary>
    private async Task BackfillRedemptionConfirmationMessageIdsAsync()
    {
        var pending = await db.RedemptionConfirmations
            .Where(c => c.ProviderMessageId == null)
            .ToListAsync();

        if (pending.Count == 0)
            return;

        var mobiles = pending.Select(c => c.MobileNumber).Distinct().ToList();

        var otps = await db.OtpRequests
            .Where(o => o.Purpose == "RedemptionConfirm"
                     && o.ProviderMessageId != null
                     && mobiles.Contains(o.MobileNumber))
            .Select(o => new { o.MobileNumber, o.ProviderMessageId, o.CreatedAt })
            .ToListAsync();

        if (otps.Count == 0)
            return;

        var byMobile = otps
            .GroupBy(o => o.MobileNumber, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        var filled = 0;
        foreach (var confirmation in pending)
        {
            if (!byMobile.TryGetValue(confirmation.MobileNumber, out var candidates))
                continue;

            // Prefer the OTP sent at/just before the recorded SmsSentAt; fall back to the
            // temporally closest send if none precede it (clock skew between the two writes).
            var match = candidates
                .Where(o => o.CreatedAt <= confirmation.SmsSentAt.AddSeconds(5))
                .OrderByDescending(o => o.CreatedAt)
                .FirstOrDefault()
                ?? candidates
                    .OrderBy(o => Math.Abs((o.CreatedAt - confirmation.SmsSentAt).Ticks))
                    .First();

            confirmation.ProviderMessageId = match.ProviderMessageId;
            filled++;
        }

        if (filled > 0)
        {
            await db.SaveChangesAsync();
            logger.LogInformation(
                "SmsDeliveryReportJob: backfilled ProviderMessageId on {Filled} RedemptionConfirmation row(s)",
                filled);
        }
    }
}
