using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using UdoWcl.ApiService.Services;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Jobs;

/// <summary>
/// Post-hoc campaign attribution (Pass 1). Stamps <c>MemberTransaction.CampaignId</c> on
/// point-earning transactions that were driven by a campaign, without ever touching the
/// earn hot path (<c>PointsEngine.EarnAsync</c>).
///
/// A transaction is attributed to a campaign when ALL of the following hold:
///   1. It is a "PointsEarned" transaction with a PointsRuleId and no CampaignId yet.
///   2. A campaign exists whose promoted PointsRuleId equals the transaction's PointsRuleId
///      (one-rule-per-campaign is enforced at creation, so this is a clean match).
///   3. The member was actually sent that campaign (a NotificationLog row with Status="Sent"
///      exists) at or before the earn.
///
/// The attribution window is implicit: an expired PointsRule cannot fire in EarnAsync, so a
/// rule-matched earn can only physically occur inside the rule's active period. If several
/// eligible campaigns share the same rule over time, the most recent qualifying send wins
/// (last-touch tie-break).
///
/// Idempotent: only rows with CampaignId == null are considered, so re-runs are safe.
/// Runs once daily, after the AADE retry job so the day's earns are settled first.
/// </summary>
public class CampaignAttributionJob(
    AppDbContext db,
    ILogger<CampaignAttributionJob> logger,
    IServiceScopeFactory? scopes = null)
{
    /// <summary>Only look back this many days so the nightly run stays cheap.</summary>
    private const int LookbackDays = 14;

    public async Task RunAsync()
    {
        // Pass 1: attribution. Pass 2: measurement. Measurement must always run — even on
        // nights when there is nothing new to attribute — so figures refresh while the
        // promoted rule's window is still open.
        await AttributeAsync();
        await MeasureAsync();
        await MeasureSpecialOfferCampaignsAsync();
        await MeasureEvidenceAsync();
    }

    /// <summary>
    /// Pass 3. Writes the new evidence columns and tables only. Each campaign is saved on its
    /// own, so one failure cannot change the others. The legacy columns are not touched.
    /// </summary>
    private async Task MeasureEvidenceAsync()
    {
        var ids = await db.Campaigns
            .Where(c => c.SentAt != null
                     && c.Kind != Campaign.KindAnnouncement
                     && (c.PointsRuleId != null || c.SpecialOfferId != null || c.SpecialOfferPackageId != null))
            .Select(c => c.Id)
            .ToListAsync();

        var measured = 0;
        foreach (var id in ids)
        {
            try
            {
                if (scopes is not null)
                {
                    using var scope = scopes.CreateScope();
                    var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                    await CampaignEvidenceMeasure.MeasureOneAsync(ctx, id);
                    await ctx.SaveChangesAsync();
                }
                else
                {
                    await CampaignEvidenceMeasure.MeasureOneAsync(db, id);
                    await db.SaveChangesAsync();
                }

                measured++;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "CampaignAttributionJob: evidence measurement failed for campaign {CampaignId}", id);
                if (scopes is null)
                    db.ChangeTracker.Clear();
            }
        }

        logger.LogInformation("CampaignAttributionJob: evidence measured {Count} of {Total} campaigns", measured, ids.Count);
    }

    private async Task AttributeAsync()
    {
        var cutoff = DateTime.UtcNow.AddDays(-LookbackDays);

        // 1. Unattributed rule-based earns in the lookback window.
        var earns = await db.MemberTransactions
            .Where(t => t.TransactionKind == "PointsEarned"
                     && t.CampaignId == null
                     && t.PointsRuleId != null
                     && t.CreatedAt >= cutoff)
            .Select(t => new { t.Id, t.MemberId, t.PointsRuleId, t.CreatedAt })
            .ToListAsync();

        if (earns.Count == 0)
        {
            logger.LogInformation("CampaignAttributionJob: no unattributed earns in the last {Days} days", LookbackDays);
            return;
        }

        var ruleIds = earns.Select(e => e.PointsRuleId!.Value).Distinct().ToList();

        // 2. Candidate campaigns keyed by the rule they promote.
        var campaigns = await db.Campaigns
            .Where(c => c.PointsRuleId != null && ruleIds.Contains(c.PointsRuleId.Value))
            .Select(c => new { c.Id, PointsRuleId = c.PointsRuleId!.Value })
            .ToListAsync();

        if (campaigns.Count == 0)
        {
            logger.LogInformation("CampaignAttributionJob: {Count} earns but no campaigns promote their rules", earns.Count);
            return;
        }

        var campaignIds = campaigns.Select(c => c.Id).ToList();
        var campaignsByRule = campaigns
            .GroupBy(c => c.PointsRuleId)
            .ToDictionary(g => g.Key, g => g.Select(c => c.Id).ToHashSet());

        // 3. "Sent" notification logs for those campaigns, keyed by (member, campaign) -> latest SentAt.
        var sends = await db.NotificationLogs
            .Where(n => n.Status == "Sent"
                     && n.CampaignId != null
                     && campaignIds.Contains(n.CampaignId.Value))
            .Select(n => new { n.MemberId, CampaignId = n.CampaignId!.Value, n.SentAt })
            .ToListAsync();

        var latestSendByMemberCampaign = sends
            .GroupBy(s => (s.MemberId, s.CampaignId))
            .ToDictionary(g => g.Key, g => g.Max(s => s.SentAt));

        var stamped = 0;

        foreach (var earn in earns)
        {
            if (!campaignsByRule.TryGetValue(earn.PointsRuleId!.Value, out var ruleCampaignIds))
                continue;

            // Among campaigns promoting this rule, keep those the member was actually sent
            // at or before the earn, then pick the most recent send (last-touch).
            int? winningCampaignId = null;
            DateTime bestSentAt = DateTime.MinValue;

            foreach (var campaignId in ruleCampaignIds)
            {
                if (latestSendByMemberCampaign.TryGetValue((earn.MemberId, campaignId), out var sentAt)
                    && sentAt.HasValue
                    && sentAt.Value <= earn.CreatedAt
                    && sentAt.Value > bestSentAt)
                {
                    bestSentAt = sentAt.Value;
                    winningCampaignId = campaignId;
                }
            }

            if (winningCampaignId is null)
                continue;

            var tx = await db.MemberTransactions.FindAsync(earn.Id);
            if (tx is null || tx.CampaignId != null) continue; // re-check for idempotency

            tx.CampaignId = winningCampaignId;
            stamped++;
        }

        if (stamped > 0)
            await db.SaveChangesAsync();

        logger.LogInformation(
            "CampaignAttributionJob: examined {Earns} earns, stamped {Stamped} with a campaign",
            earns.Count, stamped);
    }

    // ── Measurement (Pass 2) ────────────────────────────────────────────────────

    /// <summary>Minimums below which a lift figure is treated as statistical noise.</summary>
    private const int MinSentForSignificance = 500;
    private const int MinControlForSignificance = 30;
    private const int MinConvertedForSignificance = 20;

    /// <summary>
    /// Recomputes per-campaign lift for every attributable campaign that has been sent, and
    /// upserts one <see cref="CampaignResult"/> row per campaign. Idempotent — safe to re-run
    /// nightly; figures simply refresh (including while the promoted rule's window is still open).
    /// </summary>
    private async Task MeasureAsync()
    {
        var campaigns = await db.Campaigns
            .Where(c => c.PointsRuleId != null && c.SentAt != null)
            .Select(c => new { c.Id, c.CompanyId, c.PointsRuleId, c.SentAt, c.CreatedAt })
            .ToListAsync();

        if (campaigns.Count == 0)
            return;

        // Euros-per-point per company. Prefer the scheme's explicit EuroPerPoint (manual
        // override). Otherwise infer a redemption-weighted blended rate from the REAL cost of
        // each historical redemption, resolved per reward in priority order:
        //   1. CouponOrderTracking.Price   — the actual shipped cost of a tiered gift (truth).
        //   2. Redemption.FundedCost       — snapshot, at redemption time, of the company's
        //                                    funded share of a cost-shared "for all" reward
        //                                    (e.g. €2 of a €4 fuel discount).
        //   3. Redemption.EstimatedCost    — snapshot, at redemption time, of the estimated
        //                                    buy price of a gift not yet shipped.
        //   4. Redemption.Value            — legacy last resort (perceived value at redemption).
        // These are snapshot columns on Redemption itself (not RewardType) so a later edit to
        // the RewardType's cost fields can never retroactively change a historical redemption's
        // cost. Blended rate = Σ(resolvedCost) / Σ(PointsSpent). This self-corrects nightly as
        // gifts ship and their estimate is replaced by the actual Price.
        var companyIds = campaigns.Select(c => c.CompanyId).Distinct().ToList();

        var explicitRates = await db.RewardSchemes
            .Where(s => companyIds.Contains(s.CompanyId) && s.IsActive && s.EuroPerPoint != null)
            .Select(s => new { s.CompanyId, Rate = s.EuroPerPoint!.Value })
            .ToListAsync();
        var euroPerPointExplicit = explicitRates
            .GroupBy(x => x.CompanyId)
            .ToDictionary(g => g.Key, g => g.First().Rate);

        var redemptionCosts = await db.Redemptions
            .Where(r => companyIds.Contains(r.RewardType.CompanyId) && r.PointsSpent > 0)
            .Select(r => new
            {
                r.RewardType.CompanyId,
                r.PointsSpent,
                ActualPrice = r.OrderTracking != null ? r.OrderTracking.Price : null,
                r.FundedCost,
                r.EstimatedCost,
                r.Value
            })
            .ToListAsync();

        var inferredRate = redemptionCosts
            .GroupBy(r => r.CompanyId)
            .ToDictionary(
                g => g.Key,
                g =>
                {
                    var totalCost = g.Sum(r =>
                        r.ActualPrice ?? r.FundedCost ?? r.EstimatedCost ?? r.Value);
                    var totalPoints = g.Sum(r => r.PointsSpent);
                    return totalPoints > 0 ? totalCost / totalPoints : 0m;
                });

        decimal? EuroPerPoint(int companyId) =>
            euroPerPointExplicit.TryGetValue(companyId, out var e) ? e
            : inferredRate.TryGetValue(companyId, out var i) ? i
            : null;

        var existingResults = await db.CampaignResults
            .Where(r => campaigns.Select(c => c.Id).Contains(r.CampaignId))
            .ToDictionaryAsync(r => r.CampaignId);

        foreach (var c in campaigns)
        {
            // A frozen result is the record. Later nights must not rewrite its window or legacy figures.
            if (existingResults.TryGetValue(c.Id, out var frozen) && frozen.FinalizedAt is not null)
                continue;

            var rule = await db.PointsRules
                .Where(r => r.Id == c.PointsRuleId!.Value)
                .Select(r => new { r.ValidFrom, r.ValidTo })
                .FirstOrDefaultAsync();

            var windowStart = rule?.ValidFrom ?? c.SentAt ?? c.CreatedAt;
            var windowEnd   = rule?.ValidTo ?? DateTime.UtcNow;

            // Audience buckets (distinct members) from the notification log.
            var treatmentMembers = await db.NotificationLogs
                .Where(n => n.CampaignId == c.Id && n.Status == "Sent")
                .Select(n => n.MemberId).Distinct().ToListAsync();

            var controlMembers = await db.NotificationLogs
                .Where(n => n.CampaignId == c.Id && n.Status == "ControlHoldout")
                .Select(n => n.MemberId).Distinct().ToListAsync();

            var sentCount = treatmentMembers.Count;
            var controlCount = controlMembers.Count;

            // Treatment conversions = attributed earns for this campaign.
            var attributed = await db.MemberTransactions
                .Where(t => t.CampaignId == c.Id)
                .Select(t => new { t.MemberId, t.Points, t.Value })
                .ToListAsync();

            var treatmentConverted = attributed.Select(a => a.MemberId).Distinct().Count();
            var pointsCost = attributed.Sum(a => a.Points);
            var avgValue = attributed.Count > 0 ? attributed.Average(a => a.Value) : 0m;

            // Control conversions = control members who earned via the same rule inside the window,
            // organically (they were never contacted).
            var controlConverted = controlCount == 0 ? 0 : await db.MemberTransactions
                .Where(t => t.TransactionKind == "PointsEarned"
                         && t.PointsRuleId == c.PointsRuleId
                         && controlMembers.Contains(t.MemberId)
                         && t.CreatedAt >= windowStart
                         && t.CreatedAt <= windowEnd)
                .Select(t => t.MemberId).Distinct().CountAsync();

            var treatmentRate = sentCount > 0 ? (double)treatmentConverted / sentCount : 0.0;
            var controlRate   = controlCount > 0 ? (double)controlConverted / controlCount : 0.0;

            // With no control group we cannot isolate lift; fall back to gross conversions.
            var incrementalConversions = controlCount > 0
                ? (treatmentRate - controlRate) * sentCount
                : treatmentConverted;

            var incrementalRevenue = decimal.Round((decimal)incrementalConversions * avgValue, 2, MidpointRounding.AwayFromZero);
            var pointsCostEuro = EuroPerPoint(c.CompanyId) is decimal rate
                ? decimal.Round(pointsCost * rate, 2, MidpointRounding.AwayFromZero)
                : 0m;
            var netValue = incrementalRevenue - pointsCostEuro;

            var isSignificant = controlCount >= MinControlForSignificance
                             && sentCount >= MinSentForSignificance
                             && (treatmentConverted + controlConverted) >= MinConvertedForSignificance;

            if (!existingResults.TryGetValue(c.Id, out var result))
            {
                result = new CampaignResult { CampaignId = c.Id };
                db.CampaignResults.Add(result);
            }

            result.ComputedAt = DateTime.UtcNow;
            result.WindowStart = windowStart;
            result.WindowEnd = windowEnd;
            result.SentCount = sentCount;
            result.ControlCount = controlCount;
            result.TreatmentConverted = treatmentConverted;
            result.ControlConverted = controlConverted;
            result.TreatmentRate = treatmentRate;
            result.ControlRate = controlRate;
            result.IncrementalConversions = incrementalConversions;
            result.IncrementalRevenue = incrementalRevenue;
            result.PointsCost = pointsCost;
            result.PointsCostEuro = pointsCostEuro;
            result.NetValue = netValue;
            result.IsSignificant = isSignificant;
        }

        await db.SaveChangesAsync();

        logger.LogInformation("CampaignAttributionJob: measured {Count} campaigns", campaigns.Count);
    }

    /// <summary>
    /// Pass 2b: lift for campaigns that promote a <see cref="SpecialOffer"/>. A conversion is a
    /// member who earned at least one coupon for the offer (i.e. made a qualifying purchase)
    /// inside the window; coupons cancelled because their receipt was reversed do not count.
    /// Coupons carry no CampaignId (the offer engine is never touched), so treatment and control
    /// are measured identically — by membership in the frozen Sent / ControlHoldout groups over
    /// the same window, which starts at the send (or the offer start, if later).
    /// The offer's product subsidy is not modelled: PointsCost = 0 and NetValue = IncrementalRevenue.
    ///
    /// Choice-package campaigns are measured the same way on the coupons stamped with the
    /// package at issue: a qualifying purchase unlocks every option at once, so a converted
    /// member counts once whichever option they picked (or several options were offered).
    /// The window is the package's dates.
    /// </summary>
    private async Task MeasureSpecialOfferCampaignsAsync()
    {
        var campaigns = await db.Campaigns
            .Where(c => (c.SpecialOfferId != null || c.SpecialOfferPackageId != null)
                     && c.PointsRuleId == null && c.SentAt != null)
            .Select(c => new { c.Id, c.SpecialOfferId, c.SpecialOfferPackageId, c.SentAt, c.CreatedAt })
            .ToListAsync();

        if (campaigns.Count == 0)
            return;

        var campaignIds = campaigns.Select(c => c.Id).ToList();
        var existingResults = await db.CampaignResults
            .Where(r => campaignIds.Contains(r.CampaignId))
            .ToDictionaryAsync(r => r.CampaignId);

        foreach (var c in campaigns)
        {
            if (existingResults.TryGetValue(c.Id, out var frozen) && frozen.FinalizedAt is not null)
                continue;

            DateTime? validFrom, validTo;
            IQueryable<SpecialOfferCoupon> couponScope;
            if (c.SpecialOfferPackageId is { } packageId)
            {
                var package = await db.SpecialOfferPackages
                    .Where(p => p.Id == packageId)
                    .Select(p => new { p.ValidFrom, p.ValidTo })
                    .FirstOrDefaultAsync();
                (validFrom, validTo) = (package?.ValidFrom, package?.ValidTo);
                couponScope = db.SpecialOfferCoupons.Where(k => k.SpecialOfferPackageId == packageId);
            }
            else
            {
                var offerId = c.SpecialOfferId!.Value;
                var offer = await db.SpecialOffers
                    .Where(o => o.Id == offerId)
                    .Select(o => new { o.ValidFrom, o.ValidTo })
                    .FirstOrDefaultAsync();
                (validFrom, validTo) = (offer?.ValidFrom, offer?.ValidTo);
                couponScope = db.SpecialOfferCoupons.Where(k => k.SpecialOfferId == offerId);
            }

            var sentAt = c.SentAt ?? c.CreatedAt;
            var windowStart = validFrom is DateTime from && from > sentAt ? from : sentAt;
            var windowEnd   = validTo ?? DateTime.UtcNow;

            var treatmentMembers = await db.NotificationLogs
                .Where(n => n.CampaignId == c.Id && n.Status == "Sent")
                .Select(n => n.MemberId).Distinct().ToListAsync();

            var controlMembers = await db.NotificationLogs
                .Where(n => n.CampaignId == c.Id && n.Status == "ControlHoldout")
                .Select(n => n.MemberId).Distinct().ToListAsync();

            var sentCount = treatmentMembers.Count;
            var controlCount = controlMembers.Count;

            var coupons = await couponScope
                .Where(k => k.IssuedAt >= windowStart
                         && k.IssuedAt <= windowEnd
                         && (k.Status != "Cancelled" || k.CancelReason != "ReceiptReversed")
                         && (treatmentMembers.Contains(k.MemberId) || controlMembers.Contains(k.MemberId)))
                .Select(k => new { k.MemberId, k.QualifyingReceiptId })
                .ToListAsync();

            var treatmentSet = treatmentMembers.ToHashSet();
            var treatmentCoupons = coupons.Where(k => treatmentSet.Contains(k.MemberId)).ToList();

            var treatmentConverted = treatmentCoupons.Select(k => k.MemberId).Distinct().Count();
            var controlConverted = coupons
                .Where(k => !treatmentSet.Contains(k.MemberId))
                .Select(k => k.MemberId).Distinct().Count();

            // Sibling coupons from one qualifying receipt share it — average each receipt once.
            var receiptIds = treatmentCoupons.Select(k => k.QualifyingReceiptId).Distinct().ToList();
            var avgValue = receiptIds.Count == 0 ? 0m : await db.Receipts
                .Where(r => receiptIds.Contains(r.Id))
                .Select(r => (decimal?)r.TotalValue)
                .AverageAsync() ?? 0m;

            var treatmentRate = sentCount > 0 ? (double)treatmentConverted / sentCount : 0.0;
            var controlRate   = controlCount > 0 ? (double)controlConverted / controlCount : 0.0;

            var incrementalConversions = controlCount > 0
                ? (treatmentRate - controlRate) * sentCount
                : treatmentConverted;

            var incrementalRevenue = decimal.Round((decimal)incrementalConversions * avgValue, 2, MidpointRounding.AwayFromZero);

            var isSignificant = controlCount >= MinControlForSignificance
                             && sentCount >= MinSentForSignificance
                             && (treatmentConverted + controlConverted) >= MinConvertedForSignificance;

            if (!existingResults.TryGetValue(c.Id, out var result))
            {
                result = new CampaignResult { CampaignId = c.Id };
                db.CampaignResults.Add(result);
            }

            result.ComputedAt = DateTime.UtcNow;
            result.WindowStart = windowStart;
            result.WindowEnd = windowEnd;
            result.SentCount = sentCount;
            result.ControlCount = controlCount;
            result.TreatmentConverted = treatmentConverted;
            result.ControlConverted = controlConverted;
            result.TreatmentRate = treatmentRate;
            result.ControlRate = controlRate;
            result.IncrementalConversions = incrementalConversions;
            result.IncrementalRevenue = incrementalRevenue;
            result.PointsCost = 0;
            result.PointsCostEuro = 0m;
            result.NetValue = incrementalRevenue;
            result.IsSignificant = isSignificant;
        }

        await db.SaveChangesAsync();

        logger.LogInformation("CampaignAttributionJob: measured {Count} special-offer campaigns", campaigns.Count);
    }
}
