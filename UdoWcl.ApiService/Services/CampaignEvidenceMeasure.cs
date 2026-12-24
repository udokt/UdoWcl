using Microsoft.EntityFrameworkCore;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Services;

/// <summary>
/// Nightly evidence step. Writes only the new columns and the new tables.
/// The legacy <c>IncrementalRevenue</c> / <c>NetValue</c> / <c>IsSignificant</c> columns
/// are left exactly as the earlier passes wrote them.
/// A final result is never recalculated.
/// </summary>
public static class CampaignEvidenceMeasure
{
    public static async Task MeasureOneAsync(AppDbContext db, int campaignId, DateTime? nowUtc = null, CancellationToken ct = default)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        var campaign = await db.Campaigns.AsNoTracking()
            .Where(c => c.Id == campaignId)
            .Select(c => new
            {
                c.Id,
                c.Kind,
                c.PointsRuleId,
                c.SpecialOfferId,
                c.SpecialOfferPackageId,
                c.SentAt
            })
            .FirstOrDefaultAsync(ct);
        if (campaign is null || campaign.SentAt is null) return;
        if (campaign.Kind == Campaign.KindAnnouncement) return;
        if (campaign.PointsRuleId is null && campaign.SpecialOfferId is null && campaign.SpecialOfferPackageId is null)
            return;

        var result = await db.CampaignResults.FirstOrDefaultAsync(r => r.CampaignId == campaignId, ct);
        if (result is null || result.FinalizedAt is not null) return;

        // The legacy rule window starts at the rule's ValidFrom, which can be long before the send.
        // Neither group could react to the message before it was sent.
        var sentAt = campaign.SentAt.Value;
        var windowStart = result.WindowStart is DateTime legacyStart && legacyStart > sentAt ? legacyStart : sentAt;
        var windowEnd = result.WindowEnd ?? now;
        var (treatment, control) = await LoadGroupsAsync(db, campaignId, ct);
        control.ExceptWith(treatment);

        var isOffer = campaign.SpecialOfferId is not null || campaign.SpecialOfferPackageId is not null;
        DateTime? validTo = await LoadValidToAsync(db, campaign.PointsRuleId, campaign.SpecialOfferId, campaign.SpecialOfferPackageId, ct);
        var optionIds = await LoadOptionIdsAsync(db, campaign.SpecialOfferId, campaign.SpecialOfferPackageId, ct);

        var elapsedEnd = now < windowEnd ? now : windowEnd;
        var before = CampaignMeasurement.BeforePeriod(windowStart, windowEnd, now);
        var beforeDays = CampaignMeasurement.WholeDays(before.Length);

        var row = new CampaignSlice(campaign.Id, campaign.PointsRuleId, campaign.SpecialOfferId, campaign.SpecialOfferPackageId);
        var treatmentStats = await MeasureGroupAsync(
            db, row, treatment, CampaignAssignment.GroupTreatment,
            windowStart, elapsedEnd, before.Start, before.End, beforeDays, optionIds, isOffer, now, ct);
        var controlStats = await MeasureGroupAsync(
            db, row, control, CampaignAssignment.GroupControl,
            windowStart, elapsedEnd, before.Start, before.End, beforeDays, optionIds, isOffer, now, ct);

        await UpsertGroupAsync(db, campaignId, treatmentStats, now, ct);
        await UpsertGroupAsync(db, campaignId, controlStats, now, ct);

        var treatmentOutcome = isOffer ? treatmentStats.MembersUsed : treatmentStats.MembersQualified;
        var controlOutcome = isOffer ? controlStats.MembersUsed : controlStats.MembersQualified;
        var rate = CampaignMeasurement.RateDifference(
            treatmentOutcome, treatment.Count, controlOutcome, control.Count);
        var spend = CampaignMeasurement.SpendDifference(treatmentStats.SpendStats, controlStats.SpendStats);
        var evidence = CampaignMeasurement.Evidence(
            treatment.Count, control.Count, treatmentOutcome + controlOutcome, rate);

        var hasOpen = isOffer && await HasOpenCouponAsync(
            db, treatment, control, campaign.SpecialOfferId, campaign.SpecialOfferPackageId, now, ct);
        var status = CampaignMeasurement.ResolveStatus(validTo, now, windowEnd, hasOpen);

