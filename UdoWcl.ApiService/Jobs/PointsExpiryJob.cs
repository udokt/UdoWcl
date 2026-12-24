using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.Services;
using UdoWcl.Models.Data;

namespace UdoWcl.ApiService.Jobs;

/// <summary>
/// Expires points whose ExpiresAt has passed.
/// Deducts each lot's <see cref="UdoWcl.Models.Entities.PointsExpiry.RemainingPoints"/> (not its
/// original amount — spends already consumed part of it) and records a PointsExpired transaction.
/// Lots with a NULL RemainingPoints have not been rebuilt by PointsExpiryBackfillService yet and
/// are skipped, so un-backfilled data can never cause wrong expiries.
/// Runs daily at 01:00 UTC.
/// </summary>
public class PointsExpiryJob(AppDbContext db, ILogger<PointsExpiryJob> logger, IPointsEngine pointsEngine)
{
    public async Task RunAsync()
    {
        var due = await db.PointsExpiries
            .Include(e => e.Member)
            .Where(e => !e.IsExpired && e.RemainingPoints != null
                     && e.ExpiresAt <= DateTime.UtcNow && e.Member.IsActive)
            .ToListAsync();

        if (due.Count == 0)
        {
            logger.LogInformation("PointsExpiryJob: nothing to expire");
            return;
        }

        logger.LogInformation("PointsExpiryJob: expiring {Count} record(s)", due.Count);

        const int chunkSize = 500;
        var processedInChunk = 0;

        foreach (var expiry in due)
        {
            try
            {
                var remaining = expiry.RemainingPoints!.Value;
                if (remaining > 0)
                {
                    // Funnel the balance mutation + audit transaction through the single
                    // authoritative primitive; isExpiry clamps the deduction to the member's
                    // current usable balance and increments ExpiredPoints accordingly.
                    var tx = await pointsEngine.ApplyDeltaAsync(expiry.Member, remaining, "PointsExpired",
                        notes: $"Πόντοι έληξαν στις {DateTime.UtcNow:dd/MM/yyyy}",
                        isExpiry: true, evaluateTier: false);

                    logger.LogInformation("PointsExpiryJob: expired {Points} pts for member {MemberId}",
                        -tx.Points, expiry.MemberId);
                }

                // A fully spent lot is just closed — no 0-point ledger row.
                expiry.RemainingPoints = 0;
                expiry.IsExpired   = true;
                expiry.ProcessedAt = DateTime.UtcNow;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "PointsExpiryJob: failed for expiry {ExpiryId}", expiry.Id);
                continue;
            }

            processedInChunk++;
            if (processedInChunk >= chunkSize)
            {
                await db.SaveChangesAsync();
                processedInChunk = 0;
            }
        }

        if (processedInChunk > 0)
            await db.SaveChangesAsync();
    }
}

