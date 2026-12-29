using Hangfire;
using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.EngineNo9;
using UdoWcl.ApiService.Services;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;
using UdoWcl.Models.Enums;

namespace UdoWcl.ApiService.Jobs;

/// <summary>
/// Re-checks AADE for receipts that were not yet forwarded at scan time (NotSentToAade).
/// When AADE confirms the receipt, creates a Receipt record and awards points to the member.
/// Runs as two passes:
/// <list type="bullet">
/// <item>Daily (<c>RunAsync()</c>): every pending receipt; each non-final outcome counts one retry.
/// Receipts whose RetryCount has reached the scheme's AadeRetryMaxCount are excluded from the run
/// and left as Pending for manual review.</item>
/// <item>Frequent (<c>RunAsync(countRetries: false)</c>): only receipts queued within
/// <see cref="FrequentPassWindow"/>, so members get their points soon after AADE issues the
/// receipt. It never counts retries, so AadeRetryMaxCount keeps meaning daily checks.</item>
/// </list>
/// </summary>
public class AadeRetryJob(AppDbContext db, IPointsEngine pointsEngine, ISpecialOfferEngine specialOfferEngine, IHttpClientFactory httpClientFactory, ILogger<AadeRetryJob> logger)
{
    public static readonly TimeSpan FrequentPassWindow = TimeSpan.FromHours(24);

    // Both overloads share Hangfire's DisableConcurrentExecution lock (keyed by type and method
    // name), so the daily and frequent passes never process the same receipt concurrently.
    [DisableConcurrentExecution(timeoutInSeconds: 10 * 60)]
    public Task RunAsync() => RunAsync(countRetries: true);

