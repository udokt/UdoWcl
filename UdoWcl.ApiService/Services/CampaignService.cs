using Hangfire;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Jobs;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Services;

public interface ICampaignService
{
    Task<CampaignPreviewResponse> PreviewAudienceAsync(int companyId, CampaignPreviewRequest request);
    Task<CampaignDto> CreateAndSendAsync(int companyId, CreateCampaignRequest request, string createdByUserId);
    Task<CampaignDto> UpdateAsync(int companyId, int campaignId, UpdateCampaignRequest request);
    Task<CampaignDto> SendExistingAsync(int companyId, int campaignId);
    Task<CampaignDto> CancelAsync(int companyId, int campaignId);
    Task<CampaignDto?> GetCampaignAsync(int companyId, int campaignId);
    Task<int> DispatchDueScheduledAsync();
    Task<int> RecoverOrphanedQueuedAsync();
    Task<IEnumerable<CampaignDto>> GetCampaignsAsync(int companyId);
    Task<IEnumerable<CampaignRecipientDto>> GetCampaignRecipientsAsync(int companyId, int campaignId);
    Task<IEnumerable<MemberCampaignDto>> GetMemberCampaignsAsync(int companyId, int memberId);
    Task<IEnumerable<CampaignResultDto>> GetCampaignResultsAsync(int companyId);
    Task<CampaignResultDto?> GetCampaignResultAsync(int companyId, int campaignId);
    Task<CampaignProgressDto?> GetCampaignProgressAsync(int companyId, int campaignId);
    Task<IEnumerable<CampaignStoreAudienceDto>> GetStoreAudienceAsync(int companyId);
}