        result.MeasurementVersion = CampaignMeasurement.Version;
        result.Status = status;
        result.EvidenceLabel = evidence;
        result.OutcomeKind = isOffer ? CampaignMeasurement.OutcomeCouponUsed : CampaignMeasurement.OutcomeRuleEarn;
        if (evidence == CampaignMeasurement.EvidenceInsufficient)
        {
            result.RateDifferenceLow = null;
            result.RateDifferenceHigh = null;
            result.SpendDifferenceLow = null;
            result.SpendDifferenceHigh = null;
        }
        else
        {
            result.RateDifferenceLow = rate?.Low;
            result.RateDifferenceHigh = rate?.High;
            result.SpendDifferenceLow = spend is null ? null : decimal.Round(spend.Value.Low, 2, MidpointRounding.AwayFromZero);
            result.SpendDifferenceHigh = spend is null ? null : decimal.Round(spend.Value.High, 2, MidpointRounding.AwayFromZero);
        }

        // A point estimate from a tiny group is noise; store it only where the ranges are stored.
        result.NetValueEstimate = evidence == CampaignMeasurement.EvidenceInsufficient
            ? null
            : NetValue(
                isOffer, treatment.Count, control.Count,
                treatmentStats, controlStats, result.PointsCostEuro);

        if (isOffer)
            await LinkUnambiguousCouponsAsync(db, campaign.Id, campaign.SpecialOfferId, campaign.SpecialOfferPackageId, windowStart, windowEnd, treatment, control, now, ct);