    [DisableConcurrentExecution(timeoutInSeconds: 10 * 60)]
    public async Task RunAsync(bool countRetries)
    {
        var query = db.PendingReceipts
            .Include(p => p.TaxMachine)
                .ThenInclude(t => t!.Store)
            .Include(p => p.Member)
            .Where(p => p.Status == "Pending");

        if (!countRetries)
        {
            var since = DateTime.UtcNow - FrequentPassWindow;
            query = query.Where(p => p.CreatedAt >= since);
        }

        var allPending = await query.ToListAsync();

        if (allPending.Count == 0)
        {
            logger.LogInformation("AadeRetryJob: no pending receipts");
            return;
        }

        // Pre-load active schemes for all relevant companies in one query
        var companyIds = allPending
            .Select(p => p.TaxMachine?.Store?.CompanyId)
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .Distinct()
            .ToList();

        var schemes = await db.RewardSchemes
            .AsNoTracking()
            .Where(s => companyIds.Contains(s.CompanyId) && s.IsActive)
            .ToDictionaryAsync(s => s.CompanyId);

        // Exclude receipts that have already reached the company's retry limit;
        // they remain Pending for manual review and are never auto-processed further.
        var pending = allPending
            .Where(p =>
            {
                var cid = p.TaxMachine?.Store?.CompanyId;
                if (cid is null) return true; // no company resolved — handled in loop
                var max = schemes.TryGetValue(cid.Value, out var s) ? s.AadeRetryMaxCount : 5;
                return p.RetryCount < max;
            })
            .ToList();

        var skipped = allPending.Count - pending.Count;
        logger.LogInformation(
            "AadeRetryJob: {Total} pending — {Active} to process, {Skipped} excluded (retry limit reached)",
            allPending.Count, pending.Count, skipped);

        foreach (var item in pending)
        {
            var companyId = item.TaxMachine?.Store?.CompanyId;

            if (companyId is null)
            {
                item.Status    = "Failed";
                item.LastError = "TaxMachine or Store navigation missing";
                item.ProcessedAt = DateTime.UtcNow;
                await db.SaveChangesAsync();
                logger.LogWarning("AadeRetryJob: PendingReceipt {Id} has no resolvable company — marked Failed", item.Id);
                continue;
            }

            try
            {
                // Re-fetches item.QrUrl and re-validates the final (redirect-resolved) host is
                // actually an AADE host before parsing — a stored QrUrl must never be trusted
                // to still resolve to AADE without revalidation at the point it's used.
                var httpClient = httpClientFactory.CreateClient(QrSelector.HttpClientName);
                var scan = await ProviderAade.FetchAndParseAsync(item.QrUrl, httpClient);

                if (!scan.IsProviderSupported)
                {
                    CountRetry(item, countRetries);
                    item.LastError = "AADE fetch failed or host validation failed";
                    await db.SaveChangesAsync();
                    logger.LogWarning("AadeRetryJob: PendingReceipt {Id} could not be re-validated against AADE (retry {Count})", item.Id, item.RetryCount);
                    continue;
                }

                if (scan.NotSentToAade)
                {
                    CountRetry(item, countRetries);
                    item.LastError = "Receipt still not forwarded to AADE";
                    await db.SaveChangesAsync();
                    logger.LogDebug("AadeRetryJob: PendingReceipt {Id} still pending on AADE (retry {Count})", item.Id, item.RetryCount);
                    continue;
                }

                // ── Receipt is now confirmed on AADE ──────────────────────────────
                if (string.IsNullOrEmpty(scan.TransactionId) || string.IsNullOrEmpty(scan.SerialNumber))
                {
                    CountRetry(item, countRetries);
                    item.LastError = "AADE parse returned empty TransactionId or SerialNumber";
                    await db.SaveChangesAsync();
                    continue;
                }

                var member = item.Member;
                if (member is null)
                {
                    item.Status      = "Failed";
                    item.LastError   = "Member navigation missing";
                    item.ProcessedAt = DateTime.UtcNow;
                    await db.SaveChangesAsync();
                    logger.LogWarning("AadeRetryJob: PendingReceipt {Id} has no Member — marked Failed", item.Id);
                    continue;
                }

                // The live scan only accepts active members; a member who was deactivated or
                // requested deletion while the receipt was queued must not earn from it.
                if (!member.IsActive || member.IsPendingDeletion)
                {
                    await FailAsync(item, member.IsPendingDeletion ? "MemberPendingDeletion" : "MemberInactive");
                    continue;
                }

                var taxMachineInfo = await db.TaxMachines
                    .Where(t => t.SerialNumber == item.TaxMachineSerial
                             && t.Store.CompanyId == companyId.Value)
                    .Select(t => new { t.SerialNumber, t.StoreId })
                    .FirstOrDefaultAsync();

                if (taxMachineInfo is null)
                {
                    item.Status      = "Failed";
                    item.LastError   = $"TaxMachine {item.TaxMachineSerial} not registered to company {companyId}";
                    item.ProcessedAt = DateTime.UtcNow;
                    await db.SaveChangesAsync();
                    logger.LogWarning("AadeRetryJob: PendingReceipt {Id} tax machine not registered — marked Failed", item.Id);
                    continue;
                }

                // Duplicate guard — another attempt may have already created the receipt
                if (await db.Receipts.AnyAsync(r => r.Id == scan.TransactionId))
                {
                    item.Status      = "Completed";
                    item.ProcessedAt = DateTime.UtcNow;
                    await db.SaveChangesAsync();
                    logger.LogInformation("AadeRetryJob: PendingReceipt {Id} receipt already exists — marked Completed", item.Id);
                    continue;
                }

                // Same earning gates as the live scan. Receipt age is measured from when the
                // member submitted it (queue time), so AADE's own delay never ages it out.
                var gateReject =
                    await ReceiptEligibility.CheckLimitsAsync(db, companyId.Value, member, scan, item.CreatedAt)
                    ?? await ReceiptEligibility.CheckBannedVatAsync(db, companyId.Value, taxMachineInfo.StoreId, scan.MemberVatNumber);

                if (gateReject is not null)
                {
                    await FailAsync(item, gateReject);
                    continue;
                }

                var receipt = new Receipt
                {
                    Id               = scan.TransactionId,
                    MemberId         = member.Id,
                    StoreId          = taxMachineInfo.StoreId,
                    TaxMachineSerial = taxMachineInfo.SerialNumber,
                    TotalValue       = scan.TotalValue,
                    Litres           = scan.Litres,
                    FuelCode         = scan.FuelCode,
                    Provider         = scan.Provider,
                    StoreVatNumber   = scan.VatNumber,
                    MemberVatNumber  = scan.MemberVatNumber,
                    ScannedBy        = "Member",
                    ScanSource       = ScanSource.AndroidApp,
                    QrUrl            = item.QrUrl,
                    PointsAwarded    = 0,
                    ReceiptDateTime  = scan.ReceiptDateTime,
                    CreatedAt        = DateTime.UtcNow
                };
                await ReceiptLineCapture.ApplyAsync(db, companyId.Value, receipt, scan, logger);
                db.Receipts.Add(receipt);

                // Persist receipt + award points atomically (see ReceiptService.ScanAsync for
                // the same pattern) so a crash mid-sequence can't leave points credited but
                // the Receipt showing stale/zero PointsAwarded.
                await using var receiptTransaction = await db.Database.BeginTransactionAsync();

                await db.SaveChangesAsync(); // persist Receipt so PointsEngine can FK to it

                int points = await pointsEngine.EarnAsync(
                    companyId.Value, member.Id, receipt.Id,
                    scan.TotalValue, scan.Litres,
                    productCategoryId: null, memberCategoryId: member.CategoryId,
                    fuelCode: scan.FuelCode, storeId: receipt.StoreId);

                if (points > 0)
                {
                    receipt.PointsAwarded = points;
                }

                // Same as the live scan: coupons commit atomically with the receipt. The offer
                // window is judged at purchase time, but the offer must still be open now.
                await specialOfferEngine.EvaluateForReceiptAsync(
                    companyId.Value, member.Id, receipt.Id, receipt.StoreId,
                    scan.TotalValue, scan.Litres,
                    memberCategoryId: member.CategoryId,
                    fuelCode: scan.FuelCode,
                    purchasedAtUtc: scan.ReceiptDateTime);

                item.Status      = "Completed";
                item.ProcessedAt = DateTime.UtcNow;
                await db.SaveChangesAsync();
                await receiptTransaction.CommitAsync();

                logger.LogInformation(
                    "AadeRetryJob: PendingReceipt {Id} completed — receipt {ReceiptId} created, {Points} pts awarded to member {MemberId}",
                    item.Id, receipt.Id, points, member.Id);
            }
            catch (Exception ex)
            {
                CountRetry(item, countRetries);
                item.LastError = ex.Message;
                await db.SaveChangesAsync();
                logger.LogError(ex, "AadeRetryJob: error processing PendingReceipt {Id}", item.Id);
            }
        }
    }

    private static void CountRetry(PendingReceipt item, bool countRetries)
    {
        if (countRetries)
            item.RetryCount++;
    }

    /// <summary>
    /// Terminal rejection: the outcome cannot change on a later retry, so the row is closed
    /// as Failed (the dashboard counts it as given up) rather than retried until the limit.
    /// </summary>
    private async Task FailAsync(PendingReceipt item, string reasonCode)
    {
        item.Status      = "Failed";
        item.LastError   = reasonCode;
        item.ProcessedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        logger.LogInformation("AadeRetryJob: PendingReceipt {Id} rejected ({Reason}) — marked Failed", item.Id, reasonCode);
    }
}