public class CampaignService(
    AppDbContext db,
    ISmsSender smsSender,
    IEmailSender emailSender,
    IBackgroundJobClient backgroundJobs,
    IIdempotencyService idempotency,
    ILogger<CampaignService> logger) : ICampaignService
{
    public async Task<CampaignPreviewResponse> PreviewAudienceAsync(
        int companyId,
        CampaignPreviewRequest request)
    {
        var kind = NormalizeKind(request.Kind);
        ValidateChannel(request.Channel);
        string? targetWarning = null;
        if (IsOffer(kind))
        {
            ValidateControlPercent(request.ControlPercent);
            var target = await ValidatePromotedTargetAsync(companyId, request.PointsRuleId, request.SpecialOfferId, request.SpecialOfferPackageId);
            await ValidateNoOverlappingTargetAsync(companyId, target.PointsRuleId, target.SpecialOfferId, target.SpecialOfferPackageId);
            targetWarning = target.Warning;
        }

        var query = ApplyChannelConsent(BuildMemberQuery(companyId, request.Filters), request.Channel);

        var totalCount = await db.Members.Where(m => m.CompanyId == companyId && m.IsActive).CountAsync();
        var matchingCount = await query.CountAsync();
        if (matchingCount == 0)
            throw new InvalidOperationException("No members match the specified criteria");

        var plan = IsOffer(kind)
            ? PlanHoldout(matchingCount, request.ControlPercent)
            : PlanAnnouncement(matchingCount);
        var warning = plan.Warning;
        if (!string.IsNullOrWhiteSpace(targetWarning))
            warning = string.IsNullOrWhiteSpace(warning) ? targetWarning : $"{warning} {targetWarning}";
        var rfmCode = NormalizeRfmSegment(request.Filters?.RfmSegment);
        if (rfmCode is not null)
        {
            var unconstrainedCount = await ApplyChannelConsent(
                    BuildMemberQuery(companyId, request.Filters, applyRfm: false),
                    request.Channel)
                .CountAsync();
            if (unconstrainedCount == matchingCount)
            {
                var segmentWarning =
                    $"The selected segment '{rfmCode}' added no extra constraint — every matching member already satisfied it.";
                warning = string.IsNullOrWhiteSpace(warning)
                    ? segmentWarning
                    : $"{warning} {segmentWarning}";
            }
        }

        var summary = BuildPreviewSummary(request.Filters, request.Channel, matchingCount, plan, kind);

        return new CampaignPreviewResponse(
            totalCount,
            matchingCount,
            summary,
            plan.MatchingCount,
            plan.HoldoutCount,
            plan.ContactCount,
            plan.HoldoutForced,
            warning);
    }

    public async Task<CampaignDto> CreateAndSendAsync(
        int companyId,
        CreateCampaignRequest request,
        string createdByUserId)
    {
        // Idempotency replay: a manual retry or double-submit of an uncertain send must not
        // create a second campaign (announcements have no offer-overlap guard to catch it).
        // If a previous request with the same key already created a campaign, replay its result.
        var hasIdempotencyKey = !string.IsNullOrWhiteSpace(request.IdempotencyKey);
        if (hasIdempotencyKey)
        {
            var replay = await idempotency.GetAsync("Campaign", request.IdempotencyKey!);
            if (replay is not null)
            {
                if (!replay.BelongsTo(companyId))
                    throw new InvalidOperationException("ConcurrentDuplicateKey");
                var replayed = JsonSerializer.Deserialize<CampaignDto>(replay.ResponsePayload ?? string.Empty);
                if (replayed is not null)
                    return replayed;
            }
        }

        var prepared = await PrepareCampaignFieldsAsync(
            companyId,
            request.Name,
            request.Channel,
            request.Content,
            request.Subject,
            request.Kind,
            request.PointsRuleId,
            request.ControlPercent,
            request.SpecialOfferId,
            request.SpecialOfferPackageId);

        var scheduledAt = request.SaveAsDraft ? null : NormalizeScheduledAt(request.ScheduledAt, requireFuture: true);
        var status = request.SaveAsDraft
            ? "Draft"
            : scheduledAt.HasValue ? "Scheduled" : "Sending";

        if (IsOffer(prepared.Kind))
            await ValidateNoOverlappingTargetAsync(companyId, prepared.PointsRuleId, prepared.SpecialOfferId, prepared.SpecialOfferPackageId);

        if (status is "Sending" or "Scheduled")
            await EnsureAudienceReadyAsync(companyId, prepared.Channel, prepared.Kind, prepared.ControlPercent, request.Filters);

        var campaign = new Campaign
        {
            CompanyId = companyId,
            Name = prepared.Name,
            Channel = prepared.Channel,
            Kind = prepared.Kind,
            Subject = prepared.Subject,
            Content = prepared.Content,
            Status = status,
            ScheduledAt = scheduledAt,
            PointsRuleId = prepared.PointsRuleId,
            SpecialOfferId = prepared.SpecialOfferId,
            SpecialOfferPackageId = prepared.SpecialOfferPackageId,
            ControlPercent = prepared.ControlPercent,
            CreatedAt = DateTime.UtcNow,
            CreatedByUserId = createdByUserId
        };

        db.Campaigns.Add(campaign);
        await db.SaveChangesAsync();
        await ReplaceFiltersAsync(campaign.Id, request.Filters);

        var result = status is "Draft" or "Scheduled"
            ? await ToDtoAsync(campaign, recipientCount: 0, includeFilters: true)
            : await DispatchNowAsync(campaign, request.Filters);

        // Record the idempotency key in the same key table used by redemptions/receipts so a
        // retried request replays this campaign instead of creating another. Handle the unique
        // (Scope, Key) race by replaying the concurrently-created campaign's stored result.
        if (hasIdempotencyKey)
        {
            idempotency.AddToContext(new IdempotencyKey
            {
                Scope = "Campaign",
                Key = request.IdempotencyKey!,
                CompanyId = companyId,
                ResponseStatusCode = 200,
                ResponsePayload = JsonSerializer.Serialize(result)
            });

            try
            {
                await db.SaveChangesAsync();
            }
            catch (DbUpdateException ex)
            {
                var msg = ex.InnerException?.Message ?? ex.Message;
                if (msg.Contains("duplicate key") || msg.Contains("23505"))
                {
                    var winner = await idempotency.GetAsync("Campaign", request.IdempotencyKey!);
                    var replayed = winner is null || !winner.BelongsTo(companyId)
                        ? null
                        : JsonSerializer.Deserialize<CampaignDto>(winner.ResponsePayload ?? string.Empty);
                    if (replayed is not null)
                        return replayed;
                }
                throw;
            }
        }

        return result;
    }

    public async Task<CampaignDto> UpdateAsync(int companyId, int campaignId, UpdateCampaignRequest request)
    {
        var campaign = await GetOwnedCampaignAsync(companyId, campaignId);
        if (campaign.Status is not ("Draft" or "Scheduled"))
            throw new InvalidOperationException($"Campaign #{campaign.Id} cannot be edited while {campaign.Status}");

        var prepared = await PrepareCampaignFieldsAsync(
            companyId,
            request.Name,
            request.Channel,
            request.Content,
            request.Subject,
            request.Kind,
            request.PointsRuleId,
            request.ControlPercent,
            request.SpecialOfferId,
            request.SpecialOfferPackageId);

        if (IsOffer(prepared.Kind))
            await ValidateNoOverlappingTargetAsync(companyId, prepared.PointsRuleId, prepared.SpecialOfferId, prepared.SpecialOfferPackageId, campaign.Id);

        var scheduledAt = NormalizeScheduledAt(request.ScheduledAt, requireFuture: true);
        if (scheduledAt.HasValue)
            await EnsureAudienceReadyAsync(companyId, prepared.Channel, prepared.Kind, prepared.ControlPercent, request.Filters);

        campaign.Name = prepared.Name;
        campaign.Channel = prepared.Channel;
        campaign.Kind = prepared.Kind;
        campaign.Subject = prepared.Subject;
        campaign.Content = prepared.Content;
        campaign.PointsRuleId = prepared.PointsRuleId;
        campaign.SpecialOfferId = prepared.SpecialOfferId;
        campaign.SpecialOfferPackageId = prepared.SpecialOfferPackageId;
        campaign.ControlPercent = prepared.ControlPercent;
        campaign.ScheduledAt = scheduledAt;
        campaign.Status = scheduledAt.HasValue ? "Scheduled" : "Draft";
        campaign.UpdatedAt = DateTime.UtcNow;

        await ReplaceFiltersAsync(campaign.Id, request.Filters);
        await db.SaveChangesAsync();
        return await ToDtoAsync(campaign, recipientCount: 0, includeFilters: true);
    }

    public async Task<CampaignDto> SendExistingAsync(int companyId, int campaignId)
    {
        var campaign = await GetOwnedCampaignAsync(companyId, campaignId);
        if (campaign.Status is not ("Draft" or "Scheduled"))
            throw new InvalidOperationException($"Campaign #{campaign.Id} cannot be sent while {campaign.Status}");

        if (IsOffer(campaign.Kind) && (campaign.PointsRuleId.HasValue || campaign.SpecialOfferId.HasValue || campaign.SpecialOfferPackageId.HasValue))
            await ValidateNoOverlappingTargetAsync(companyId, campaign.PointsRuleId, campaign.SpecialOfferId, campaign.SpecialOfferPackageId, campaign.Id);

        var filters = await LoadFiltersAsync(campaign.Id);
        return await DispatchNowAsync(campaign, filters);
    }

    public async Task<CampaignDto> CancelAsync(int companyId, int campaignId)
    {
        var campaign = await GetOwnedCampaignAsync(companyId, campaignId);
        if (campaign.Status is not ("Draft" or "Scheduled" or "Queued" or "Sending"))
            throw new InvalidOperationException($"Campaign #{campaign.Id} cannot be cancelled while {campaign.Status}");

        var previous = campaign.Status;
        campaign.Status = "Cancelled";
        campaign.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        logger.LogInformation("Campaign {CampaignId} cancelled from {Previous}", campaign.Id, previous);
        return await ToDtoAsync(campaign, includeFilters: true);
    }

    public async Task<CampaignDto?> GetCampaignAsync(int companyId, int campaignId)
    {
        var campaign = await db.Campaigns
            .FirstOrDefaultAsync(c => c.Id == campaignId && c.CompanyId == companyId);
        if (campaign is null)
            return null;

        return await ToDtoAsync(campaign, includeFilters: true);
    }

    public async Task<int> DispatchDueScheduledAsync()
    {
        var now = DateTime.UtcNow;
        var dueIds = await db.Campaigns
            .Where(c => c.Status == "Scheduled" && c.ScheduledAt != null && c.ScheduledAt <= now)
            .Select(c => c.Id)
            .ToListAsync();

        var dispatched = 0;
        foreach (var id in dueIds)
        {
            var campaign = await db.Campaigns.FirstOrDefaultAsync(c => c.Id == id);
            if (campaign is null || campaign.Status != "Scheduled")
                continue;

            try
            {
                var filters = await LoadFiltersAsync(campaign.Id);
                await DispatchNowAsync(campaign, filters);
                dispatched++;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to dispatch scheduled campaign {CampaignId}", id);
                campaign.Status = "Failed";
                campaign.UpdatedAt = DateTime.UtcNow;
                await db.SaveChangesAsync();
            }
        }

        return dispatched;
    }

    // Grace window before a Queued campaign is treated as orphaned. A normally-enqueued
    // Hangfire job starts within seconds, so anything still Queued after this window means
    // the enqueue never happened (crash between SaveChanges and Enqueue, or Enqueue failed).
    private static readonly TimeSpan OrphanedQueuedGrace = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Recovers campaigns stuck in <c>Queued</c> because the process stopped (or the enqueue
    /// failed) between persisting <c>Queued</c> and enqueueing the background job. Re-invoking
    /// <see cref="DispatchNowAsync"/> re-stamps the campaign and re-enqueues the correct job;
    /// this is resume-safe because the SMS/email jobs skip recipients that already have a
    /// <c>NotificationLog</c>, so no member is contacted twice.
    /// </summary>
    public async Task<int> RecoverOrphanedQueuedAsync()
    {
        var cutoff = DateTime.UtcNow - OrphanedQueuedGrace;
        var orphanedIds = await db.Campaigns
            .Where(c => c.Status == "Queued" && c.UpdatedAt <= cutoff)
            .Select(c => c.Id)
            .ToListAsync();

        var recovered = 0;
        foreach (var id in orphanedIds)
        {
            var campaign = await db.Campaigns.FirstOrDefaultAsync(c => c.Id == id);
            if (campaign is null || campaign.Status != "Queued")
                continue;

            try
            {
                var filters = await LoadFiltersAsync(campaign.Id);
                await DispatchNowAsync(campaign, filters);
                recovered++;
                logger.LogWarning(
                    "Recovered orphaned Queued campaign {CampaignId} \u2014 re-enqueued background job",
                    campaign.Id);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to recover orphaned Queued campaign {CampaignId}", id);
                campaign.Status = "Failed";
                campaign.UpdatedAt = DateTime.UtcNow;
                await db.SaveChangesAsync();
            }
        }

        return recovered;
    }

    public async Task<IEnumerable<CampaignDto>> GetCampaignsAsync(int companyId)
    {
        return await db.Campaigns
            .Where(c => c.CompanyId == companyId)
            .OrderByDescending(c => c.CreatedAt)
            .Select(c => new CampaignDto(
                c.Id,
                c.CompanyId,
                c.Name,
                c.Channel,
                c.Subject,
                c.Content,
                c.Status,
                c.ScheduledAt,
                c.SentAt,
                c.NotificationLogs.Count(n => n.Status != "ControlHoldout"),
                c.CreatedAt,
                c.PointsRuleId,
                c.ControlPercent,
                c.AcceptedCount,
                c.RejectedCount,
                c.SendFailedCount,
                c.Kind,
                c.NotificationLogs.Count(n => n.DeliveryStatus == "Delivered"),
                c.NotificationLogs.Count(n => n.DeliveryStatus == "Failed"),
                null,
                c.SpecialOfferId,
                c.SpecialOfferPackageId
            ))
            .ToListAsync();
    }

    public async Task<IEnumerable<CampaignResultDto>> GetCampaignResultsAsync(int companyId)
    {
        var rows = await db.CampaignResults
            .Where(r => r.Campaign.CompanyId == companyId)
            .OrderByDescending(r => r.Campaign.SentAt)
            .Select(r => new ResultRow(
                r.CampaignId,
                r.Campaign.Name,
                r.Campaign.Channel,
                r.Campaign.SentAt,
                r.ComputedAt,
                r.WindowStart,
                r.WindowEnd,
                r.SentCount,
                r.ControlCount,
                r.TreatmentConverted,
                r.ControlConverted,
                r.TreatmentRate,
                r.ControlRate,
                r.IncrementalConversions,
                r.IncrementalRevenue,
                r.PointsCost,
                r.PointsCostEuro,
                r.NetValue,
                r.IsSignificant,
                r.MeasurementVersion,
                r.Status,
                r.EvidenceLabel,
                r.OutcomeKind,
                r.RateDifferenceLow,
                r.RateDifferenceHigh,
                r.SpendDifferenceLow,
                r.SpendDifferenceHigh,
                r.NetValueEstimate,
                r.FinalizedAt,
                r.Campaign.PointsRuleId,
                r.Campaign.SpecialOfferId,
                r.Campaign.SpecialOfferPackageId,
                r.Campaign.PointsRule != null ? r.Campaign.PointsRule.ValidTo : null,
                r.Campaign.SpecialOffer != null ? r.Campaign.SpecialOffer.ValidTo : null,
                r.Campaign.SpecialOfferPackage != null ? r.Campaign.SpecialOfferPackage.ValidTo : null))
            .ToListAsync();

        return await AttachGroupsAsync(rows);
    }

    public async Task<CampaignResultDto?> GetCampaignResultAsync(int companyId, int campaignId)
    {
        var rows = await db.CampaignResults
            .Where(r => r.CampaignId == campaignId && r.Campaign.CompanyId == companyId)
            .Select(r => new ResultRow(
                r.CampaignId,
                r.Campaign.Name,
                r.Campaign.Channel,
                r.Campaign.SentAt,
                r.ComputedAt,
                r.WindowStart,
                r.WindowEnd,
                r.SentCount,
                r.ControlCount,
                r.TreatmentConverted,
                r.ControlConverted,
                r.TreatmentRate,
                r.ControlRate,
                r.IncrementalConversions,
                r.IncrementalRevenue,
                r.PointsCost,
                r.PointsCostEuro,
                r.NetValue,
                r.IsSignificant,
                r.MeasurementVersion,
                r.Status,
                r.EvidenceLabel,
                r.OutcomeKind,
                r.RateDifferenceLow,
                r.RateDifferenceHigh,
                r.SpendDifferenceLow,
                r.SpendDifferenceHigh,
                r.NetValueEstimate,
                r.FinalizedAt,
                r.Campaign.PointsRuleId,
                r.Campaign.SpecialOfferId,
                r.Campaign.SpecialOfferPackageId,
                r.Campaign.PointsRule != null ? r.Campaign.PointsRule.ValidTo : null,
                r.Campaign.SpecialOffer != null ? r.Campaign.SpecialOffer.ValidTo : null,
                r.Campaign.SpecialOfferPackage != null ? r.Campaign.SpecialOfferPackage.ValidTo : null))
            .ToListAsync();

        return (await AttachGroupsAsync(rows)).FirstOrDefault();
    }

    private async Task<List<CampaignResultDto>> AttachGroupsAsync(List<ResultRow> rows)
    {
        if (rows.Count == 0) return [];
        var ids = rows.Select(r => r.CampaignId).ToList();
        var groups = await db.CampaignGroupMeasures
            .Where(g => ids.Contains(g.CampaignId))
            .ToListAsync();

        return rows.Select(r =>
        {
            var currentEnd = r.PackageValidTo ?? r.OfferValidTo ?? r.RuleValidTo;
            var changed = r.FinalizedAt is not null && !SameInstant(currentEnd, r.WindowEnd);
            var note = r.SpecialOfferId is not null || r.SpecialOfferPackageId is not null
                ? CampaignMeasurement.NoteMessageNotOffer
                : null;
            var groupDtos = groups
                .Where(g => g.CampaignId == r.CampaignId)
                .OrderBy(g => g.Group)
                .Select(g => new CampaignGroupMeasureDto(
                    g.Group,
                    g.AssignedCount,
                    g.DeliveredCount,
                    g.QualifyingPurchases,
                    g.MembersQualified,
                    g.UsedPurchases,
                    g.ExpiredPurchases,
                    g.OpenPurchases,
                    g.LostToOtherPurchases,
                    g.VoidedPurchases,
                    g.MembersUsed,
                    g.CashCollected,
                    g.ProductCost,
                    g.UnknownCostCount,
                    SpecialOfferReportService.NetOfferCost(g.ProductCost, g.CashCollected, g.UnknownCostCount),
                    SpecialOfferReportService.TakeUpPercent(g.UsedPurchases, g.ExpiredPurchases),
                    g.OfferCardViewers,
                    g.Visits,
                    g.Spend,
                    g.Litres,
                    g.BeforeVisits,
                    g.BeforeSpend,
                    g.BeforeLitres,
                    g.BeforeDays))
                .ToList();

            return new CampaignResultDto(
                r.CampaignId, r.Name, r.Channel, r.SentAt, r.ComputedAt, r.WindowStart, r.WindowEnd,
                r.SentCount, r.ControlCount, r.TreatmentConverted, r.ControlConverted,
                r.TreatmentRate, r.ControlRate, r.IncrementalConversions, r.IncrementalRevenue,
                r.PointsCost, r.PointsCostEuro, r.NetValue, r.IsSignificant,
                r.MeasurementVersion, r.Status, r.EvidenceLabel, r.OutcomeKind,
                r.RateDifferenceLow, r.RateDifferenceHigh, r.SpendDifferenceLow, r.SpendDifferenceHigh,
                r.NetValueEstimate, r.FinalizedAt, changed, note,
                r.PointsRuleId, r.SpecialOfferId, r.SpecialOfferPackageId,
                r.MeasurementVersion is null ? null : groupDtos);
        }).ToList();
    }

    private static bool SameInstant(DateTime? left, DateTime? right) =>
        left is null ? right is null : right is not null && left.Value.Ticks == right.Value.Ticks;

    private sealed record ResultRow(
        int CampaignId, string Name, string Channel, DateTime? SentAt, DateTime ComputedAt,
        DateTime? WindowStart, DateTime? WindowEnd,
        int SentCount, int ControlCount, int TreatmentConverted, int ControlConverted,
        double TreatmentRate, double ControlRate, double IncrementalConversions,
        decimal IncrementalRevenue, int PointsCost, decimal PointsCostEuro, decimal NetValue, bool IsSignificant,
        int? MeasurementVersion, string? Status, string? EvidenceLabel, string? OutcomeKind,
        double? RateDifferenceLow, double? RateDifferenceHigh,
        decimal? SpendDifferenceLow, decimal? SpendDifferenceHigh, decimal? NetValueEstimate, DateTime? FinalizedAt,
        int? PointsRuleId, int? SpecialOfferId, int? SpecialOfferPackageId,
        DateTime? RuleValidTo, DateTime? OfferValidTo, DateTime? PackageValidTo);

    private static void ClearPreflightState(Campaign campaign)
    {
        campaign.PreflightFailed = false;
        campaign.PreflightReason = null;
        campaign.PreflightMessage = null;
    }

    /// <summary>
    /// Read-only hint for the store picker: distinct active members who ever scanned a receipt
    /// at each store. Not consent-filtered — the audience preview gives the sendable count.
    /// </summary>
    public async Task<IEnumerable<CampaignStoreAudienceDto>> GetStoreAudienceAsync(int companyId)
    {
        return await db.Receipts
            .AsNoTracking()
            .Where(r => r.Member.CompanyId == companyId && r.Member.IsActive && !r.Member.IsPendingDeletion)
            .Select(r => new { r.StoreId, r.MemberId })
            .Distinct()
            .GroupBy(x => x.StoreId)
            .Select(g => new CampaignStoreAudienceDto(g.Key, g.Count()))
            .ToListAsync();
    }

    public async Task<CampaignProgressDto?> GetCampaignProgressAsync(int companyId, int campaignId)
    {
        var campaign = await db.Campaigns
            .Where(c => c.Id == campaignId && c.CompanyId == companyId)
            .Select(c => new
            {
                c.Id,
                c.Status,
                c.AcceptedCount,
                c.RejectedCount,
                c.SendFailedCount,
                c.PlannedRecipientCount,
                c.PreflightFailed,
                c.PreflightReason,
                c.PreflightMessage
            })
            .FirstOrDefaultAsync();

        if (campaign is null)
            return null;

        var loggedRecipients = await db.NotificationLogs
            .CountAsync(n => n.CampaignId == campaignId && n.Status != "ControlHoldout");

        // Prefer the planned count stamped at enqueue time so the denominator is stable
        // before the job writes its first NotificationLog rows; fall back to logged rows
        // for legacy campaigns sent before PlannedRecipientCount existed.
        var totalRecipients = Math.Max(campaign.PlannedRecipientCount, loggedRecipients);

        var sent = campaign.AcceptedCount;
        var failed = campaign.RejectedCount + campaign.SendFailedCount;
        var isComplete =
            campaign.Status.Equals("Sent", StringComparison.OrdinalIgnoreCase) ||
            campaign.Status.Equals("Failed", StringComparison.OrdinalIgnoreCase) ||
            campaign.Status.Equals("Cancelled", StringComparison.OrdinalIgnoreCase);

        CampaignPreflightDto? preflight = campaign.PreflightFailed
            ? new CampaignPreflightDto(
                false,
                campaign.PreflightReason ?? "ProviderError",
                Message: campaign.PreflightMessage)
            : null;

        return new CampaignProgressDto(
            campaign.Id,
            campaign.Status,
            totalRecipients,
            sent,
            failed,
            sent + failed,
            isComplete,
            preflight);
    }

    public async Task<IEnumerable<CampaignRecipientDto>> GetCampaignRecipientsAsync(int companyId, int campaignId)
    {
        // Verify campaign belongs to company
        var campaign = await db.Campaigns
            .Where(c => c.Id == campaignId && c.CompanyId == companyId)
            .FirstOrDefaultAsync();

        if (campaign == null)
            throw new InvalidOperationException("Campaign not found or does not belong to this company");

        return await db.NotificationLogs
            .Include(n => n.Member)
            .Where(n => n.CampaignId == campaignId)
            .OrderByDescending(n => n.CreatedAt)
            .Select(n => new CampaignRecipientDto(
                n.Id,
                n.MemberId,
                n.Member.MobileNumber,
                n.Member.FirstName,
                n.Member.LastName,
                n.Recipient,
                n.Status,
                n.ErrorMessage,
                n.ProviderMessageId,
                n.SentAt,
                n.CreatedAt,
                n.DeliveryStatus,
                n.DeliveredAt
            ))
            .ToListAsync();
    }

    public async Task<IEnumerable<MemberCampaignDto>> GetMemberCampaignsAsync(int companyId, int memberId)
    {
        // Verify member belongs to company
        var member = await db.Members
            .Where(m => m.Id == memberId && m.CompanyId == companyId)
            .FirstOrDefaultAsync();

        if (member == null)
            throw new InvalidOperationException("Member not found or does not belong to this company");

        return await db.NotificationLogs
            .Include(n => n.Campaign)
            .Where(n => n.MemberId == memberId && n.CampaignId != null)
            .OrderByDescending(n => n.SentAt ?? n.CreatedAt)
            .Select(n => new MemberCampaignDto(
                n.Campaign!.Id,
                n.Campaign.Name,
                n.Campaign.Channel,
                n.Campaign.Subject,
                n.Status,
                n.SentAt,
                n.CreatedAt
            ))
            .ToListAsync();
    }

    private async Task<List<int>> GetTargetMemberIdsAsync(
        int companyId,
        string channel,
        CampaignFilterDto? filters)
    {
        return await ApplyChannelConsent(BuildMemberQuery(companyId, filters), channel)
            .OrderBy(m => m.Id)
            .Select(m => m.Id)
            .ToListAsync();
    }

    private static IQueryable<Member> ApplyChannelConsent(IQueryable<Member> query, string channel)
    {
        if (channel.Equals("Sms", StringComparison.OrdinalIgnoreCase))
            return query.Where(m => m.ConsentSms);
        if (channel.Equals("Email", StringComparison.OrdinalIgnoreCase))
            return query.Where(m => m.ConsentEmail && !string.IsNullOrEmpty(m.Email));
        return query;
    }

    private IQueryable<Member> BuildMemberQuery(int companyId, CampaignFilterDto? filters, bool applyRfm = true)
    {
        // No Includes: every filter below translates to SQL. Loading Receipts + Transactions
        // for the whole audience produced a cartesian join; navigations are loaded only for
        // the members whose snapshot is captured (control holdout / send jobs).
        var query = db.Members
            .Where(m => m.CompanyId == companyId && m.IsActive && !m.IsPendingDeletion);

        if (filters == null)
            return query;

        NormalizeAudienceFilters(filters);

        // Store-Based Filters — a member belongs to a store if they registered
        // there or have a receipt there. Operators see store membership via RegStoreId.
        if (filters.StoreIds?.Any() == true)
        {
            query = query.Where(m =>
                (m.RegStoreId.HasValue && filters.StoreIds.Contains(m.RegStoreId.Value)) ||
                m.Receipts.Any(r => filters.StoreIds.Contains(r.StoreId)));
        }

        if (filters.ExcludeStoreIds?.Any() == true)
        {
            query = query.Where(m =>
                !(m.RegStoreId.HasValue && filters.ExcludeStoreIds.Contains(m.RegStoreId.Value)) &&
                !m.Receipts.Any(r => filters.ExcludeStoreIds.Contains(r.StoreId)));
        }

        if (filters.MinStoreVisits.HasValue)
        {
            query = query.Where(m => m.Receipts
                .Select(r => r.StoreId)
                .Distinct()
                .Count() >= filters.MinStoreVisits.Value);
        }

        query = ApplyReceiptStoreFilters(query, filters);

        // Transaction/Receipt-Based Filters
        if (filters.MinReceiptCount.HasValue)
        {
            query = query.Where(m => m.Receipts.Count >= filters.MinReceiptCount.Value);
        }

        if (filters.MaxReceiptCount.HasValue)
        {
            query = query.Where(m => m.Receipts.Count <= filters.MaxReceiptCount.Value);
        }

        if (filters.RecentActivityDays.HasValue)
        {
            var cutoffDate = DateTime.UtcNow.AddDays(-filters.RecentActivityDays.Value);
            query = query.Where(m => m.Receipts.Any(r => r.ReceiptDateTime >= cutoffDate));
        }

        if (filters.DormantDays.HasValue)
        {
            var cutoffDate = DateTime.UtcNow.AddDays(-filters.DormantDays.Value);
            query = query.Where(m => !m.Receipts.Any(r => r.ReceiptDateTime >= cutoffDate));
        }

        if (filters.ReceiptDateFrom.HasValue)
        {
            var fromDate = DateTime.SpecifyKind(filters.ReceiptDateFrom.Value, DateTimeKind.Utc);
            query = query.Where(m => m.Receipts.Any(r => r.ReceiptDateTime >= fromDate));
        }

        if (filters.ReceiptDateTo.HasValue)
        {
            var toDate = DateTime.SpecifyKind(filters.ReceiptDateTo.Value, DateTimeKind.Utc);
            query = query.Where(m => m.Receipts.Any(r => r.ReceiptDateTime <= toDate));
        }

        if (filters.MinTotalSpend.HasValue)
        {
            query = query.Where(m => m.Receipts.Sum(r => (decimal)r.TotalValue) >= filters.MinTotalSpend.Value);
        }

        if (filters.MaxTotalSpend.HasValue)
        {
            query = query.Where(m => m.Receipts.Sum(r => (decimal)r.TotalValue) <= filters.MaxTotalSpend.Value);
        }

        if (filters.MinAvgTransactionValue.HasValue)
        {
            query = query.Where(m =>
                m.Receipts.Any() &&
                m.Receipts.Average(r => (decimal)r.TotalValue) >= filters.MinAvgTransactionValue.Value);
        }

        // Points/Rewards-Based Filters
        if (filters.MinPointsBalance.HasValue)
        {
            query = query.Where(m => m.TotalUsablePoints >= filters.MinPointsBalance.Value);
        }

        if (filters.MaxPointsBalance.HasValue)
        {
            query = query.Where(m => m.TotalUsablePoints <= filters.MaxPointsBalance.Value);
        }

        if (filters.MinLifetimePoints.HasValue)
        {
            query = query.Where(m => m.LifeTimePoints >= filters.MinLifetimePoints.Value);
        }

        if (filters.HasRedeemedRewards.HasValue)
        {
            if (filters.HasRedeemedRewards.Value)
                query = query.Where(m => m.Transactions.Any(t => t.TransactionKind == "PointsRedeemed"));
            else
                query = query.Where(m => !m.Transactions.Any(t => t.TransactionKind == "PointsRedeemed"));
        }

        // Registration/Account Filters
        if (filters.RegisteredInLastDays.HasValue)
        {
            var cutoffDate = DateTime.UtcNow.AddDays(-filters.RegisteredInLastDays.Value);
            query = query.Where(m => m.RegDate >= cutoffDate);
        }

        if (filters.RegisteredFrom.HasValue)
        {
            var fromDate = DateTime.SpecifyKind(filters.RegisteredFrom.Value, DateTimeKind.Utc);
            query = query.Where(m => m.RegDate >= fromDate);
        }

        if (filters.RegisteredTo.HasValue)
        {
            var toDate = DateTime.SpecifyKind(filters.RegisteredTo.Value, DateTimeKind.Utc);
            query = query.Where(m => m.RegDate <= toDate);
        }

        if (filters.RegSources?.Any() == true)
        {
            query = query.Where(m => m.RegSource != null && filters.RegSources.Contains(m.RegSource));
        }

        if (filters.RegStoreIds?.Any() == true)
        {
            query = query.Where(m => m.RegStoreId.HasValue && filters.RegStoreIds.Contains(m.RegStoreId.Value));
        }

        // Campaign-Based Filters
        if (filters.ParticipatedInCampaignIds?.Any() == true)
        {
            query = query.Where(m => m.NotificationLogs.Any(nl =>
                nl.CampaignId.HasValue && filters.ParticipatedInCampaignIds.Contains(nl.CampaignId.Value)));
        }

        if (filters.NotInCampaignIds?.Any() == true)
        {
            query = query.Where(m => !m.NotificationLogs.Any(nl =>
                nl.CampaignId.HasValue && filters.NotInCampaignIds.Contains(nl.CampaignId.Value)));
        }

        if (filters.ExcludeCampaignsLastDays.HasValue)
        {
            var cutoffDate = DateTime.UtcNow.AddDays(-filters.ExcludeCampaignsLastDays.Value);
            query = query.Where(m => !m.NotificationLogs.Any(nl => nl.CreatedAt >= cutoffDate));
        }

        if (applyRfm)
            query = ApplyRfmSegment(query, filters.RfmSegment);

        return query;
    }

    /// <summary>
    /// Frozen named-segment shortcuts. Thresholds are fixed and must not be retuned
    /// after data collection starts. Recency uses ReceiptDateTime, not CreatedAt.
    /// </summary>
    internal static IQueryable<Member> ApplyRfmSegment(IQueryable<Member> query, string? rfmSegment)
    {
        var code = NormalizeRfmSegment(rfmSegment);
        if (code is null)
            return query;

        var now = DateTime.UtcNow;
        var recentCutoff = now.AddDays(-RfmRecentActivityDays);
        var newCutoff = now.AddDays(-RfmNewPromisingRegistrationDays);
        var hibernatingCutoff = now.AddDays(-RfmHibernatingDays);

        return code switch
        {
            RfmVip => query.Where(m =>
                m.Receipts.Count >= RfmMinReceiptsVipAtRisk &&
                m.Receipts.Sum(r => (decimal)r.TotalValue) >= RfmVipMinSpend &&
                m.Receipts.Any(r => r.ReceiptDateTime >= recentCutoff)),
            RfmAtRisk => query.Where(m =>
                m.Receipts.Count >= RfmMinReceiptsVipAtRisk &&
                m.Receipts.Sum(r => (decimal)r.TotalValue) >= RfmAtRiskMinSpend &&
                !m.Receipts.Any(r => r.ReceiptDateTime >= recentCutoff)),
            RfmNewPromising => query.Where(m =>
                m.RegDate >= newCutoff &&
                m.Receipts.Count >= 1),
            RfmHibernating => query.Where(m =>
                m.Receipts.Any() &&
                !m.Receipts.Any(r => r.ReceiptDateTime >= hibernatingCutoff)),
            _ => query
        };
    }

    /// <summary>
    /// Receipt-store filters: members who scanned at least N receipts at any (or each) of the
    /// selected stores, optionally within a period. Registration at a store only counts when
    /// IncludeRegisteredAtStores is set. The exclude list means "has ever scanned there".
    /// </summary>
    private static IQueryable<Member> ApplyReceiptStoreFilters(IQueryable<Member> query, CampaignFilterDto filters)
    {
        var includeIds = filters.ReceiptStoreIds;
        if (includeIds is not null)
        {
            var min = filters.MinReceiptsAtStores ?? 1;
            DateTime? since = filters.ReceiptStoresLastDays.HasValue
                ? DateTime.UtcNow.AddDays(-filters.ReceiptStoresLastDays.Value)
                : null;
            var includeRegistered = filters.IncludeRegisteredAtStores == true;

            if (filters.RequireAllReceiptStores == true)
            {
                foreach (var storeId in includeIds)
                {
                    var id = storeId;
                    query = query.Where(m =>
                        (includeRegistered && m.RegStoreId == id) ||
                        m.Receipts.Count(r => r.StoreId == id && (since == null || r.ReceiptDateTime >= since)) >= min);
                }
            }
            else
            {
                query = query.Where(m =>
                    (includeRegistered && m.RegStoreId.HasValue && includeIds.Contains(m.RegStoreId.Value)) ||
                    m.Receipts.Count(r => includeIds.Contains(r.StoreId) && (since == null || r.ReceiptDateTime >= since)) >= min);
            }
        }

        var excludeIds = filters.ExcludeReceiptStoreIds;
        if (excludeIds is not null)
            query = query.Where(m => !m.Receipts.Any(r => excludeIds.Contains(r.StoreId)));

        return query;
    }

    /// <summary>
    /// FluentNumberField binds empty optional ints as 0. Treat non-positive
    /// count/day filters as unset so unused fields do not silently shrink the audience.
    /// </summary>
    internal static void NormalizeAudienceFilters(CampaignFilterDto filters)
    {
        static int? Positive(int? value) => value is > 0 ? value : null;

        filters.MinStoreVisits = Positive(filters.MinStoreVisits);
        filters.MinReceiptCount = Positive(filters.MinReceiptCount);
        filters.MaxReceiptCount = Positive(filters.MaxReceiptCount);
        filters.RecentActivityDays = Positive(filters.RecentActivityDays);
        filters.DormantDays = Positive(filters.DormantDays);
        filters.MinPointsBalance = Positive(filters.MinPointsBalance);
        filters.MaxPointsBalance = Positive(filters.MaxPointsBalance);
        filters.MinLifetimePoints = Positive(filters.MinLifetimePoints);
        filters.RegisteredInLastDays = Positive(filters.RegisteredInLastDays);
        filters.ExcludeCampaignsLastDays = Positive(filters.ExcludeCampaignsLastDays);
        filters.MinReceiptsAtStores = Positive(filters.MinReceiptsAtStores);
        filters.ReceiptStoresLastDays = Positive(filters.ReceiptStoresLastDays);
        filters.ReceiptStoreIds = filters.ReceiptStoreIds?.Distinct().ToList() is { Count: > 0 } include ? include : null;
        filters.ExcludeReceiptStoreIds = filters.ExcludeReceiptStoreIds?.Distinct().ToList() is { Count: > 0 } exclude ? exclude : null;
        if (filters.ReceiptStoreIds is not null && filters.ExcludeReceiptStoreIds is not null &&
            filters.ReceiptStoreIds.Intersect(filters.ExcludeReceiptStoreIds).Any())
            throw new ArgumentException("A store cannot be both included and excluded in the receipt store filter.");
        if (filters.MinTotalSpend is <= 0) filters.MinTotalSpend = null;
        if (filters.MaxTotalSpend is <= 0) filters.MaxTotalSpend = null;
        if (filters.MinAvgTransactionValue is <= 0) filters.MinAvgTransactionValue = null;
        if (string.IsNullOrWhiteSpace(filters.RfmSegment))
            filters.RfmSegment = null;
        else
            filters.RfmSegment = NormalizeRfmSegment(filters.RfmSegment);
    }

    /// <summary>Accepts the four frozen codes case-insensitively; rejects unknown values.</summary>
    public static string? NormalizeRfmSegment(string? rfmSegment)
    {
        if (string.IsNullOrWhiteSpace(rfmSegment))
            return null;

        if (rfmSegment.Equals(RfmVip, StringComparison.OrdinalIgnoreCase))
            return RfmVip;
        if (rfmSegment.Equals(RfmAtRisk, StringComparison.OrdinalIgnoreCase))
            return RfmAtRisk;
        if (rfmSegment.Equals(RfmNewPromising, StringComparison.OrdinalIgnoreCase))
            return RfmNewPromising;
        if (rfmSegment.Equals(RfmHibernating, StringComparison.OrdinalIgnoreCase))
            return RfmHibernating;

        throw new ArgumentException(
            "RfmSegment must be 'VIP', 'AtRisk', 'NewPromising', or 'Hibernating'");
    }

    /// <summary>Below this audience size lift is recorded but not marked significant.</summary>
    public const int MinAudienceForSignificance = 500;

    // Frozen named-segment shortcuts — not a true RFM engine. Do not retune after data collection starts.
    public const string RfmVip = "VIP";
    public const string RfmAtRisk = "AtRisk";
    public const string RfmNewPromising = "NewPromising";
    public const string RfmHibernating = "Hibernating";
    public const int RfmMinReceiptsVipAtRisk = 5;
    public const decimal RfmVipMinSpend = 500m;
    public const decimal RfmAtRiskMinSpend = 300m;
    public const int RfmRecentActivityDays = 30;
    public const int RfmNewPromisingRegistrationDays = 30;
    public const int RfmHibernatingDays = 90;

    public readonly record struct CampaignSendPlan(
        int MatchingCount,
        int HoldoutCount,
        int ContactCount,
        bool HoldoutForced,
        string? Warning);

    public static CampaignSendPlan PlanAnnouncement(int matchingCount)
    {
        if (matchingCount < 1)
            throw new InvalidOperationException("No members match the specified criteria");

        return new CampaignSendPlan(matchingCount, 0, matchingCount, false, null);
    }

    public static string NormalizeKind(string? kind)
    {
        if (string.IsNullOrWhiteSpace(kind) ||
            kind.Equals(Campaign.KindOffer, StringComparison.OrdinalIgnoreCase))
            return Campaign.KindOffer;
        if (kind.Equals(Campaign.KindAnnouncement, StringComparison.OrdinalIgnoreCase))
            return Campaign.KindAnnouncement;

        throw new ArgumentException("Kind must be 'Offer' or 'Announcement'");
    }

    private static bool IsOffer(string kind) =>
        kind.Equals(Campaign.KindOffer, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Computes treatment vs holdout counts. Always holds at least one member out when the
    /// audience has 2+ people so ControlPercent cannot silently become 100% treatment.
    /// </summary>
    public static CampaignSendPlan PlanHoldout(int matchingCount, int controlPercent)
    {
        ValidateControlPercent(controlPercent);

        if (matchingCount < 2)
            throw new InvalidOperationException(
                "Need at least 2 matching members to contact one and hold one out");

        var rounded = (int)Math.Round(matchingCount * (controlPercent / 100.0));
        var holdout = Math.Clamp(Math.Max(1, rounded), 1, matchingCount - 1);
        var forced = holdout != rounded || matchingCount < MinAudienceForSignificance;
        string? warning = null;
        if (matchingCount < MinAudienceForSignificance)
        {
            warning = holdout != rounded
                ? $"Audience is below {MinAudienceForSignificance}. A {holdout}-member holdout will still be applied, but lift will not be marked significant."
                : $"Audience is below {MinAudienceForSignificance}. Holdout will still be applied, but lift will not be marked significant.";
        }
        else if (holdout != rounded)
        {
            warning = $"Control percent rounded to a {holdout}-member holdout so at least one member is contacted and one is held out.";
        }

        if (holdout < CampaignMeasurement.MinGroupForEvidence)
        {
            var small = $"The held-out group is {holdout}, below {CampaignMeasurement.MinGroupForEvidence}, so the result will not have enough data for a clear reading.";
            warning = string.IsNullOrEmpty(warning) ? small : warning + " " + small;
        }

        return new CampaignSendPlan(matchingCount, holdout, matchingCount - holdout, forced, warning);
    }

    private static void ValidateChannel(string channel)
    {
        if (!channel.Equals("Sms", StringComparison.OrdinalIgnoreCase) &&
            !channel.Equals("Email", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Channel must be 'Sms' or 'Email'");
    }

    private static void ValidateControlPercent(int controlPercent)
    {
        if (controlPercent is < 1 or > 100)
            throw new ArgumentException("ControlPercent must be between 1 and 100");
    }

    /// <summary>What an Offer campaign promotes: exactly one of a points rule, a special offer or a choice package.</summary>
    private sealed record PromotedTarget(int? PointsRuleId, int? SpecialOfferId, string? Warning, int? SpecialOfferPackageId = null);

    private async Task<PromotedTarget> ValidatePromotedTargetAsync(
        int companyId, int pointsRuleId, int specialOfferId, int specialOfferPackageId = 0)
    {
        var targets = (pointsRuleId > 0 ? 1 : 0) + (specialOfferId > 0 ? 1 : 0) + (specialOfferPackageId > 0 ? 1 : 0);
        if (targets > 1)
            throw new ArgumentException("An Offer campaign promotes exactly one of a points rule, a special offer or an offer package");

        if (specialOfferPackageId > 0)
        {
            var warning = await ValidatePromotedPackageAsync(companyId, specialOfferPackageId);
            return new PromotedTarget(null, null, warning, specialOfferPackageId);
        }

        if (specialOfferId > 0)
        {
            var warning = await ValidatePromotedSpecialOfferAsync(companyId, specialOfferId);
            return new PromotedTarget(null, specialOfferId, warning);
        }

        await ValidatePromotedRuleAsync(companyId, pointsRuleId);
        return new PromotedTarget(pointsRuleId, null, null);
    }

    /// <summary>
    /// Validates a promoted choice package and returns optional operator warnings. A conversion
    /// is a qualifying purchase that unlocked the package (one per purchase, whichever option
    /// the member picks), so the options must share one unlock rule and one station list.
    /// </summary>
    private async Task<string?> ValidatePromotedPackageAsync(int companyId, int packageId)
    {
        var package = await db.SpecialOfferPackages
            .Include(p => p.Options).ThenInclude(o => o.FuelCodes)
            .Include(p => p.Options).ThenInclude(o => o.Stores).ThenInclude(s => s.Store)
            .AsSplitQuery()
            .FirstOrDefaultAsync(p => p.Id == packageId && p.CompanyId == companyId);

        if (package is null)
            throw new ArgumentException("SpecialOfferPackageId does not belong to this company");
        if (!package.IsActive)
            throw new ArgumentException("The selected offer package is not active");
        if (!package.ValidTo.HasValue)
            throw new ArgumentException("The selected offer package must have a ValidTo date so the campaign can be measured");
        if (package.ValidTo.Value < DateTime.UtcNow)
            throw new ArgumentException("The selected offer package has expired");
        if (package.Options.Count < 2)
            throw new ArgumentException("The selected offer package needs at least two options");

        var drift = SpecialOfferPackageService.FindDrift(package, package.Options.ToList());
        if (drift.Count > 0)
            throw new ArgumentException(
                $"The options of this package no longer share the same rule ({string.Join("; ", drift)}). Save the package again to re-sync them.");

        var warnings = new List<string>();
        if (package.MemberCategoryId.HasValue)
            warnings.Add("The selected offer package is restricted to one member tier; recipients outside that tier cannot unlock it.");

        // Stations where the member would not get the full choice right now.
        var optionIds = package.Options.Select(o => o.Id).ToList();
        var now = DateTime.UtcNow;
        var live = await db.SpecialOfferCoupons
            .Where(c => optionIds.Contains(c.SpecialOfferId)
                     && c.Status == "Issued" && (c.ExpiresAt == null || c.ExpiresAt > now))
            .GroupBy(c => new { c.SpecialOfferId, c.StoreId })
            .Select(g => new { g.Key.SpecialOfferId, g.Key.StoreId, Count = g.Count() })
            .ToListAsync();
        var partial = package.Options
            .SelectMany(o => o.Stores)
            .Where(s => !SpecialOfferReportService.IsIssuable(
                s.IsActive, s.RedeemedCount,
                live.FirstOrDefault(l => l.SpecialOfferId == s.SpecialOfferId && l.StoreId == s.StoreId)?.Count ?? 0,
                s.EffectiveMaxIssued))
            .Select(s => s.Store?.BusinessName ?? $"#{s.StoreId}")
            .Distinct()
            .OrderBy(n => n)
            .ToList();
        if (partial.Count > 0)
            warnings.Add($"Not every option is available at: {string.Join(", ", partial)}. Members there get a reduced choice.");

        // Standalone offers at the same stations compete for the same purchase.
        var stationIds = package.Options.SelectMany(o => o.Stores).Select(s => s.StoreId).Distinct().ToList();
        var from = package.ValidFrom ?? DateTime.MinValue;
        var competing = await db.SpecialOffers
            .Where(o => o.CompanyId == companyId
                     && o.PackageId != packageId
                     && o.IsActive
                     && (o.ValidTo == null || o.ValidTo >= from)
                     && (o.ValidFrom == null || o.ValidFrom <= package.ValidTo)
                     && o.Stores.Any(s => s.IsActive && stationIds.Contains(s.StoreId)))
            .Select(o => o.Name)
            .OrderBy(n => n)
            .ToListAsync();
        if (competing.Count > 0)
            warnings.Add($"Other offers also run at these stations ({string.Join(", ", competing)}); a member who picks one of them is counted as lost to another offer.");

        return warnings.Count == 0 ? null : string.Join(" ", warnings);
    }

    /// <summary>
    /// Validates the promoted special offer and returns an optional operator warning.
    /// ValidTo is required so the campaign has a bounded measurement window.
    /// </summary>
    private async Task<string?> ValidatePromotedSpecialOfferAsync(int companyId, int specialOfferId)
    {
        var offer = await db.SpecialOffers
            .Where(o => o.Id == specialOfferId && o.CompanyId == companyId)
            .Select(o => new { o.IsActive, o.ValidTo, o.MemberCategoryId, o.PackageId })
            .FirstOrDefaultAsync();

        if (offer is null)
            throw new ArgumentException("SpecialOfferId does not belong to this company");
        // One option alone would measure only part of a choice; the package is the unit.
        if (offer.PackageId.HasValue)
            throw new ArgumentException("The selected special offer is an option of an offer package. Promote the package instead");
        if (!offer.IsActive)
            throw new ArgumentException("The selected special offer is not active");
        if (!offer.ValidTo.HasValue)
            throw new ArgumentException("The selected special offer must have a ValidTo date so the campaign can be measured");
        if (offer.ValidTo.Value < DateTime.UtcNow)
            throw new ArgumentException("The selected special offer has expired");

        return offer.MemberCategoryId.HasValue
            ? "The selected special offer is restricted to one member tier; recipients outside that tier cannot receive its coupon."
            : null;
    }

    private async Task ValidatePromotedRuleAsync(int companyId, int pointsRuleId)
    {
        if (pointsRuleId <= 0)
            throw new ArgumentException("PointsRuleId, SpecialOfferId or SpecialOfferPackageId is required");

        var rule = await db.PointsRules
            .Where(r => r.Id == pointsRuleId && r.CompanyId == companyId)
            .Select(r => new { r.IsActive, r.ValidFrom, r.ValidTo })
            .FirstOrDefaultAsync();

        if (rule is null)
            throw new ArgumentException("PointsRuleId does not belong to this company");
        if (!rule.IsActive)
            throw new ArgumentException("The selected points rule is not active");
        if (!rule.ValidFrom.HasValue || !rule.ValidTo.HasValue)
            throw new ArgumentException("The selected points rule must have ValidFrom and ValidTo dates");
        if (rule.ValidTo.Value < DateTime.UtcNow)
            throw new ArgumentException("The selected points rule has expired");
    }

    private async Task ValidateNoOverlappingCampaignAsync(int companyId, int pointsRuleId, int? excludeCampaignId = null)
    {
        var existing = await db.Campaigns
            .Where(c => c.CompanyId == companyId
                     && c.PointsRuleId == pointsRuleId
                     && c.Status != "Cancelled"
                     && (excludeCampaignId == null || c.Id != excludeCampaignId))
            .Select(c => new { c.Id, c.Name, c.Status })
            .FirstOrDefaultAsync();

        if (existing is not null)
            throw new InvalidOperationException(
                $"Campaign '{existing.Name}' (#{existing.Id}, {existing.Status}) already promotes this points rule. Cancel it first or choose another rule.");
    }

    private Task ValidateNoOverlappingTargetAsync(int companyId, int? pointsRuleId, int? specialOfferId,
        int? specialOfferPackageId, int? excludeCampaignId = null) =>
        specialOfferPackageId.HasValue
            ? ValidateNoOverlappingPackageCampaignAsync(companyId, specialOfferPackageId.Value, excludeCampaignId)
            : specialOfferId.HasValue
                ? ValidateNoOverlappingOfferCampaignAsync(companyId, specialOfferId.Value, excludeCampaignId)
                : ValidateNoOverlappingCampaignAsync(companyId, pointsRuleId!.Value, excludeCampaignId);

    /// <summary>
    /// A package campaign and a campaign on one of its options would claim the same coupons,
    /// so either one blocks the other (just like two campaigns on the same offer).
    /// </summary>
    private async Task ValidateNoOverlappingPackageCampaignAsync(int companyId, int packageId, int? excludeCampaignId = null)
    {
        var optionIds = await db.SpecialOffers
            .Where(o => o.PackageId == packageId)
            .Select(o => o.Id)
            .ToListAsync();

        var existing = await db.Campaigns
            .Where(c => c.CompanyId == companyId
                     && (c.SpecialOfferPackageId == packageId
                         || (c.SpecialOfferId != null && optionIds.Contains(c.SpecialOfferId.Value)))
                     && c.Status != "Cancelled"
                     && (excludeCampaignId == null || c.Id != excludeCampaignId))
            .Select(c => new { c.Id, c.Name, c.Status })
            .FirstOrDefaultAsync();

        if (existing is not null)
            throw new InvalidOperationException(
                $"Campaign '{existing.Name}' (#{existing.Id}, {existing.Status}) already promotes this offer package or one of its options. Cancel it first or choose another target.");
    }

    private async Task ValidateNoOverlappingOfferCampaignAsync(int companyId, int specialOfferId, int? excludeCampaignId = null)
    {
        var existing = await db.Campaigns
            .Where(c => c.CompanyId == companyId
                     && c.SpecialOfferId == specialOfferId
                     && c.Status != "Cancelled"
                     && (excludeCampaignId == null || c.Id != excludeCampaignId))
            .Select(c => new { c.Id, c.Name, c.Status })
            .FirstOrDefaultAsync();

        if (existing is not null)
            throw new InvalidOperationException(
                $"Campaign '{existing.Name}' (#{existing.Id}, {existing.Status}) already promotes this special offer. Cancel it first or choose another offer.");
    }

    private async Task<Campaign> GetOwnedCampaignAsync(int companyId, int campaignId)
    {
        var campaign = await db.Campaigns
            .FirstOrDefaultAsync(c => c.Id == campaignId && c.CompanyId == companyId);
        if (campaign is null)
            throw new InvalidOperationException("Campaign not found");
        return campaign;
    }

    private sealed record PreparedCampaignFields(
        string Name,
        string Channel,
        string Content,
        string? Subject,
        string Kind,
        int? PointsRuleId,
        int ControlPercent,
        int? SpecialOfferId = null,
        int? SpecialOfferPackageId = null);

    private async Task<PreparedCampaignFields> PrepareCampaignFieldsAsync(
        int companyId,
        string name,
        string channel,
        string content,
        string? subject,
        string? kind,
        int pointsRuleId,
        int controlPercent,
        int specialOfferId = 0,
        int specialOfferPackageId = 0)
    {
        ValidateChannel(channel);

        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Name is required");
        if (string.IsNullOrWhiteSpace(content))
            throw new ArgumentException("Content is required");

        if (channel.Equals("Email", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(subject))
            throw new ArgumentException("Email campaigns require a subject");

        var normalizedKind = NormalizeKind(kind);
        int? resolvedRuleId = null;
        int? resolvedOfferId = null;
        int? resolvedPackageId = null;
        var resolvedControl = 0;
        if (IsOffer(normalizedKind))
        {
            ValidateControlPercent(controlPercent);
            var target = await ValidatePromotedTargetAsync(companyId, pointsRuleId, specialOfferId, specialOfferPackageId);
            resolvedRuleId = target.PointsRuleId;
            resolvedOfferId = target.SpecialOfferId;
            resolvedPackageId = target.SpecialOfferPackageId;
            resolvedControl = controlPercent;
        }

        return new PreparedCampaignFields(
            name.Trim(),
            channel,
            content,
            subject,
            normalizedKind,
            resolvedRuleId,
            resolvedControl,
            resolvedOfferId,
            resolvedPackageId);
    }

    private static DateTime? NormalizeScheduledAt(DateTime? scheduledAt, bool requireFuture)
    {
        if (!scheduledAt.HasValue)
            return null;

        var utc = scheduledAt.Value.Kind switch
        {
            DateTimeKind.Utc => scheduledAt.Value,
            DateTimeKind.Local => scheduledAt.Value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(scheduledAt.Value, DateTimeKind.Utc)
        };

        if (requireFuture && utc <= DateTime.UtcNow)
            throw new ArgumentException("ScheduledAt must be in the future");

        return utc;
    }

    private async Task EnsureAudienceReadyAsync(
        int companyId,
        string channel,
        string kind,
        int controlPercent,
        CampaignFilterDto? filters)
    {
        var matchingCount = await ApplyChannelConsent(BuildMemberQuery(companyId, filters), channel).CountAsync();
        if (matchingCount == 0)
            throw new InvalidOperationException("No members match the specified criteria");
        if (IsOffer(kind))
            PlanHoldout(matchingCount, controlPercent);
    }

    private async Task ReplaceFiltersAsync(int campaignId, CampaignFilterDto? filters)
    {
        var existing = await db.CampaignAudiences
            .Where(a => a.CampaignId == campaignId)
            .ToListAsync();
        if (existing.Count > 0)
            db.CampaignAudiences.RemoveRange(existing);

        if (filters != null)
        {
            db.CampaignAudiences.Add(new CampaignAudience
            {
                CampaignId = campaignId,
                FilterType = "CompositeFilter",
                FilterValue = JsonSerializer.Serialize(filters)
            });
        }

        await db.SaveChangesAsync();
    }

    private async Task<CampaignFilterDto?> LoadFiltersAsync(int campaignId)
    {
        var json = await db.CampaignAudiences
            .Where(a => a.CampaignId == campaignId && a.FilterType == "CompositeFilter")
            .Select(a => a.FilterValue)
            .FirstOrDefaultAsync();

        if (string.IsNullOrWhiteSpace(json))
            return null;

        return JsonSerializer.Deserialize<CampaignFilterDto>(json);
    }

    private async Task<CampaignDto> DispatchNowAsync(Campaign campaign, CampaignFilterDto? filters)
    {
        List<int> treatment;

        if (await db.CampaignAssignments.AnyAsync(a => a.CampaignId == campaign.Id))
        {
            // Recovery/resume: the audience was frozen at randomization. Never re-query it, or
            // members who joined (or changed segment) since would leak into the experiment.
            // The send job re-checks consent/active status per member at send time.
            var alreadyContacted = await db.NotificationLogs
                .Where(n => n.CampaignId == campaign.Id && n.Status != "ControlHoldout")
                .Select(n => n.MemberId)
                .ToHashSetAsync();
            var assignedTreatment = await db.CampaignAssignments
                .Where(a => a.CampaignId == campaign.Id && a.Group == CampaignAssignment.GroupTreatment)
                .OrderBy(a => a.MemberId)
                .Select(a => a.MemberId)
                .ToListAsync();
            treatment = assignedTreatment.Where(id => !alreadyContacted.Contains(id)).ToList();
        }
        else
        {
            var members = await GetTargetMemberIdsAsync(campaign.CompanyId, campaign.Channel, filters);
            if (members.Count == 0)
                throw new InvalidOperationException("No members match the specified criteria");

            // Legacy: campaigns randomized before CampaignAssignment existed have only
            // ControlHoldout logs to recover from.
            var existingHoldoutIds = await db.NotificationLogs
                .Where(n => n.CampaignId == campaign.Id && n.Status == "ControlHoldout")
                .Select(n => n.MemberId)
                .ToListAsync();

            if (IsOffer(campaign.Kind))
            {
                if (existingHoldoutIds.Count > 0)
                {
                    var holdout = existingHoldoutIds.ToHashSet();
                    var alreadyContacted = await db.NotificationLogs
                        .Where(n => n.CampaignId == campaign.Id && n.Status != "ControlHoldout")
                        .Select(n => n.MemberId)
                        .ToHashSetAsync();
                    treatment = members
                        .Where(id => !holdout.Contains(id) && !alreadyContacted.Contains(id))
                        .ToList();
                }
                else
                {
                    PlanHoldout(members.Count, campaign.ControlPercent);
                    treatment = await ApplyControlHoldoutAsync(campaign, members);
                }
            }
            else
            {
                treatment = members;
                // Committed by the SaveChanges below, together with the Queued/Sent status.
                AddAssignments(campaign.Id, treatment, CampaignAssignment.GroupTreatment, DateTime.UtcNow);
            }
        }

        if (treatment.Count == 0)
        {
            campaign.Status = "Sent";
            campaign.SentAt = DateTime.UtcNow;
            campaign.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            logger.LogInformation("Campaign {CampaignId} had no remaining recipients", campaign.Id);
            return await ToDtoAsync(campaign, 0);
        }

        if (campaign.Channel.Equals("Email", StringComparison.OrdinalIgnoreCase))
        {
            campaign.Status = "Queued";
            campaign.PlannedRecipientCount = treatment.Count;
            ClearPreflightState(campaign);
            campaign.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            var memberIds = treatment.ToList();
            backgroundJobs.Enqueue<CampaignEmailJob>(j => j.RunAsync(campaign.Id, memberIds));
            logger.LogInformation("Campaign {CampaignId} queued for background email sending ({Count} members)",
                campaign.Id, treatment.Count);
        }
        else if (campaign.Channel.Equals("Sms", StringComparison.OrdinalIgnoreCase))
        {
            campaign.Status = "Queued";
            campaign.PlannedRecipientCount = treatment.Count;
            ClearPreflightState(campaign);
            campaign.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            var memberIds = treatment.ToList();
            backgroundJobs.Enqueue<CampaignSmsJob>(j => j.RunAsync(campaign.Id, memberIds));
            logger.LogInformation("Campaign {CampaignId} queued for background SMS sending ({Count} members)",
                campaign.Id, treatment.Count);
        }
        else
        {
            var treatmentMembers = await db.Members
                .Include(m => m.Receipts)
                .Include(m => m.Category)
                .Where(m => treatment.Contains(m.Id))
                .ToListAsync();
            var sentCount = await SendCampaignAsync(campaign, treatmentMembers);
            campaign.Status = "Sent";
            campaign.SentAt = DateTime.UtcNow;
            campaign.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            logger.LogInformation("Campaign {CampaignId} sent to {Count} members via {Channel}",
                campaign.Id, sentCount, campaign.Channel);
        }

        return await ToDtoAsync(campaign, treatment.Count);
    }

    private async Task<CampaignDto> ToDtoAsync(Campaign campaign, int? recipientCount = null, bool includeFilters = false)
    {
        recipientCount ??= await db.NotificationLogs
            .CountAsync(n => n.CampaignId == campaign.Id && n.Status != "ControlHoldout");

        var delivered = await db.NotificationLogs
            .CountAsync(n => n.CampaignId == campaign.Id && n.DeliveryStatus == "Delivered");
        var deliveryFailed = await db.NotificationLogs
            .CountAsync(n => n.CampaignId == campaign.Id && n.DeliveryStatus == "Failed");

        return new CampaignDto(
            campaign.Id,
            campaign.CompanyId,
            campaign.Name,
            campaign.Channel,
            campaign.Subject,
            campaign.Content,
            campaign.Status,
            campaign.ScheduledAt,
            campaign.SentAt,
            recipientCount.Value,
            campaign.CreatedAt,
            campaign.PointsRuleId,
            campaign.ControlPercent,
            campaign.AcceptedCount,
            campaign.RejectedCount,
            campaign.SendFailedCount,
            campaign.Kind,
            delivered,
            deliveryFailed,
            includeFilters ? await LoadFiltersAsync(campaign.Id) : null,
            campaign.SpecialOfferId,
            campaign.SpecialOfferPackageId);
    }

    /// <summary>
    /// Randomly partitions the resolved audience into treatment (returned, will be contacted)
    /// and control (recorded as "ControlHoldout" NotificationLogs, never contacted), and
    /// persists both groups as <see cref="CampaignAssignment"/> rows in the same SaveChanges.
    /// </summary>
    private async Task<List<int>> ApplyControlHoldoutAsync(Campaign campaign, List<int> memberIds)
    {
        var plan = PlanHoldout(memberIds.Count, campaign.ControlPercent);

        var shuffled = memberIds.OrderBy(_ => Random.Shared.Next()).ToList();
        var control = shuffled.Take(plan.HoldoutCount).ToList();
        var treatment = shuffled.Skip(plan.HoldoutCount).ToList();

        var isSms = campaign.Channel.Equals("Sms", StringComparison.OrdinalIgnoreCase);
        var now = DateTime.UtcNow;

        // Receipts + Category are loaded only for the control group, whose snapshot is
        // captured here; treatment snapshots are captured by the send job.
        foreach (var chunk in control.Chunk(1000))
        {
            var controlMembers = await db.Members
                .AsNoTracking()
                .Include(m => m.Receipts)
                .Include(m => m.Category)
                .Where(m => chunk.Contains(m.Id))
                .ToListAsync();

            foreach (var member in controlMembers)
            {
                db.NotificationLogs.Add(CreateLog(
                    campaign,
                    member,
                    (isSms ? member.MobileNumber : member.Email) ?? string.Empty,
                    "ControlHoldout",
                    now));
            }
        }

        AddAssignments(campaign.Id, control, CampaignAssignment.GroupControl, now);
        AddAssignments(campaign.Id, treatment, CampaignAssignment.GroupTreatment, now);

        await db.SaveChangesAsync();

        logger.LogInformation(
            "Campaign {CampaignId}: held back {Control} of {Total} members as control ({Percent}%)",
            campaign.Id, control.Count, memberIds.Count, campaign.ControlPercent);

        return treatment;
    }

    private void AddAssignments(int campaignId, IEnumerable<int> memberIds, string group, DateTime now)
    {
        db.CampaignAssignments.AddRange(memberIds.Select(id => new CampaignAssignment
        {
            CampaignId = campaignId,
            MemberId = id,
            Group = group,
            AssignedAt = now
        }));
    }

    private async Task<int> SendCampaignAsync(Campaign campaign, List<Member> members)
    {
        var acceptedCount = 0;
        var rejectedCount = 0;
        var sendFailedCount = 0;

        if (campaign.Channel.Equals("Sms", StringComparison.OrdinalIgnoreCase))
        {
            // ── Bulk SMS path ──────────────────────────────────────────────
            var mobiles = members
                .Where(m => !string.IsNullOrEmpty(m.MobileNumber))
                .Select(m => m.MobileNumber)
                .ToList();

            // sendBulkAsync handles chunking internally and returns one result per requested number.
            var bulkResults = await smsSender.SendBulkAsync(mobiles, campaign.Content);

            // easysms may return full MSISDN (e.g. "306981878818") but we store national format ("6981878818").
            var resultByMobile = bulkResults
                .GroupBy(r => StripCountryCode(r.Mobile))
                .ToDictionary(g => g.Key, g => g.First());

            foreach (var member in members)
            {
                if (string.IsNullOrEmpty(member.MobileNumber))
                {
                    db.NotificationLogs.Add(CreateLog(
                        campaign,
                        member,
                        string.Empty,
                        "Failed",
                        DateTime.UtcNow,
                        error: "Missing mobile number"));
                    sendFailedCount++;
                    continue;
                }

                resultByMobile.TryGetValue(StripCountryCode(member.MobileNumber), out var result);
                var accepted = result?.Outcome == SmsBulkOutcome.Accepted;
                var now = DateTime.UtcNow;
                var error = result?.Outcome switch
                {
                    SmsBulkOutcome.Accepted   => null,
                    SmsBulkOutcome.Rejected   => result.Error ?? "Rejected by provider",
                    SmsBulkOutcome.SendFailed => result.Error ?? "SMS send failed",
                    SmsBulkOutcome.Unknown    => result.Error ?? "Provider outcome unknown",
                    _                         => "No provider result"
                };

                db.NotificationLogs.Add(CreateLog(
                    campaign,
                    member,
                    member.MobileNumber,
                    accepted ? "Sent" : result?.Outcome == SmsBulkOutcome.Unknown ? "Unknown" : "Failed",
                    now,
                    error: error,
                    providerMessageId: accepted ? result!.SmsId : null,
                    sentAt: accepted ? now : null));

                switch (result?.Outcome)
                {
                    case SmsBulkOutcome.Accepted:
                        acceptedCount++;
                        break;
                    case SmsBulkOutcome.Rejected:
                        rejectedCount++;
                        break;
                    default:
                        sendFailedCount++;
                        break;
                }
            }
        }
        else
        {
            // ── Per-member path (Email / other channels) ───────────────────
            foreach (var member in members)
            {
                try
                {
                    if (campaign.Channel.Equals("Email", StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrEmpty(member.Email))
                    {
                        await emailSender.SendAsync(member.Email, campaign.Subject ?? "Message", campaign.Content);
                    }

                    var now = DateTime.UtcNow;
                    db.NotificationLogs.Add(CreateLog(
                        campaign,
                        member,
                        member.Email ?? string.Empty,
                        "Sent",
                        now,
                        sentAt: now));

                    acceptedCount++;
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Failed to send campaign {CampaignId} to member {MemberId}",
                        campaign.Id, member.Id);

                    db.NotificationLogs.Add(CreateLog(
                        campaign,
                        member,
                        member.Email ?? string.Empty,
                        "Failed",
                        DateTime.UtcNow,
                        error: ex.Message));
                    sendFailedCount++;
                }
            }
        }

        campaign.AcceptedCount = acceptedCount;
        campaign.RejectedCount = rejectedCount;
        campaign.SendFailedCount = sendFailedCount;

        await db.SaveChangesAsync();
        return acceptedCount;
    }

    private static NotificationLog CreateLog(
        Campaign campaign,
        Member member,
        string recipient,
        string status,
        DateTime now,
        string? error = null,
        string? providerMessageId = null,
        DateTime? sentAt = null)
    {
        var log = new NotificationLog
        {
            MemberId = member.Id,
            CampaignId = campaign.Id,
            Channel = campaign.Channel,
            Recipient = recipient,
            Subject = campaign.Subject,
            Body = campaign.Content,
            Status = status,
            ErrorMessage = error,
            ProviderMessageId = providerMessageId,
            SentAt = sentAt,
            CreatedAt = now
        };
        log.CaptureMemberSnapshot(member, now);
        return log;
    }

    /// <summary>Strip Greek country code prefix from MSISDN so it matches nationally-stored numbers.</summary>
    private static string StripCountryCode(string msisdn) =>
        msisdn.StartsWith("30", StringComparison.Ordinal) && msisdn.Length == 12
            ? msisdn[2..]
            : msisdn;

    private string BuildPreviewSummary(
        CampaignFilterDto? filters,
        string channel,
        int matchingCount,
        CampaignSendPlan plan,
        string kind)
    {
        var sendPlan = IsOffer(kind)
            ? $"{matchingCount} matching → {plan.HoldoutCount} held out → {plan.ContactCount} will be contacted"
            : $"{matchingCount} matching opted-in members will be contacted";

        if (filters == null)
            return $"All members with {channel} consent. {sendPlan}";

        var criteria = new List<string>();

        if (filters.StoreIds?.Any() == true)
            criteria.Add($"{filters.StoreIds.Count} specific store(s)");
        if (filters.ReceiptStoreIds?.Any() == true)
        {
            var min = filters.MinReceiptsAtStores ?? 1;
            var scope = filters.RequireAllReceiptStores == true ? "each" : "any";
            var period = filters.ReceiptStoresLastDays.HasValue
                ? $" in last {filters.ReceiptStoresLastDays} days"
                : string.Empty;
            var registered = filters.IncludeRegisteredAtStores == true ? " (or registered there)" : string.Empty;
            criteria.Add($"≥{min} receipt(s) at {scope} of {filters.ReceiptStoreIds.Count} store(s){period}{registered}");
        }
        if (filters.ExcludeReceiptStoreIds?.Any() == true)
            criteria.Add($"never scanned at {filters.ExcludeReceiptStoreIds.Count} excluded store(s)");
        if (filters.MinReceiptCount.HasValue)
            criteria.Add($"≥{filters.MinReceiptCount} receipts");
        if (filters.RecentActivityDays.HasValue)
            criteria.Add($"active in last {filters.RecentActivityDays} days");
        if (filters.DormantDays.HasValue)
            criteria.Add($"dormant for {filters.DormantDays}+ days");
        if (filters.MinPointsBalance.HasValue)
            criteria.Add($"≥{filters.MinPointsBalance} points");
        if (filters.RegisteredInLastDays.HasValue)
            criteria.Add($"registered in last {filters.RegisteredInLastDays} days");
        var rfmCode = NormalizeRfmSegment(filters.RfmSegment);
        if (rfmCode is not null)
            criteria.Add($"segment: {rfmCode}");

        var summary = criteria.Any()
            ? string.Join(", ", criteria)
            : "No filters applied";

        return $"{sendPlan}. Filters: {summary}";
    }
}