        if (status == CampaignMeasurement.StatusFinal)
            result.FinalizedAt = now;
        else
            await AddSnapshotIfNewDayAsync(db, result, treatmentOutcome, controlOutcome, now, ct);
    }

    private static decimal? NetValue(
        bool isOffer, int treatmentN, int controlN,
        GroupStats treatment, GroupStats control, decimal pointsCostEuro)
    {
        if (treatmentN <= 0 || controlN <= 0) return null;

        var extraSpend = (treatment.SpendStats.Mean - control.SpendStats.Mean) * treatmentN;
        decimal offerCost;
        if (isOffer)
        {
            var tNet = SpecialOfferReportService.NetOfferCost(treatment.ProductCost, treatment.CashCollected, treatment.UnknownCostCount);
            var cNet = SpecialOfferReportService.NetOfferCost(control.ProductCost, control.CashCollected, control.UnknownCostCount);
            if (tNet is null || cNet is null) return null;
            offerCost = (tNet.Value / treatmentN - cNet.Value / controlN) * treatmentN;
        }
        else
        {
            offerCost = 0;
        }

        var points = isOffer ? 0m : pointsCostEuro;
        return decimal.Round(extraSpend - offerCost - points, 2, MidpointRounding.AwayFromZero);
    }

    private static async Task<GroupStats> MeasureGroupAsync(
        AppDbContext db,
        CampaignSlice campaign,
        HashSet<int> members,
        string group,
        DateTime windowStart,
        DateTime elapsedEnd,
        DateTime beforeStart,
        DateTime beforeEnd,
        int beforeDays,
        List<int> optionIds,
        bool isOffer,
        DateTime now,
        CancellationToken ct)
    {
        var delivered = group == CampaignAssignment.GroupControl
            ? 0
            : await DeliveredCountAsync(db, campaign.Id, members, ct);

        var windowSpend = await LoadSpendAsync(db, members, windowStart, elapsedEnd, ct);
        var beforeSpend = await LoadSpendAsync(db, members, beforeStart, beforeEnd, ct);
        var viewers = await OfferCardViewersAsync(db, members, optionIds, windowStart, elapsedEnd, ct);

        var purchases = isOffer
            ? await LoadPurchasesAsync(db, members, campaign.SpecialOfferId, campaign.SpecialOfferPackageId, windowStart, campaignWindowEnd: elapsedEnd, now, ct)
            : await LoadRuleQualificationsAsync(db, members, campaign.PointsRuleId, windowStart, elapsedEnd, ct);

        return new GroupStats(
            group, members.Count, delivered, purchases, viewers,
            windowSpend.Visits, windowSpend.Spend, windowSpend.Litres,
            beforeSpend.Visits, beforeSpend.Spend, beforeSpend.Litres, beforeDays,
            CampaignMeasurement.SpendOf(members.Count, windowSpend.MemberSpends));
    }

    private static async Task<PurchaseStats> LoadPurchasesAsync(
        AppDbContext db, HashSet<int> members, int? offerId, int? packageId,
        DateTime windowStart, DateTime campaignWindowEnd, DateTime now, CancellationToken ct)
    {
        if (members.Count == 0) return PurchaseStats.Empty;
        var ids = members.ToList();
        var coupons = await db.SpecialOfferCoupons.AsNoTracking()
            .Where(k => ids.Contains(k.MemberId)
                     && k.IssuedAt >= windowStart
                     && k.IssuedAt <= campaignWindowEnd
                     && (packageId != null
                         ? k.SpecialOfferPackageId == packageId
                         : k.SpecialOfferId == offerId))
            .Select(k => new CouponRow(
                k.Id, k.CycleKey, k.MemberId, k.Status, k.CancelReason, k.ExpiresAt,
                k.CashPriceSnapshot, k.UnitCostSnapshot))
            .ToListAsync(ct);

        return SummariseCycles(coupons, now);
    }

    private static PurchaseStats SummariseCycles(List<CouponRow> coupons, DateTime now)
    {
        if (coupons.Count == 0) return PurchaseStats.Empty;

        var cycles = coupons.GroupBy(c => string.IsNullOrEmpty(c.CycleKey) ? $"coupon:{c.Id}" : c.CycleKey);
        int used = 0, expired = 0, open = 0, lost = 0, voided = 0;
        var qualifiedMembers = new HashSet<int>();
        var usedMembers = new HashSet<int>();
        decimal cash = 0, cost = 0;
        var unknown = 0;

        foreach (var cycle in cycles)
        {
            var rows = cycle.ToList();
            var outcome = SpecialOfferReportService.PurchaseOutcome(rows.Select(c => (
                c.Status,
                c.CancelReason,
                c.Status == "Issued" && c.ExpiresAt is not null && c.ExpiresAt <= now)));
            var memberId = rows[0].MemberId;
            qualifiedMembers.Add(memberId);
            switch (outcome)
            {
                case "Used":
                    used++;
                    usedMembers.Add(memberId);
                    var chosen = rows.First(c => c.Status == "Used");
                    cash += chosen.Cash;
                    cost += chosen.UnitCost ?? 0;
                    if (chosen.UnitCost is null) unknown++;
                    break;
                case "Expired": expired++; break;
                case "Open": open++; break;
                case "LostToOtherOffer": lost++; break;
                default: voided++; break;
            }
        }

        return new PurchaseStats(cycles.Count(), qualifiedMembers.Count, used, expired, open, lost, voided, usedMembers.Count, cash, cost, unknown);
    }

    /// <summary>
    /// Members who earned through the promoted rule inside the window. The same test for both
    /// groups: last-touch attribution (<c>MemberTransaction.CampaignId</c>) only exists for the
    /// treatment group and loses earns to a later campaign for the same rule, so it would bias
    /// the comparison.
    /// </summary>
    private static async Task<PurchaseStats> LoadRuleQualificationsAsync(
        AppDbContext db, HashSet<int> members, int? ruleId,
        DateTime windowStart, DateTime windowEnd, CancellationToken ct)
    {
        if (members.Count == 0 || ruleId is null || windowEnd <= windowStart) return PurchaseStats.Empty;
        var ids = members.ToList();
        var memberIds = await db.MemberTransactions.AsNoTracking()
            .Where(t => t.TransactionKind == "PointsEarned"
                     && t.PointsRuleId == ruleId
                     && ids.Contains(t.MemberId)
                     && t.CreatedAt >= windowStart
                     && t.CreatedAt <= windowEnd)
            .Select(t => t.MemberId)
            .Distinct()
            .ToListAsync(ct);

        return new PurchaseStats(memberIds.Count, memberIds.Count, 0, 0, 0, 0, 0, 0, 0, 0, 0);
    }

    private static async Task<SpendWindow> LoadSpendAsync(
        AppDbContext db, HashSet<int> members, DateTime from, DateTime to, CancellationToken ct)
    {
        if (members.Count == 0 || to <= from) return SpendWindow.Empty;
        var ids = members.ToList();
        var rows = await db.Receipts.AsNoTracking()
            .Where(r => ids.Contains(r.MemberId) && r.ReceiptDateTime >= from && r.ReceiptDateTime < to)
            .Select(r => new { r.MemberId, r.TotalValue, r.Litres })
            .ToListAsync(ct);
        if (rows.Count == 0) return SpendWindow.Empty;

        var byMember = rows.GroupBy(r => r.MemberId).Select(g => g.Sum(x => x.TotalValue)).ToList();
        return new SpendWindow(
            rows.Count,
            rows.Sum(r => r.TotalValue),
            rows.Sum(r => (decimal)r.Litres),
            byMember);
    }

    private static async Task<int> OfferCardViewersAsync(
        AppDbContext db, HashSet<int> members, List<int> optionIds,
        DateTime from, DateTime to, CancellationToken ct)
    {
        if (members.Count == 0 || optionIds.Count == 0 || to <= from) return 0;
        var ids = members.ToList();
        return await db.ContentInteractions.AsNoTracking()
            .Where(i => i.ContentType == ContentInteractionType.SpecialOffer
                     && (i.EventType == ContentInteractionEventType.Impression
                         || i.EventType == ContentInteractionEventType.Click)
                     && optionIds.Contains(i.ContentId)
                     && ids.Contains(i.MemberId)
                     && i.OccurredAt >= from
                     && i.OccurredAt < to)
            .Select(i => i.MemberId)
            .Distinct()
            .CountAsync(ct);
    }

    private static async Task<int> DeliveredCountAsync(AppDbContext db, int campaignId, HashSet<int> members, CancellationToken ct)
    {
        if (members.Count == 0) return 0;
        var ids = members.ToList();
        var delivered = await db.NotificationLogs.AsNoTracking()
            .Where(n => n.CampaignId == campaignId && n.DeliveryStatus == "Delivered" && ids.Contains(n.MemberId))
            .Select(n => n.MemberId)
            .Distinct()
            .CountAsync(ct);
        return delivered;
    }

    private static async Task<(HashSet<int> Treatment, HashSet<int> Control)> LoadGroupsAsync(
        AppDbContext db, int campaignId, CancellationToken ct)
    {
        var assignments = await db.CampaignAssignments.AsNoTracking()
            .Where(a => a.CampaignId == campaignId)
            .Select(a => new { a.MemberId, a.Group })
            .ToListAsync(ct);
        if (assignments.Count > 0)
        {
            return (
                assignments.Where(a => a.Group == CampaignAssignment.GroupTreatment).Select(a => a.MemberId).ToHashSet(),
                assignments.Where(a => a.Group == CampaignAssignment.GroupControl).Select(a => a.MemberId).ToHashSet());
        }

        var logs = await db.NotificationLogs.AsNoTracking()
            .Where(n => n.CampaignId == campaignId && (n.Status == "Sent" || n.Status == "ControlHoldout"))
            .Select(n => new { n.MemberId, n.Status })
            .ToListAsync(ct);
        return (
            logs.Where(n => n.Status == "Sent").Select(n => n.MemberId).ToHashSet(),
            logs.Where(n => n.Status == "ControlHoldout").Select(n => n.MemberId).ToHashSet());
    }

    private static async Task<DateTime?> LoadValidToAsync(
        AppDbContext db, int? ruleId, int? offerId, int? packageId, CancellationToken ct)
    {
        if (packageId is int pid)
            return await db.SpecialOfferPackages.Where(p => p.Id == pid).Select(p => p.ValidTo).FirstOrDefaultAsync(ct);
        if (offerId is int oid)
            return await db.SpecialOffers.Where(o => o.Id == oid).Select(o => o.ValidTo).FirstOrDefaultAsync(ct);
        if (ruleId is int rid)
            return await db.PointsRules.Where(r => r.Id == rid).Select(r => (DateTime?)r.ValidTo).FirstOrDefaultAsync(ct);
        return null;
    }

    private static async Task<List<int>> LoadOptionIdsAsync(AppDbContext db, int? offerId, int? packageId, CancellationToken ct)
    {
        if (packageId is int pid)
            return await db.SpecialOffers.Where(o => o.PackageId == pid).Select(o => o.Id).ToListAsync(ct);
        if (offerId is int oid)
            return [oid];
        return [];
    }

    private static async Task<bool> HasOpenCouponAsync(
        AppDbContext db, HashSet<int> treatment, HashSet<int> control,
        int? offerId, int? packageId, DateTime now, CancellationToken ct)
    {
        var ids = treatment.Concat(control).ToList();
        if (ids.Count == 0) return false;
        return await db.SpecialOfferCoupons.AnyAsync(k =>
            ids.Contains(k.MemberId)
            && k.Status == "Issued"
            && (k.ExpiresAt == null || k.ExpiresAt > now)
            && (packageId != null ? k.SpecialOfferPackageId == packageId : k.SpecialOfferId == offerId), ct);
    }

    private static async Task UpsertGroupAsync(AppDbContext db, int campaignId, GroupStats stats, DateTime now, CancellationToken ct)
    {
        var row = await db.CampaignGroupMeasures
            .FirstOrDefaultAsync(g => g.CampaignId == campaignId && g.Group == stats.Group, ct);
        if (row is null)
        {
            row = new CampaignGroupMeasure { CampaignId = campaignId, Group = stats.Group };
            db.CampaignGroupMeasures.Add(row);
        }

        row.AssignedCount = stats.Assigned;
        row.DeliveredCount = stats.Delivered;
        row.QualifyingPurchases = stats.Purchases.Qualifying;
        row.MembersQualified = stats.Purchases.MembersQualified;
        row.UsedPurchases = stats.Purchases.Used;
        row.ExpiredPurchases = stats.Purchases.Expired;
        row.OpenPurchases = stats.Purchases.Open;
        row.LostToOtherPurchases = stats.Purchases.Lost;
        row.VoidedPurchases = stats.Purchases.Voided;
        row.MembersUsed = stats.Purchases.MembersUsed;
        row.CashCollected = stats.CashCollected;
        row.ProductCost = stats.ProductCost;
        row.UnknownCostCount = stats.UnknownCostCount;
        row.OfferCardViewers = stats.Viewers;
        row.Visits = stats.Visits;
        row.Spend = stats.Spend;
        row.Litres = stats.Litres;
        row.BeforeVisits = stats.BeforeVisits;
        row.BeforeSpend = stats.BeforeSpend;
        row.BeforeLitres = stats.BeforeLitres;
        row.BeforeDays = stats.BeforeDays;
        row.ComputedAt = now;
    }

    private static async Task AddSnapshotIfNewDayAsync(
        AppDbContext db, CampaignResult result, int treatmentOutcome, int controlOutcome, DateTime now, CancellationToken ct)
    {
        var dayStart = new DateTime(now.Year, now.Month, now.Day, 0, 0, 0, DateTimeKind.Utc);
        var exists = await db.CampaignResultSnapshots.AnyAsync(
            s => s.CampaignId == result.CampaignId && s.ComputedAt >= dayStart && s.ComputedAt < dayStart.AddDays(1), ct);
        if (exists) return;

        db.CampaignResultSnapshots.Add(new CampaignResultSnapshot
        {
            CampaignId = result.CampaignId,
            ComputedAt = now,
            MeasurementVersion = CampaignMeasurement.Version,
            Status = result.Status ?? CampaignMeasurement.StatusRunning,
            EvidenceLabel = result.EvidenceLabel,
            OutcomeKind = result.OutcomeKind,
            SentCount = result.SentCount,
            ControlCount = result.ControlCount,
            TreatmentOutcome = treatmentOutcome,
            ControlOutcome = controlOutcome,
            RateDifferenceLow = result.RateDifferenceLow,
            RateDifferenceHigh = result.RateDifferenceHigh,
            SpendDifferenceLow = result.SpendDifferenceLow,
            SpendDifferenceHigh = result.SpendDifferenceHigh,
            NetValueEstimate = result.NetValueEstimate,
            WindowStart = result.WindowStart,
            WindowEnd = result.WindowEnd,
            IncrementalRevenue = result.IncrementalRevenue,
            NetValue = result.NetValue
        });
    }

    private static async Task LinkUnambiguousCouponsAsync(
        AppDbContext db, int campaignId, int? offerId, int? packageId,
        DateTime windowStart, DateTime windowEnd,
        HashSet<int> treatment, HashSet<int> control, DateTime now, CancellationToken ct)
    {
        var audience = treatment.Concat(control).ToList();
        if (audience.Count == 0) return;

        var coupons = await db.SpecialOfferCoupons.AsNoTracking()
            .Where(k => audience.Contains(k.MemberId)
                     && k.IssuedAt >= windowStart
                     && k.IssuedAt <= windowEnd
                     && (packageId != null ? k.SpecialOfferPackageId == packageId : k.SpecialOfferId == offerId))
            .Select(k => new { k.Id, k.MemberId, k.IssuedAt })
            .ToListAsync(ct);
        if (coupons.Count == 0) return;

        var siblingIds = await db.Campaigns.AsNoTracking()
            .Where(c => c.Id != campaignId && c.SentAt != null
                     && (packageId != null ? c.SpecialOfferPackageId == packageId : c.SpecialOfferId == offerId))
            .Select(c => c.Id)
            .ToListAsync(ct);

        var siblings = new List<SiblingWindow>();
        foreach (var siblingId in siblingIds)
        {
            var window = await db.CampaignResults.AsNoTracking()
                .Where(r => r.CampaignId == siblingId)
                .Select(r => new { r.WindowStart, r.WindowEnd })
                .FirstOrDefaultAsync(ct);
            if (window?.WindowStart is null || window.WindowEnd is null)
                return; // cannot prove the coupon matches only this campaign
            var (sibTreatment, sibControl) = await LoadGroupsAsync(db, siblingId, ct);
            sibTreatment.UnionWith(sibControl);
            siblings.Add(new SiblingWindow(sibTreatment, window.WindowStart.Value, window.WindowEnd.Value));
        }

        var couponIds = coupons.Select(c => c.Id).ToList();
        var already = await db.CampaignCouponLinks.AsNoTracking()
            .Where(l => couponIds.Contains(l.SpecialOfferCouponId))
            .Select(l => l.SpecialOfferCouponId)
            .ToListAsync(ct);
        var linked = already.ToHashSet();

        foreach (var coupon in coupons)
        {
            if (linked.Contains(coupon.Id)) continue;
            var matches = 1;
            foreach (var sibling in siblings)
            {
                if (sibling.Members.Contains(coupon.MemberId)
                    && coupon.IssuedAt >= sibling.Start
                    && coupon.IssuedAt <= sibling.End)
                    matches++;
            }

            if (matches != 1) continue;
            db.CampaignCouponLinks.Add(new CampaignCouponLink
            {
                CampaignId = campaignId,
                SpecialOfferCouponId = coupon.Id,
                LinkedAt = now
            });
            linked.Add(coupon.Id);
        }
    }

    private sealed record CampaignSlice(int Id, int? PointsRuleId, int? SpecialOfferId, int? SpecialOfferPackageId);

    private sealed record CouponRow(
        int Id, string CycleKey, int MemberId, string Status, string? CancelReason, DateTime? ExpiresAt,
        decimal Cash, decimal? UnitCost);

    private sealed record SiblingWindow(HashSet<int> Members, DateTime Start, DateTime End);

    private sealed record PurchaseStats(
        int Qualifying, int MembersQualified, int Used, int Expired, int Open, int Lost, int Voided,
        int MembersUsed, decimal Cash, decimal Cost, int Unknown)
    {
        public static PurchaseStats Empty { get; } = new(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
    }

    private sealed record SpendWindow(int Visits, decimal Spend, decimal Litres, List<decimal> MemberSpends)
    {
        public static SpendWindow Empty { get; } = new(0, 0, 0, []);
    }

    private sealed record GroupStats(
        string Group, int Assigned, int Delivered, PurchaseStats Purchases, int Viewers,
        int Visits, decimal Spend, decimal Litres,
        int BeforeVisits, decimal BeforeSpend, decimal BeforeLitres, int BeforeDays,
        CampaignMeasurement.MemberSpend SpendStats)
    {
        public decimal CashCollected => Purchases.Cash;
        public decimal ProductCost => Purchases.Cost;
        public int UnknownCostCount => Purchases.Unknown;
        public int MembersUsed => Purchases.MembersUsed;
        public int MembersQualified => Purchases.MembersQualified;
    }
}
