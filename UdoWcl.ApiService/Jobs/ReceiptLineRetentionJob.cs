using Microsoft.EntityFrameworkCore;
using UdoWcl.Models.Data;

namespace UdoWcl.ApiService.Jobs;

/// <summary>
/// Deletes receipt lines older than each company's <c>ReceiptLineRetentionMonths</c>, counted from the receipt
/// date. Runs whether or not capture is still on. The receipt, its line count and its status are kept, and so
/// are product names: they belong to the company, not to a member. Runs daily at 02:30 UTC.
/// </summary>
public class ReceiptLineRetentionJob(AppDbContext db, ILogger<ReceiptLineRetentionJob> logger)
{
    public async Task RunAsync()
    {
        var policies = await db.RewardSchemes
            .Where(s => s.ReceiptLineRetentionMonths != null)
            .GroupBy(s => s.CompanyId)
            .Select(g => new { CompanyId = g.Key, Months = g.Min(s => s.ReceiptLineRetentionMonths!.Value) })
            .ToListAsync();

        foreach (var policy in policies)
        {
            try
            {
                var cutoff = DateTime.UtcNow.AddMonths(-policy.Months);

                // A subquery, not a navigation: EF can turn a join here into a delete on receipts.
                var deleted = await db.ReceiptLines
                    .Where(l => db.Receipts.Any(r => r.Id == l.ReceiptId
                                                  && r.Store.CompanyId == policy.CompanyId
                                                  && r.ReceiptDateTime < cutoff))
                    .ExecuteDeleteAsync();

                if (deleted > 0)
                    logger.LogInformation("ReceiptLineRetentionJob: deleted {Count} lines older than {Months} months for company {CompanyId}",
                        deleted, policy.Months, policy.CompanyId);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "ReceiptLineRetentionJob: failed for company {CompanyId}", policy.CompanyId);
            }
        }
    }
}
