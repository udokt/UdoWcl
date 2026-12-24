using Hangfire;
using Hangfire.Common;
using Hangfire.States;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Jobs;
using UdoWcl.ApiService.Services;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;
using UdoWcl.Tests.Fakes;

namespace UdoWcl.Tests;

public class CampaignServiceTests
{
    [Fact]
    public void PlanHoldout_LargeAudience_UsesRoundedPercent()
    {
        var plan = CampaignService.PlanHoldout(1000, 10);

        Assert.Equal(1000, plan.MatchingCount);
        Assert.Equal(100, plan.HoldoutCount);
        Assert.Equal(900, plan.ContactCount);
        Assert.False(plan.HoldoutForced);
        Assert.Null(plan.Warning);
    }

    [Fact]
    public void PlanHoldout_SmallAudience_KeepsPercentAndMarksForced()
    {
        var plan = CampaignService.PlanHoldout(40, 10);

        Assert.Equal(4, plan.HoldoutCount);
        Assert.Equal(36, plan.ContactCount);
        Assert.True(plan.HoldoutForced);
        Assert.Contains("below 500", plan.Warning);
    }

    [Fact]
    public void PlanHoldout_RoundedZero_ForcesOneHoldout()
    {
        var plan = CampaignService.PlanHoldout(3, 10);

        Assert.Equal(1, plan.HoldoutCount);
        Assert.Equal(2, plan.ContactCount);
        Assert.True(plan.HoldoutForced);
    }

    [Fact]
    public void PlanHoldout_SingleMember_Throws()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => CampaignService.PlanHoldout(1, 10));
        Assert.Contains("at least 2", ex.Message);
    }

    [Fact]
    public void PlanHoldout_ZeroPercent_Throws()
    {
        Assert.Throws<ArgumentException>(() => CampaignService.PlanHoldout(40, 0));
    }

    [Fact]
    public async Task Preview_ReturnsSendPlan()
    {
        await using var db = CreateContext();
        var (companyId, ruleId) = await SeedCompanyAndRuleAsync(db);
        await SeedMembersAsync(db, companyId, 40);

        var service = CreateService(db);
        var preview = await service.PreviewAudienceAsync(companyId, new CampaignPreviewRequest("Sms", null, ruleId, 10));

        Assert.Equal(40, preview.MatchingCount);
        Assert.Equal(4, preview.HoldoutCount);
        Assert.Equal(36, preview.ContactCount);
        Assert.True(preview.HoldoutForced);
        Assert.False(string.IsNullOrWhiteSpace(preview.Warning));
    }

    [Fact]
    public async Task Preview_RejectsInactiveRule()
    {
        await using var db = CreateContext();
        var (companyId, ruleId) = await SeedCompanyAndRuleAsync(db, isActive: false);
        await SeedMembersAsync(db, companyId, 5);

        var service = CreateService(db);
        var ex = await Assert.ThrowsAsync<ArgumentException>(() =>
            service.PreviewAudienceAsync(companyId, new CampaignPreviewRequest("Sms", null, ruleId, 10)));
        Assert.Contains("not active", ex.Message);
    }

    [Fact]
    public async Task Preview_RejectsUndatedRule()
    {
        await using var db = CreateContext();
        var (companyId, ruleId) = await SeedCompanyAndRuleAsync(db, dated: false);
        await SeedMembersAsync(db, companyId, 5);

        var service = CreateService(db);
        var ex = await Assert.ThrowsAsync<ArgumentException>(() =>
            service.PreviewAudienceAsync(companyId, new CampaignPreviewRequest("Sms", null, ruleId, 10)));
        Assert.Contains("ValidFrom and ValidTo", ex.Message);
    }

    [Fact]
    public async Task Preview_RejectsExpiredRule()
    {
        await using var db = CreateContext();
        var (companyId, ruleId) = await SeedCompanyAndRuleAsync(db, expired: true);
        await SeedMembersAsync(db, companyId, 5);

        var service = CreateService(db);
        var ex = await Assert.ThrowsAsync<ArgumentException>(() =>
            service.PreviewAudienceAsync(companyId, new CampaignPreviewRequest("Sms", null, ruleId, 10)));
        Assert.Contains("expired", ex.Message);
    }

    [Fact]
    public async Task Create_HardBlocksOverlappingCampaignOnSameRule()
    {
        await using var db = CreateContext();
        var (companyId, ruleId) = await SeedCompanyAndRuleAsync(db);
        await SeedMembersAsync(db, companyId, 5);

        var service = CreateService(db);
        await service.CreateAndSendAsync(companyId, CreateRequest(ruleId), "user-1");

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CreateAndSendAsync(companyId, CreateRequest(ruleId, "Second"), "user-1"));
        Assert.Contains("already promotes", ex.Message);
        Assert.Contains("Promo", ex.Message);
    }

    [Fact]
    public async Task Create_AllowsSameRuleAfterFirstIsCancelled()
    {
        await using var db = CreateContext();
        var (companyId, ruleId) = await SeedCompanyAndRuleAsync(db);
        await SeedMembersAsync(db, companyId, 5);

        var service = CreateService(db);
        var first = await service.CreateAndSendAsync(companyId, CreateRequest(ruleId), "user-1");

        var campaign = await db.Campaigns.FirstAsync(c => c.Id == first.Id);
        campaign.Status = "Cancelled";
        await db.SaveChangesAsync();

        var second = await service.CreateAndSendAsync(companyId, CreateRequest(ruleId, "Second"), "user-1");
        Assert.Equal(ruleId, second.PointsRuleId);
    }

    [Fact]
    public async Task Create_SmallAudience_WritesControlHoldoutLogs()
    {
        await using var db = CreateContext();
        var (companyId, ruleId) = await SeedCompanyAndRuleAsync(db);
        await SeedMembersAsync(db, companyId, 40);

        var service = CreateService(db);
        var campaign = await service.CreateAndSendAsync(companyId, CreateRequest(ruleId), "user-1");

        var holdout = await db.NotificationLogs.CountAsync(n => n.CampaignId == campaign.Id && n.Status == "ControlHoldout");
        var contacted = await db.NotificationLogs.CountAsync(n => n.CampaignId == campaign.Id && n.Status != "ControlHoldout");

        Assert.Equal(4, holdout);
        Assert.Equal(36, contacted);
        Assert.Equal(36, campaign.RecipientCount);
    }

    [Fact]
    public async Task CreateAndSend_SameIdempotencyKey_ReplaysWithoutDuplicateCampaign()
    {
        await using var db = CreateContext();
        var (companyId, ruleId) = await SeedCompanyAndRuleAsync(db);
        await SeedMembersAsync(db, companyId, 40);

        var service = CreateService(db);
        var key = Guid.NewGuid().ToString();

        var first = await service.CreateAndSendAsync(companyId, CreateRequest(ruleId, idempotencyKey: key), "user-1");
        var second = await service.CreateAndSendAsync(companyId, CreateRequest(ruleId, name: "Different", idempotencyKey: key), "user-1");

        Assert.Equal(first.Id, second.Id);
        Assert.Equal(first.Name, second.Name);
        Assert.Equal(1, await db.Campaigns.CountAsync());
    }

    [Fact]
    public async Task Create_WritesMemberSnapshotOnSentAndHoldoutLogs()
    {
        await using var db = CreateContext();
        var (companyId, ruleId) = await SeedCompanyAndRuleAsync(db);
        var storeId = await SeedStoreAsync(db, companyId);
        var category = new MemberCategory
        {
            CompanyId = companyId,
            Name = "Gold",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        db.MemberCategories.Add(category);
        await db.SaveChangesAsync();

        var lastReceipt = DateTime.SpecifyKind(DateTime.UtcNow.AddDays(-5), DateTimeKind.Utc);
        var active = await SeedMemberAsync(db, companyId, "6911110001");
        active.CategoryId = category.Id;
        active.TotalUsablePoints = 120;
        active.LifeTimePoints = 400;
        active.ConsentEmail = true;
        await db.SaveChangesAsync();
        await SeedReceiptsAsync(db, active.Id, storeId, 2, 40, lastReceipt);

        var dormant = await SeedMemberAsync(db, companyId, "6911110002");
        dormant.TotalUsablePoints = 0;
        dormant.LifeTimePoints = 15;
        dormant.ConsentViber = true;
        await db.SaveChangesAsync();

        var service = CreateService(db);
        var campaign = await service.CreateAndSendAsync(companyId, CreateRequest(ruleId), "user-1");

        var logs = await db.NotificationLogs.Where(n => n.CampaignId == campaign.Id).ToListAsync();
        Assert.Equal(2, logs.Count);
        Assert.Contains(logs, n => n.Status == "ControlHoldout");
        Assert.Contains(logs, n => n.Status == "Sent");
        Assert.All(logs, n => Assert.NotNull(n.SnapshotAt));

        var activeLog = logs.Single(n => n.MemberId == active.Id);
        Assert.Equal(2, activeLog.SnapshotReceiptCount);
        Assert.Equal(80m, activeLog.SnapshotTotalSpend);
        Assert.Equal(lastReceipt, activeLog.SnapshotLastReceiptAt);
        Assert.Equal(120, activeLog.SnapshotUsablePoints);
        Assert.Equal(400, activeLog.SnapshotLifetimePoints);
        Assert.Equal(category.Id, activeLog.SnapshotCategoryId);
        Assert.Equal("Gold", activeLog.SnapshotCategoryName);
        Assert.True(activeLog.SnapshotConsentSms);
        Assert.True(activeLog.SnapshotConsentEmail);
        Assert.False(activeLog.SnapshotConsentViber);

        var dormantLog = logs.Single(n => n.MemberId == dormant.Id);
        Assert.Equal(0, dormantLog.SnapshotReceiptCount);
        Assert.Equal(0m, dormantLog.SnapshotTotalSpend);
        Assert.Null(dormantLog.SnapshotLastReceiptAt);
        Assert.Equal(0, dormantLog.SnapshotUsablePoints);
        Assert.Equal(15, dormantLog.SnapshotLifetimePoints);
        Assert.Null(dormantLog.SnapshotCategoryId);
        Assert.Null(dormantLog.SnapshotCategoryName);
        Assert.True(dormantLog.SnapshotConsentSms);
        Assert.False(dormantLog.SnapshotConsentEmail);
        Assert.True(dormantLog.SnapshotConsentViber);
    }

    [Fact]
    public async Task Create_SingleMember_Fails()
    {
        await using var db = CreateContext();
        var (companyId, ruleId) = await SeedCompanyAndRuleAsync(db);
        await SeedMembersAsync(db, companyId, 1);

        var service = CreateService(db);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CreateAndSendAsync(companyId, CreateRequest(ruleId), "user-1"));
        Assert.Contains("at least 2", ex.Message);
        Assert.Empty(db.Campaigns);
    }

    [Fact]
    public async Task Create_MissingRule_Throws()
    {
        await using var db = CreateContext();
        var (companyId, _) = await SeedCompanyAndRuleAsync(db);
        await SeedMembersAsync(db, companyId, 5);

        var service = CreateService(db);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.CreateAndSendAsync(companyId, CreateRequest(0), "user-1"));
    }

    [Fact]
    public async Task Preview_Announcement_ContactsAllMatchingAndSkipsHoldout()
    {
        await using var db = CreateContext();
        var (companyId, _) = await SeedCompanyAndRuleAsync(db);
        await SeedMembersAsync(db, companyId, 3);
        await SeedMembersAsync(db, companyId, 2, consentSms: false);

        var service = CreateService(db);
        var preview = await service.PreviewAudienceAsync(
            companyId, new CampaignPreviewRequest("Sms", null, 0, 0, "Announcement"));

        Assert.Equal(3, preview.MatchingCount);
        Assert.Equal(0, preview.HoldoutCount);
        Assert.Equal(3, preview.ContactCount);
        Assert.False(preview.HoldoutForced);
        Assert.Null(preview.Warning);
    }

    [Fact]
    public async Task Preview_Announcement_DoesNotRequireRule()
    {
        await using var db = CreateContext();
        var (companyId, _) = await SeedCompanyAndRuleAsync(db, isActive: false);
        await SeedMembersAsync(db, companyId, 2);

        var service = CreateService(db);
        var preview = await service.PreviewAudienceAsync(
            companyId, new CampaignPreviewRequest("Sms", null, 0, 0, "Announcement"));

        Assert.Equal(2, preview.ContactCount);
    }

    [Fact]
    public async Task Create_Announcement_SendsToAllOptedInWithoutHoldout()
    {
        await using var db = CreateContext();
        var (companyId, ruleId) = await SeedCompanyAndRuleAsync(db);
        await SeedMembersAsync(db, companyId, 4);
        await SeedMembersAsync(db, companyId, 2, consentSms: false);

        var service = CreateService(db);
        var campaign = await service.CreateAndSendAsync(
            companyId, CreateRequest(0, "App launch", "Announcement"), "user-1");

        Assert.Equal("Announcement", campaign.Kind);
        Assert.Null(campaign.PointsRuleId);
        Assert.Equal(0, campaign.ControlPercent);
        Assert.Equal(4, campaign.RecipientCount);

        var logs = await db.NotificationLogs.Where(n => n.CampaignId == campaign.Id).ToListAsync();
        Assert.Equal(4, logs.Count);
        Assert.DoesNotContain(logs, n => n.Status == "ControlHoldout");

        var overlappingOffer = await service.CreateAndSendAsync(companyId, CreateRequest(ruleId), "user-1");
        Assert.Equal("Offer", overlappingOffer.Kind);
        Assert.Equal(ruleId, overlappingOffer.PointsRuleId);
    }

    [Fact]
    public async Task Create_Announcement_AllowsSingleMember()
    {
        await using var db = CreateContext();
        var (companyId, _) = await SeedCompanyAndRuleAsync(db);
        await SeedMembersAsync(db, companyId, 1);

        var service = CreateService(db);
        var campaign = await service.CreateAndSendAsync(
            companyId, CreateRequest(0, "One member", "Announcement"), "user-1");

        Assert.Equal(1, campaign.RecipientCount);
    }

    [Fact]
    public async Task Preview_Announcement_RejectsUnknownKind()
    {
        await using var db = CreateContext();
        var (companyId, _) = await SeedCompanyAndRuleAsync(db);
        await SeedMembersAsync(db, companyId, 2);

        var service = CreateService(db);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.PreviewAudienceAsync(companyId, new CampaignPreviewRequest("Sms", null, 0, 0, "Promo")));
    }

    [Theory]
    [InlineData("VIP", "VIP")]
    [InlineData("vip", "VIP")]
    [InlineData("AtRisk", "AtRisk")]
    [InlineData("atrisk", "AtRisk")]
    [InlineData("NewPromising", "NewPromising")]
    [InlineData("newpromising", "NewPromising")]
    [InlineData("Hibernating", "Hibernating")]
    [InlineData("HIBERNATING", "Hibernating")]
    public void NormalizeRfmSegment_AcceptsKnownCodesCaseInsensitively(string input, string expected)
    {
        Assert.Equal(expected, CampaignService.NormalizeRfmSegment(input));
    }

    [Fact]
    public void NormalizeRfmSegment_RejectsUnknownCode()
    {
        var ex = Assert.Throws<ArgumentException>(() => CampaignService.NormalizeRfmSegment("Champions"));
        Assert.Contains("VIP", ex.Message);
    }

    [Fact]
    public async Task Preview_RejectsUnknownRfmSegment()
    {
        await using var db = CreateContext();
        var (companyId, ruleId) = await SeedCompanyAndRuleAsync(db);
        await SeedMembersAsync(db, companyId, 2);

        var service = CreateService(db);
        var filters = new CampaignFilterDto { RfmSegment = "Loyal" };
        var ex = await Assert.ThrowsAsync<ArgumentException>(() =>
            service.PreviewAudienceAsync(companyId, new CampaignPreviewRequest("Sms", filters, ruleId, 10)));
        Assert.Contains("RfmSegment", ex.Message);
    }

    [Fact]
    public async Task Preview_Vip_UsesReceiptDateTimeNotCreatedAt()
    {
        await using var db = CreateContext();
        var (companyId, ruleId) = await SeedCompanyAndRuleAsync(db);
        var storeId = await SeedStoreAsync(db, companyId);
        var now = DateTime.UtcNow;

        var vip = await SeedMemberAsync(db, companyId, "6900001001");
        await SeedReceiptsAsync(db, vip.Id, storeId, 5, 100, now.AddDays(-5), createdAt: now.AddDays(-120));

        var staleScan = await SeedMemberAsync(db, companyId, "6900001002");
        await SeedReceiptsAsync(db, staleScan.Id, storeId, 5, 100, now.AddDays(-80), createdAt: now.AddDays(-1));

        var service = CreateService(db);
        var preview = await service.PreviewAudienceAsync(
            companyId,
            new CampaignPreviewRequest("Sms", new CampaignFilterDto { RfmSegment = "vip" }, 0, 0, "Announcement"));

        Assert.Equal(1, preview.MatchingCount);
        Assert.Contains("segment: VIP", preview.PreviewSummary);
    }

    [Fact]
    public async Task Preview_WarnsWhenRfmSegmentAddsNoExtraConstraint()
    {
        await using var db = CreateContext();
        var (companyId, ruleId) = await SeedCompanyAndRuleAsync(db);
        var storeId = await SeedStoreAsync(db, companyId);
        var now = DateTime.UtcNow;

        var first = await SeedMemberAsync(db, companyId, "6900002001");
        var second = await SeedMemberAsync(db, companyId, "6900002002");
        await SeedReceiptsAsync(db, first.Id, storeId, 5, 100, now.AddDays(-2));
        await SeedReceiptsAsync(db, second.Id, storeId, 5, 100, now.AddDays(-3));
        await SeedMembersAsync(db, companyId, 1, consentSms: false);

        var service = CreateService(db);
        var preview = await service.PreviewAudienceAsync(
            companyId,
            new CampaignPreviewRequest("Sms", new CampaignFilterDto { RfmSegment = "VIP" }, ruleId, 10));

        Assert.Equal(2, preview.MatchingCount);
        Assert.Contains("no extra constraint", preview.Warning);
    }

    [Fact]
    public async Task Preview_StoreFilter_IncludesMembersRegisteredAtStoreWithoutReceipts()
    {
        await using var db = CreateContext();
        var (companyId, _) = await SeedCompanyAndRuleAsync(db);
        var storeId = await SeedStoreAsync(db, companyId);
        var otherStoreId = await SeedStoreAsync(db, companyId);

        await SeedMemberAsync(db, companyId, "6900003001", storeId);
        await SeedMemberAsync(db, companyId, "6900003002", storeId);
        await SeedMemberAsync(db, companyId, "6900003003", otherStoreId);

        var service = CreateService(db);
        var preview = await service.PreviewAudienceAsync(
            companyId,
            new CampaignPreviewRequest("Sms", new CampaignFilterDto { StoreIds = [storeId] }, 0, 0, "Announcement"));

        Assert.Equal(2, preview.MatchingCount);
        Assert.Contains("1 specific store", preview.PreviewSummary);
    }

    [Fact]
    public async Task Preview_StoreFilter_IncludesMembersWithReceiptsAtStore()
    {
        await using var db = CreateContext();
        var (companyId, _) = await SeedCompanyAndRuleAsync(db);
        var storeId = await SeedStoreAsync(db, companyId);
        var otherStoreId = await SeedStoreAsync(db, companyId);
        var now = DateTime.UtcNow;

        var visitor = await SeedMemberAsync(db, companyId, "6900004001");
        await SeedReceiptsAsync(db, visitor.Id, storeId, 1, 20, now);
        var other = await SeedMemberAsync(db, companyId, "6900004002");
        await SeedReceiptsAsync(db, other.Id, otherStoreId, 1, 20, now);

        var service = CreateService(db);
        var preview = await service.PreviewAudienceAsync(
            companyId,
            new CampaignPreviewRequest("Sms", new CampaignFilterDto { StoreIds = [storeId] }, 0, 0, "Announcement"));

        Assert.Equal(1, preview.MatchingCount);
    }

    [Fact]
    public async Task Preview_IgnoresZeroPlaceholderNumberFilters()
    {
        await using var db = CreateContext();
        var (companyId, _) = await SeedCompanyAndRuleAsync(db);
        await SeedMembersAsync(db, companyId, 3);

        var service = CreateService(db);
        var preview = await service.PreviewAudienceAsync(
            companyId,
            new CampaignPreviewRequest(
                "Sms",
                new CampaignFilterDto { MinReceiptCount = 0, RecentActivityDays = 0, MinStoreVisits = 0 },
                0,
                0,
                "Announcement"));

        Assert.Equal(3, preview.MatchingCount);
    }

    private static Task<CampaignPreviewResponse> PreviewAnnouncementAsync(
        CampaignService service, int companyId, CampaignFilterDto filters) =>
        service.PreviewAudienceAsync(companyId, new CampaignPreviewRequest("Sms", filters, 0, 0, "Announcement"));

    [Fact]
    public async Task Preview_ReceiptStoreFilter_CountsReceiptsNotRegistration()
    {
        await using var db = CreateContext();
        var (companyId, _) = await SeedCompanyAndRuleAsync(db);
        var storeId = await SeedStoreAsync(db, companyId);
        var otherStoreId = await SeedStoreAsync(db, companyId);
        var now = DateTime.UtcNow;

        var scanner = await SeedMemberAsync(db, companyId, "6900005001", otherStoreId);
        await SeedReceiptsAsync(db, scanner.Id, storeId, 1, 20, now);
        await SeedMemberAsync(db, companyId, "6900005002", storeId); // registered there, never scanned

        var service = CreateService(db);
        var receiptsOnly = await PreviewAnnouncementAsync(service, companyId,
            new CampaignFilterDto { ReceiptStoreIds = [storeId] });
        var withRegistered = await PreviewAnnouncementAsync(service, companyId,
            new CampaignFilterDto { ReceiptStoreIds = [storeId], IncludeRegisteredAtStores = true });

        Assert.Equal(1, receiptsOnly.MatchingCount);
        Assert.Contains("≥1 receipt(s) at any of 1 store(s)", receiptsOnly.PreviewSummary);
        Assert.Equal(2, withRegistered.MatchingCount);
    }

    [Fact]
    public async Task Preview_ReceiptStoreFilter_AppliesMinimumAcrossSelectedStores()
    {
        await using var db = CreateContext();
        var (companyId, _) = await SeedCompanyAndRuleAsync(db);
        var storeA = await SeedStoreAsync(db, companyId);
        var storeB = await SeedStoreAsync(db, companyId);
        var storeC = await SeedStoreAsync(db, companyId);
        var now = DateTime.UtcNow;

        var split = await SeedMemberAsync(db, companyId, "6900005101");
        await SeedReceiptsAsync(db, split.Id, storeA, 1, 20, now);
        await SeedReceiptsAsync(db, split.Id, storeB, 1, 20, now);
        var elsewhere = await SeedMemberAsync(db, companyId, "6900005102");
        await SeedReceiptsAsync(db, elsewhere.Id, storeA, 1, 20, now);
        await SeedReceiptsAsync(db, elsewhere.Id, storeC, 5, 20, now); // not a selected store

        var service = CreateService(db);
        var preview = await PreviewAnnouncementAsync(service, companyId,
            new CampaignFilterDto { ReceiptStoreIds = [storeA, storeB], MinReceiptsAtStores = 2 });

        Assert.Equal(1, preview.MatchingCount);
    }

    [Fact]
    public async Task Preview_ReceiptStoreFilter_EachModeRequiresEveryStore()
    {
        await using var db = CreateContext();
        var (companyId, _) = await SeedCompanyAndRuleAsync(db);
        var storeA = await SeedStoreAsync(db, companyId);
        var storeB = await SeedStoreAsync(db, companyId);
        var now = DateTime.UtcNow;

        var both = await SeedMemberAsync(db, companyId, "6900005201");
        await SeedReceiptsAsync(db, both.Id, storeA, 1, 20, now);
        await SeedReceiptsAsync(db, both.Id, storeB, 1, 20, now);
        var onlyA = await SeedMemberAsync(db, companyId, "6900005202");
        await SeedReceiptsAsync(db, onlyA.Id, storeA, 3, 20, now);

        var service = CreateService(db);
        var any = await PreviewAnnouncementAsync(service, companyId,
            new CampaignFilterDto { ReceiptStoreIds = [storeA, storeB] });
        var each = await PreviewAnnouncementAsync(service, companyId,
            new CampaignFilterDto { ReceiptStoreIds = [storeA, storeB], RequireAllReceiptStores = true });

        Assert.Equal(2, any.MatchingCount);
        Assert.Equal(1, each.MatchingCount);
        Assert.Contains("at each of 2 store(s)", each.PreviewSummary);
    }

    [Fact]
    public async Task Preview_ReceiptStoreFilter_PeriodAppliesOnlyToSelectedStores()
    {
        await using var db = CreateContext();
        var (companyId, _) = await SeedCompanyAndRuleAsync(db);
        var storeId = await SeedStoreAsync(db, companyId);
        var now = DateTime.UtcNow;

        var recent = await SeedMemberAsync(db, companyId, "6900005301");
        await SeedReceiptsAsync(db, recent.Id, storeId, 1, 20, now.AddDays(-10));
        var stale = await SeedMemberAsync(db, companyId, "6900005302");
        await SeedReceiptsAsync(db, stale.Id, storeId, 1, 20, now.AddDays(-120));

        var service = CreateService(db);
        var last90 = await PreviewAnnouncementAsync(service, companyId,
            new CampaignFilterDto { ReceiptStoreIds = [storeId], ReceiptStoresLastDays = 90 });
        var anyTime = await PreviewAnnouncementAsync(service, companyId,
            new CampaignFilterDto { ReceiptStoreIds = [storeId], ReceiptStoresLastDays = 0 });

        Assert.Equal(1, last90.MatchingCount);
        Assert.Contains("in last 90 days", last90.PreviewSummary);
        Assert.Equal(2, anyTime.MatchingCount);
    }

    [Fact]
    public async Task Preview_ReceiptStoreExclude_RemovesAnyoneWhoEverScannedThere()
    {
        await using var db = CreateContext();
        var (companyId, _) = await SeedCompanyAndRuleAsync(db);
        var storeA = await SeedStoreAsync(db, companyId);
        var excludedStore = await SeedStoreAsync(db, companyId);
        var now = DateTime.UtcNow;

        var clean = await SeedMemberAsync(db, companyId, "6900005401", excludedStore); // registration alone does not exclude
        await SeedReceiptsAsync(db, clean.Id, storeA, 1, 20, now);
        var oldVisitor = await SeedMemberAsync(db, companyId, "6900005402");
        await SeedReceiptsAsync(db, oldVisitor.Id, storeA, 1, 20, now);
        await SeedReceiptsAsync(db, oldVisitor.Id, excludedStore, 1, 20, now.AddYears(-2));

        var service = CreateService(db);
        var preview = await PreviewAnnouncementAsync(service, companyId,
            new CampaignFilterDto
            {
                ReceiptStoreIds = [storeA],
                ReceiptStoresLastDays = 30,
                ExcludeReceiptStoreIds = [excludedStore]
            });

        Assert.Equal(1, preview.MatchingCount);
        Assert.Contains("never scanned at 1 excluded store(s)", preview.PreviewSummary);
    }

    [Fact]
    public async Task Preview_ReceiptStoreFilter_StoreBothIncludedAndExcluded_Throws()
    {
        await using var db = CreateContext();
        var (companyId, _) = await SeedCompanyAndRuleAsync(db);
        var storeId = await SeedStoreAsync(db, companyId);

        var service = CreateService(db);
        await Assert.ThrowsAsync<ArgumentException>(() => PreviewAnnouncementAsync(service, companyId,
            new CampaignFilterDto { ReceiptStoreIds = [storeId], ExcludeReceiptStoreIds = [storeId] }));
    }

    [Fact]
    public async Task GetStoreAudience_CountsDistinctActiveMembersPerStore()
    {
        await using var db = CreateContext();
        var (companyId, _) = await SeedCompanyAndRuleAsync(db);
        var storeA = await SeedStoreAsync(db, companyId);
        var storeB = await SeedStoreAsync(db, companyId);
        var now = DateTime.UtcNow;

        var regular = await SeedMemberAsync(db, companyId, "6900005601");
        await SeedReceiptsAsync(db, regular.Id, storeA, 3, 20, now);
        await SeedReceiptsAsync(db, regular.Id, storeB, 1, 20, now);
        var other = await SeedMemberAsync(db, companyId, "6900005602");
        await SeedReceiptsAsync(db, other.Id, storeA, 1, 20, now);
        var leaving = await SeedMemberAsync(db, companyId, "6900005603");
        await SeedReceiptsAsync(db, leaving.Id, storeB, 1, 20, now);
        leaving.IsPendingDeletion = true;
        await db.SaveChangesAsync();

        var counts = (await CreateService(db).GetStoreAudienceAsync(companyId))
            .ToDictionary(x => x.StoreId, x => x.MemberCount);

        Assert.Equal(2, counts[storeA]);
        Assert.Equal(1, counts[storeB]);
    }

    [Fact]
    public async Task Create_SaveAsDraft_DoesNotSendOrWriteLogs()
    {
        await using var db = CreateContext();
        var (companyId, ruleId) = await SeedCompanyAndRuleAsync(db);
        await SeedMembersAsync(db, companyId, 5);

        var service = CreateService(db);
        var campaign = await service.CreateAndSendAsync(
            companyId,
            CreateRequest(ruleId, saveAsDraft: true),
            "user-1");

        Assert.Equal("Draft", campaign.Status);
        Assert.Equal(0, campaign.RecipientCount);
        Assert.False(await db.NotificationLogs.AnyAsync(n => n.CampaignId == campaign.Id));
    }

    [Fact]
    public async Task Create_Scheduled_DoesNotSendUntilDispatch()
    {
        await using var db = CreateContext();
        var (companyId, ruleId) = await SeedCompanyAndRuleAsync(db);
        await SeedMembersAsync(db, companyId, 5);

        var service = CreateService(db);
        var when = DateTime.UtcNow.AddHours(2);
        var campaign = await service.CreateAndSendAsync(
            companyId,
            CreateRequest(ruleId, scheduledAt: when),
            "user-1");

        Assert.Equal("Scheduled", campaign.Status);
        Assert.Equal(0, await db.NotificationLogs.CountAsync(n => n.CampaignId == campaign.Id));
        Assert.Equal(0, await service.DispatchDueScheduledAsync());

        var stored = await db.Campaigns.FirstAsync(c => c.Id == campaign.Id);
        stored.ScheduledAt = DateTime.UtcNow.AddMinutes(-1);
        await db.SaveChangesAsync();

        Assert.Equal(1, await service.DispatchDueScheduledAsync());
        stored = await db.Campaigns.FirstAsync(c => c.Id == campaign.Id);
        Assert.Equal("Sent", stored.Status);
        Assert.True(await db.NotificationLogs.AnyAsync(n => n.CampaignId == campaign.Id && n.Status == "Sent"));
    }

    [Fact]
    public async Task Dispatch_SkipsCancelledScheduledCampaign()
    {
        await using var db = CreateContext();
        var (companyId, ruleId) = await SeedCompanyAndRuleAsync(db);
        await SeedMembersAsync(db, companyId, 5);

        var service = CreateService(db);
        var campaign = await service.CreateAndSendAsync(
            companyId,
            CreateRequest(ruleId, scheduledAt: DateTime.UtcNow.AddHours(1)),
            "user-1");

        await service.CancelAsync(companyId, campaign.Id);
        var stored = await db.Campaigns.FirstAsync(c => c.Id == campaign.Id);
        stored.ScheduledAt = DateTime.UtcNow.AddMinutes(-1);
        await db.SaveChangesAsync();

        Assert.Equal(0, await service.DispatchDueScheduledAsync());
        Assert.Equal("Cancelled", (await db.Campaigns.FirstAsync(c => c.Id == campaign.Id)).Status);
        Assert.False(await db.NotificationLogs.AnyAsync(n => n.CampaignId == campaign.Id && n.Status == "Sent"));
    }

    [Fact]
    public async Task Recover_OrphanedQueuedCampaign_ReDispatchesAndSends()
    {
        await using var db = CreateContext();
        var (companyId, _) = await SeedCompanyAndRuleAsync(db);
        await SeedMembersAsync(db, companyId, 3);

        // Simulate a campaign persisted as Queued whose Hangfire job was never enqueued
        // (crash between SaveChanges and Enqueue). UpdatedAt is older than the grace window.
        var orphan = new Campaign
        {
            CompanyId = companyId,
            Name = "Orphaned blast",
            Channel = "Sms",
            Kind = Campaign.KindAnnouncement,
            Content = "Hello",
            Status = "Queued",
            PlannedRecipientCount = 3,
            CreatedAt = DateTime.UtcNow.AddMinutes(-30),
            UpdatedAt = DateTime.UtcNow.AddMinutes(-30)
        };
        db.Campaigns.Add(orphan);
        await db.SaveChangesAsync();

        var service = CreateService(db);

        var recovered = await service.RecoverOrphanedQueuedAsync();

        Assert.Equal(1, recovered);
        var stored = await db.Campaigns.FirstAsync(c => c.Id == orphan.Id);
        Assert.Equal("Sent", stored.Status);
        Assert.True(await db.NotificationLogs.AnyAsync(n => n.CampaignId == orphan.Id && n.Status == "Sent"));
    }

    [Fact]
    public async Task Recover_FreshQueuedCampaign_WithinGraceWindow_IsLeftAlone()
    {
        await using var db = CreateContext();
        var (companyId, _) = await SeedCompanyAndRuleAsync(db);
        await SeedMembersAsync(db, companyId, 3);

        // A campaign just queued (its job is about to start) must not be swept.
        var fresh = new Campaign
        {
            CompanyId = companyId,
            Name = "Fresh blast",
            Channel = "Sms",
            Kind = Campaign.KindAnnouncement,
            Content = "Hello",
            Status = "Queued",
            PlannedRecipientCount = 3,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        db.Campaigns.Add(fresh);
        await db.SaveChangesAsync();

        var service = CreateService(db);

        var recovered = await service.RecoverOrphanedQueuedAsync();

        Assert.Equal(0, recovered);
        var stored = await db.Campaigns.FirstAsync(c => c.Id == fresh.Id);
        Assert.Equal("Queued", stored.Status);
        Assert.False(await db.NotificationLogs.AnyAsync(n => n.CampaignId == fresh.Id));
    }

    [Fact]
    public async Task Update_Draft_ChangesContentAndCanSchedule()
    {
        await using var db = CreateContext();
        var (companyId, ruleId) = await SeedCompanyAndRuleAsync(db);
        await SeedMembersAsync(db, companyId, 5);

        var service = CreateService(db);
        var draft = await service.CreateAndSendAsync(companyId, CreateRequest(ruleId, saveAsDraft: true), "user-1");

        var when = DateTime.UtcNow.AddHours(3);
        var updated = await service.UpdateAsync(companyId, draft.Id, new UpdateCampaignRequest(
            "Revised",
            "Sms",
            "New body",
            null,
            null,
            when,
            ruleId,
            10,
            "Offer"));

        Assert.Equal("Scheduled", updated.Status);
        Assert.Equal("Revised", updated.Name);
        Assert.Equal("New body", updated.Content);
        Assert.NotNull(updated.ScheduledAt);
    }

    [Fact]
    public async Task Update_Sent_Throws()
    {
        await using var db = CreateContext();
        var (companyId, ruleId) = await SeedCompanyAndRuleAsync(db);
        await SeedMembersAsync(db, companyId, 5);

        var service = CreateService(db);
        var sent = await service.CreateAndSendAsync(companyId, CreateRequest(ruleId), "user-1");

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.UpdateAsync(companyId, sent.Id, new UpdateCampaignRequest(
                "Nope", "Sms", "x", null, null, null, ruleId, 10, "Offer")));
        Assert.Contains("cannot be edited", ex.Message);
    }

    [Fact]
    public async Task SendExisting_Draft_SendsAndCancelSentThrows()
    {
        await using var db = CreateContext();
        var (companyId, ruleId) = await SeedCompanyAndRuleAsync(db);
        await SeedMembersAsync(db, companyId, 5);

        var service = CreateService(db);
        var draft = await service.CreateAndSendAsync(companyId, CreateRequest(ruleId, saveAsDraft: true), "user-1");
        var sent = await service.SendExistingAsync(companyId, draft.Id);

        Assert.Equal("Sent", sent.Status);
        Assert.True(sent.RecipientCount > 0);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CancelAsync(companyId, sent.Id));
        Assert.Contains("cannot be cancelled", ex.Message);
    }

    [Fact]
    public async Task Cancel_Sending_Succeeds()
    {
        await using var db = CreateContext();
        var (companyId, ruleId) = await SeedCompanyAndRuleAsync(db);
        await SeedMembersAsync(db, companyId, 5);

        var service = CreateService(db);
        var sent = await service.CreateAndSendAsync(companyId, CreateRequest(ruleId), "user-1");
        var campaign = await db.Campaigns.FirstAsync(c => c.Id == sent.Id);
        campaign.Status = "Sending";
        await db.SaveChangesAsync();

        var cancelled = await service.CancelAsync(companyId, sent.Id);
        Assert.Equal("Cancelled", cancelled.Status);
    }

    [Fact]
    public async Task Create_Draft_StillBlocksSameRuleUntilCancelled()
    {
        await using var db = CreateContext();
        var (companyId, ruleId) = await SeedCompanyAndRuleAsync(db);
        await SeedMembersAsync(db, companyId, 5);

        var service = CreateService(db);
        await service.CreateAndSendAsync(companyId, CreateRequest(ruleId, saveAsDraft: true), "user-1");

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CreateAndSendAsync(companyId, CreateRequest(ruleId, "Second"), "user-1"));
        Assert.Contains("already promotes", ex.Message);
    }

    [Fact]
    public async Task Create_Offer_PersistsTreatmentAndControlAssignments_MatchingLogs()
    {
        await using var db = CreateContext();
        var (companyId, ruleId) = await SeedCompanyAndRuleAsync(db);
        await SeedMembersAsync(db, companyId, 40);

        var campaign = await CreateService(db).CreateAndSendAsync(companyId, CreateRequest(ruleId), "user-1");

        var assignments = await db.CampaignAssignments.Where(a => a.CampaignId == campaign.Id).ToListAsync();
        Assert.Equal(40, assignments.Count);
        Assert.Equal(40, assignments.Select(a => a.MemberId).Distinct().Count());

        var control = assignments.Where(a => a.Group == CampaignAssignment.GroupControl).Select(a => a.MemberId).ToHashSet();
        var treatment = assignments.Where(a => a.Group == CampaignAssignment.GroupTreatment).Select(a => a.MemberId).ToHashSet();
        Assert.Equal(4, control.Count);
        Assert.Equal(36, treatment.Count);

        var holdoutLogIds = await db.NotificationLogs
            .Where(n => n.CampaignId == campaign.Id && n.Status == "ControlHoldout")
            .Select(n => n.MemberId).ToListAsync();
        var contactedLogIds = await db.NotificationLogs
            .Where(n => n.CampaignId == campaign.Id && n.Status != "ControlHoldout")
            .Select(n => n.MemberId).ToListAsync();
        Assert.True(control.SetEquals(holdoutLogIds));
        Assert.True(treatment.SetEquals(contactedLogIds));
    }

    [Fact]
    public async Task Create_Announcement_PersistsTreatmentAssignmentsOnly()
    {
        await using var db = CreateContext();
        var (companyId, _) = await SeedCompanyAndRuleAsync(db);
        await SeedMembersAsync(db, companyId, 4);
        await SeedMembersAsync(db, companyId, 2, consentSms: false);

        var campaign = await CreateService(db).CreateAndSendAsync(
            companyId, CreateRequest(0, "App launch", "Announcement"), "user-1");

        var assignments = await db.CampaignAssignments.Where(a => a.CampaignId == campaign.Id).ToListAsync();
        Assert.Equal(4, assignments.Count);
        Assert.All(assignments, a => Assert.Equal(CampaignAssignment.GroupTreatment, a.Group));
    }

    [Fact]
    public async Task Recover_WithAssignments_SendsOnlyToFrozenTreatment_NotNewMembers()
    {
        await using var db = CreateContext();
        var (companyId, ruleId) = await SeedCompanyAndRuleAsync(db);
        await SeedMembersAsync(db, companyId, 3);
        var ids = await db.Members.OrderBy(m => m.Id).Select(m => m.Id).ToListAsync();
        var (controlId, treatmentIds) = (ids[0], ids.Skip(1).ToList());

        // Randomized and committed, then the process died before the job was enqueued.
        var orphan = new Campaign
        {
            CompanyId = companyId,
            Name = "Orphaned offer",
            Channel = "Sms",
            Kind = Campaign.KindOffer,
            PointsRuleId = ruleId,
            ControlPercent = 10,
            Content = "Hello",
            Status = "Queued",
            PlannedRecipientCount = 2,
            CreatedAt = DateTime.UtcNow.AddMinutes(-30),
            UpdatedAt = DateTime.UtcNow.AddMinutes(-30)
        };
        db.Campaigns.Add(orphan);
        await db.SaveChangesAsync();
        db.CampaignAssignments.Add(new CampaignAssignment { CampaignId = orphan.Id, MemberId = controlId, Group = CampaignAssignment.GroupControl, AssignedAt = DateTime.UtcNow });
        db.CampaignAssignments.AddRange(treatmentIds.Select(id => new CampaignAssignment { CampaignId = orphan.Id, MemberId = id, Group = CampaignAssignment.GroupTreatment, AssignedAt = DateTime.UtcNow }));
        db.NotificationLogs.Add(new NotificationLog { CampaignId = orphan.Id, MemberId = controlId, Channel = "Sms", Recipient = "x", Status = "ControlHoldout", CreatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();

        // Joined after randomization — must not leak into the experiment.
        var latecomer = await SeedMemberAsync(db, companyId, "6999999999");

        var recovered = await CreateService(db).RecoverOrphanedQueuedAsync();

        Assert.Equal(1, recovered);
        var contacted = await db.NotificationLogs
            .Where(n => n.CampaignId == orphan.Id && n.Status != "ControlHoldout")
            .Select(n => n.MemberId).ToListAsync();
        Assert.Equal(treatmentIds.OrderBy(x => x), contacted.OrderBy(x => x));
        Assert.DoesNotContain(latecomer.Id, contacted);
        Assert.DoesNotContain(controlId, contacted);
        Assert.Equal(3, await db.CampaignAssignments.CountAsync(a => a.CampaignId == orphan.Id));
    }

    [Fact]
    public async Task Create_SpecialOfferCampaign_PersistsTargetAndHoldout()
    {
        await using var db = CreateContext();
        var (companyId, _) = await SeedCompanyAndRuleAsync(db);
        var offerId = await SeedSpecialOfferAsync(db, companyId);
        await SeedMembersAsync(db, companyId, 40);

        var dto = await CreateService(db).CreateAndSendAsync(companyId, CreateOfferRequest(offerId), "user-1");

        Assert.Equal(offerId, dto.SpecialOfferId);
        Assert.Null(dto.PointsRuleId);
        var campaign = await db.Campaigns.SingleAsync(c => c.Id == dto.Id);
        Assert.Equal(offerId, campaign.SpecialOfferId);
        Assert.Null(campaign.PointsRuleId);
        Assert.Equal(4, await db.NotificationLogs.CountAsync(n => n.CampaignId == dto.Id && n.Status == "ControlHoldout"));
        Assert.Equal(40, await db.CampaignAssignments.CountAsync(a => a.CampaignId == dto.Id));

        var listed = (await CreateService(db).GetCampaignsAsync(companyId)).Single();
        Assert.Equal(offerId, listed.SpecialOfferId);
    }

    [Fact]
    public async Task Create_BothRuleAndSpecialOffer_Throws()
    {
        await using var db = CreateContext();
        var (companyId, ruleId) = await SeedCompanyAndRuleAsync(db);
        var offerId = await SeedSpecialOfferAsync(db, companyId);
        await SeedMembersAsync(db, companyId, 5);

        var request = CreateRequest(ruleId) with { SpecialOfferId = offerId };
        await Assert.ThrowsAsync<ArgumentException>(() =>
            CreateService(db).CreateAndSendAsync(companyId, request, "user-1"));
        Assert.Empty(db.Campaigns);
    }

    [Theory]
    [InlineData("inactive")]
    [InlineData("undated")]
    [InlineData("expired")]
    [InlineData("foreign")]
    public async Task Preview_RejectsIneligibleSpecialOffer(string variant)
    {
        await using var db = CreateContext();
        var (companyId, _) = await SeedCompanyAndRuleAsync(db);
        await SeedMembersAsync(db, companyId, 5);

        var offerId = variant switch
        {
            "inactive" => await SeedSpecialOfferAsync(db, companyId, isActive: false),
            "undated" => await SeedSpecialOfferAsync(db, companyId, validTo: null, dated: false),
            "expired" => await SeedSpecialOfferAsync(db, companyId, validTo: DateTime.UtcNow.AddDays(-1)),
            _ => await SeedSpecialOfferAsync(db, (await SeedCompanyAndRuleAsync(db)).CompanyId)
        };

        await Assert.ThrowsAsync<ArgumentException>(() =>
            CreateService(db).PreviewAudienceAsync(companyId,
                new CampaignPreviewRequest("Sms", null, 0, 10, "Offer", offerId)));
    }

    [Fact]
    public async Task Create_HardBlocksOverlappingCampaignOnSameSpecialOffer_ButNotOnRule()
    {
        await using var db = CreateContext();
        var (companyId, ruleId) = await SeedCompanyAndRuleAsync(db);
        var offerId = await SeedSpecialOfferAsync(db, companyId);
        await SeedMembersAsync(db, companyId, 5);

        var service = CreateService(db);
        await service.CreateAndSendAsync(companyId, CreateOfferRequest(offerId, saveAsDraft: true), "user-1");

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CreateAndSendAsync(companyId, CreateOfferRequest(offerId, "Second"), "user-1"));
        Assert.Contains("already promotes this special offer", ex.Message);

        // A rule campaign is an independent target and is not blocked by the offer campaign.
        var ruleCampaign = await service.CreateAndSendAsync(companyId, CreateRequest(ruleId, "Rule promo"), "user-1");
        Assert.Equal(ruleId, ruleCampaign.PointsRuleId);
        Assert.Null(ruleCampaign.SpecialOfferId);
    }

    [Fact]
    public async Task Preview_SpecialOfferRestrictedToTier_Warns()
    {
        await using var db = CreateContext();
        var (companyId, _) = await SeedCompanyAndRuleAsync(db);
        var offerId = await SeedSpecialOfferAsync(db, companyId, memberCategoryId: 7);
        await SeedMembersAsync(db, companyId, 5);

        var preview = await CreateService(db).PreviewAudienceAsync(companyId,
            new CampaignPreviewRequest("Sms", null, 0, 10, "Offer", offerId));

        Assert.Contains("restricted to one member tier", preview.Warning);
    }

    [Fact]
    public async Task Update_Draft_CanSwitchTargetFromRuleToSpecialOffer()
    {
        await using var db = CreateContext();
        var (companyId, ruleId) = await SeedCompanyAndRuleAsync(db);
        var offerId = await SeedSpecialOfferAsync(db, companyId);
        await SeedMembersAsync(db, companyId, 5);

        var service = CreateService(db);
        var draft = await service.CreateAndSendAsync(companyId, CreateRequest(ruleId, saveAsDraft: true), "user-1");

        var updated = await service.UpdateAsync(companyId, draft.Id,
            new UpdateCampaignRequest("Promo", "Sms", "Hello", null, null, null, 0, 10, "Offer", offerId));

        Assert.Null(updated.PointsRuleId);
        Assert.Equal(offerId, updated.SpecialOfferId);
    }

    [Fact]
    public void CampaignDto_LegacyJsonWithoutSpecialOfferId_StillDeserializes()
    {
        // Shape of idempotency replay payloads stored before SpecialOfferId existed.
        const string legacy = """
            {"Id":5,"CompanyId":1,"Name":"Old","Channel":"Sms","Subject":null,"Content":"Hi","Status":"Sent",
             "ScheduledAt":null,"SentAt":null,"RecipientCount":3,"CreatedAt":"2026-01-01T00:00:00Z","PointsRuleId":9}
            """;

        var dto = System.Text.Json.JsonSerializer.Deserialize<CampaignDto>(legacy);

        Assert.NotNull(dto);
        Assert.Equal(9, dto!.PointsRuleId);
        Assert.Null(dto.SpecialOfferId);
    }

    // ── Offer packages (choice groups) ───────────────────────────────────────────

    [Fact]
    public async Task Create_PackageCampaign_PersistsTargetAndHoldout()
    {
        await using var db = CreateContext();
        var (companyId, _) = await SeedCompanyAndRuleAsync(db);
        var (packageId, _, _) = await SeedPackageAsync(db, companyId);
        await SeedMembersAsync(db, companyId, 40);

        var dto = await CreateService(db).CreateAndSendAsync(companyId, CreatePackageRequest(packageId), "user-1");

        Assert.Equal(packageId, dto.SpecialOfferPackageId);
        Assert.Null(dto.SpecialOfferId);
        Assert.Null(dto.PointsRuleId);
        var campaign = await db.Campaigns.SingleAsync(c => c.Id == dto.Id);
        Assert.Equal(packageId, campaign.SpecialOfferPackageId);
        Assert.Equal(4, await db.NotificationLogs.CountAsync(n => n.CampaignId == dto.Id && n.Status == "ControlHoldout"));

        var listed = (await CreateService(db).GetCampaignsAsync(companyId)).Single();
        Assert.Equal(packageId, listed.SpecialOfferPackageId);
    }

    [Theory]
    [InlineData("inactive")]
    [InlineData("undated")]
    [InlineData("expired")]
    [InlineData("oneOption")]
    [InlineData("drift")]
    [InlineData("foreign")]
    public async Task Preview_RejectsIneligiblePackage(string variant)
    {
        await using var db = CreateContext();
        var (companyId, _) = await SeedCompanyAndRuleAsync(db);
        await SeedMembersAsync(db, companyId, 5);
        var ownerId = variant == "foreign" ? (await SeedCompanyAndRuleAsync(db)).CompanyId : companyId;
        var (packageId, firstOfferId, _) = await SeedPackageAsync(db, ownerId);

        var package = await db.SpecialOfferPackages.SingleAsync(p => p.Id == packageId);
        var first = await db.SpecialOffers.SingleAsync(o => o.Id == firstOfferId);
        switch (variant)
        {
            case "inactive": package.IsActive = false; break;
            case "undated": package.ValidTo = null; break;
            case "expired": package.ValidTo = DateTime.UtcNow.AddDays(-1); break;
            case "oneOption": first.PackageId = null; break;
            case "drift": first.TriggerThreshold = 99m; break;
        }
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            CreateService(db).PreviewAudienceAsync(companyId, PackagePreview(packageId)));
    }

    [Fact]
    public async Task Create_SingleOptionOfPackage_IsRejected()
    {
        await using var db = CreateContext();
        var (companyId, _) = await SeedCompanyAndRuleAsync(db);
        var (_, firstOfferId, _) = await SeedPackageAsync(db, companyId);
        await SeedMembersAsync(db, companyId, 5);

        var ex = await Assert.ThrowsAsync<ArgumentException>(() =>
            CreateService(db).CreateAndSendAsync(companyId, CreateOfferRequest(firstOfferId), "user-1"));
        Assert.Contains("Promote the package instead", ex.Message);
        Assert.Empty(db.Campaigns);
    }

    [Fact]
    public async Task Create_BothOfferAndPackage_Throws()
    {
        await using var db = CreateContext();
        var (companyId, _) = await SeedCompanyAndRuleAsync(db);
        var (packageId, _, _) = await SeedPackageAsync(db, companyId);
        var standaloneId = await SeedSpecialOfferAsync(db, companyId);
        await SeedMembersAsync(db, companyId, 5);

        var request = CreatePackageRequest(packageId) with { SpecialOfferId = standaloneId };
        await Assert.ThrowsAsync<ArgumentException>(() =>
            CreateService(db).CreateAndSendAsync(companyId, request, "user-1"));
    }

    [Fact]
    public async Task Create_PackageCampaign_BlockedByCampaignOnPackageOrOption()
    {
        await using var db = CreateContext();
        var (companyId, _) = await SeedCompanyAndRuleAsync(db);
        var (packageId, firstOfferId, _) = await SeedPackageAsync(db, companyId);
        await SeedMembersAsync(db, companyId, 5);
        var service = CreateService(db);

        // A sent campaign that promoted one option before it was grouped.
        var legacy = new Campaign
        {
            CompanyId = companyId, Name = "Old option promo", Channel = "Sms", Content = "Hi",
            Status = "Sent", SentAt = DateTime.UtcNow.AddDays(-1), SpecialOfferId = firstOfferId
        };
        db.Campaigns.Add(legacy);
        await db.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CreateAndSendAsync(companyId, CreatePackageRequest(packageId), "user-1"));
        Assert.Contains("already promotes this offer package or one of its options", ex.Message);

        legacy.Status = "Cancelled";
        await db.SaveChangesAsync();
        await service.CreateAndSendAsync(companyId, CreatePackageRequest(packageId, saveAsDraft: true), "user-1");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CreateAndSendAsync(companyId, CreatePackageRequest(packageId, "Second"), "user-1"));
    }

    [Fact]
    public async Task Preview_PackageWithReducedChoiceAtStation_Warns()
    {
        await using var db = CreateContext();
        var (companyId, _) = await SeedCompanyAndRuleAsync(db);
        var (packageId, _, secondOfferId) = await SeedPackageAsync(db, companyId);
        await SeedMembersAsync(db, companyId, 5);

        var row = await db.SpecialOfferStores.FirstAsync(s => s.SpecialOfferId == secondOfferId);
        row.IsActive = false;
        await db.SaveChangesAsync();

        var preview = await CreateService(db).PreviewAudienceAsync(companyId, PackagePreview(packageId));

        Assert.Contains("Not every option is available", preview.Warning);
    }

    private static CampaignPreviewRequest PackagePreview(int packageId) =>
        new("Sms", null, 0, 10, "Offer", SpecialOfferPackageId: packageId);

    private static CreateCampaignRequest CreatePackageRequest(int packageId, string name = "Package promo", bool saveAsDraft = false) =>
        new(name, "Sms", "Hello", null, null, null, 0, 10, "Offer", saveAsDraft, null, 0, packageId);

    /// <summary>Two dated offers at one station, grouped through the real package service.</summary>
    private static async Task<(int PackageId, int FirstOfferId, int SecondOfferId)> SeedPackageAsync(AppDbContext db, int companyId)
    {
        var storeId = await SeedStoreAsync(db, companyId);
        var first = await SeedSpecialOfferAsync(db, companyId);
        var second = await SeedSpecialOfferAsync(db, companyId);
        foreach (var offerId in new[] { first, second })
            db.SpecialOfferStores.Add(new SpecialOfferStore { SpecialOfferId = offerId, StoreId = storeId, Allocation = 50, IsActive = true });
        await db.SaveChangesAsync();

        var result = await new SpecialOfferPackageService(db).CreateAsync(companyId,
            new SaveSpecialOfferPackageRequest("Fluid choice", 25m,
                ValidFrom: DateTime.UtcNow.AddDays(-1), ValidTo: DateTime.UtcNow.AddDays(20),
                OfferIds: [first, second]));
        Assert.Null(result.Error);
        db.ChangeTracker.Clear();
        return (result.Package!.Id, first, second);
    }

    private static CreateCampaignRequest CreateOfferRequest(int specialOfferId, string name = "Offer promo", bool saveAsDraft = false) =>
        new(name, "Sms", "Hello", null, null, null, 0, 10, "Offer", saveAsDraft, null, specialOfferId);

    private static async Task<int> SeedSpecialOfferAsync(
        AppDbContext db,
        int companyId,
        bool isActive = true,
        DateTime? validTo = null,
        bool dated = true,
        int? memberCategoryId = null)
    {
        var offer = new SpecialOffer
        {
            CompanyId = companyId,
            Name = "Free coffee",
            ProductName = "Coffee",
            CashPrice = 0.5m,
            TriggerThreshold = 20,
            IsActive = isActive,
            MemberCategoryId = memberCategoryId,
            ValidFrom = DateTime.UtcNow.AddDays(-30),
            ValidTo = dated ? validTo ?? DateTime.UtcNow.AddDays(30) : null
        };
        db.SpecialOffers.Add(offer);
        await db.SaveChangesAsync();
        return offer.Id;
    }

    private static CreateCampaignRequest CreateRequest(
        int ruleId,
        string name = "Promo",
        string kind = "Offer",
        bool saveAsDraft = false,
        DateTime? scheduledAt = null,
        string? idempotencyKey = null) =>
        new(name, "Sms", "Hello", null, null, scheduledAt, ruleId, kind == "Announcement" ? 0 : 10, kind, saveAsDraft, idempotencyKey);

    private static CampaignService CreateService(AppDbContext db) =>
        CreateService(db, new FakeSmsSender());

    private static CampaignService CreateService(AppDbContext db, ISmsSender smsSender, ISmsBalanceChecker? balanceChecker = null) =>
        new(db, smsSender, new FakeEmailSender(),
            new InlineBackgroundJobs(db, smsSender, balanceChecker ?? new FakeSmsBalanceChecker()),
            new IdempotencyService(db),
            NullLogger<CampaignService>.Instance);

    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private static async Task<(int CompanyId, int RuleId)> SeedCompanyAndRuleAsync(
        AppDbContext db,
        bool isActive = true,
        bool dated = true,
        bool expired = false)
    {
        var company = new Company
        {
            Name = "Test Co",
            VatNumber = "123456789",
            Email = "co@test.local",
            Phone = "2100000000",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        var now = DateTime.UtcNow;
        var rule = new PointsRule
        {
            CompanyId = company.Id,
            Name = "Fuel 2x",
            TriggerType = "PerLitre",
            IsActive = isActive,
            ValidFrom = dated ? now.AddDays(expired ? -30 : -1) : null,
            ValidTo = dated ? now.AddDays(expired ? -1 : 30) : null,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.PointsRules.Add(rule);
        await db.SaveChangesAsync();
        return (company.Id, rule.Id);
    }

    private static async Task SeedMembersAsync(AppDbContext db, int companyId, int count, bool consentSms = true)
    {
        var existing = await db.Members.CountAsync(m => m.CompanyId == companyId);
        for (var i = 0; i < count; i++)
        {
            db.Members.Add(new Member
            {
                CompanyId = companyId,
                MobileNumber = $"690000{existing + i:0000}",
                ConsentSms = consentSms,
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            });
        }
        await db.SaveChangesAsync();
    }

    private static async Task<Member> SeedMemberAsync(AppDbContext db, int companyId, string mobile, int? regStoreId = null)
    {
        var member = new Member
        {
            CompanyId = companyId,
            MobileNumber = mobile,
            ConsentSms = true,
            IsActive = true,
            RegStoreId = regStoreId,
            RegDate = DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        db.Members.Add(member);
        await db.SaveChangesAsync();
        return member;
    }

    private static async Task<int> SeedStoreAsync(AppDbContext db, int companyId)
    {
        var store = new Store
        {
            CompanyId = companyId,
            BusinessName = "Test Store",
            VatNumber = "987654321",
            ZipCode = "11111",
            Address = "1 Test St",
            City = "Athens",
            Region = "Attica",
            Phone = "2101111111",
            Email = "store@test.local",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        db.Stores.Add(store);
        await db.SaveChangesAsync();

        db.TaxMachines.Add(new TaxMachine
        {
            SerialNumber = $"TM-{store.Id}",
            StoreId = store.Id,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
        return store.Id;
    }

    private static async Task SeedReceiptsAsync(
        AppDbContext db,
        int memberId,
        int storeId,
        int count,
        decimal value,
        DateTime receiptDateTime,
        DateTime? createdAt = null)
    {
        for (var i = 0; i < count; i++)
        {
            db.Receipts.Add(new Receipt
            {
                Id = $"R-{memberId}-{i}-{Guid.NewGuid():N}",
                MemberId = memberId,
                StoreId = storeId,
                TaxMachineSerial = $"TM-{storeId}",
                TotalValue = value,
                ReceiptDateTime = receiptDateTime,
                CreatedAt = createdAt ?? receiptDateTime
            });
        }
        await db.SaveChangesAsync();
    }

    private sealed class FakeSmsSender : ISmsSender
    {
        public Task<bool> SendAsync(string toMobileNumber, string message) => Task.FromResult(true);

        public Task<(bool success, string? smsId)> SendTrackedAsync(string toMobileNumber, string message) =>
            Task.FromResult<(bool, string?)>((true, "sms-1"));

        public Task<IReadOnlyList<SmsBulkResult>> SendBulkAsync(IEnumerable<string> toMobileNumbers, string message) =>
            Task.FromResult<IReadOnlyList<SmsBulkResult>>(
                toMobileNumbers.Select(m => new SmsBulkResult(m, "sms-1")).ToList());

        public Task<IReadOnlyList<SmsDeliveryReport>> GetChangedDeliveryReportsAsync() =>
            Task.FromResult<IReadOnlyList<SmsDeliveryReport>>([]);
    }

    private sealed class FakeEmailSender : IEmailSender
    {
        public Task SendAsync(string to, string subject, string htmlBody) => Task.CompletedTask;

        public Task<IReadOnlyList<BulkEmailResult>> SendBatchAsync(IEnumerable<BulkEmailMessage> messages, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<BulkEmailResult>>(
                messages.Select(m => new BulkEmailResult(m.To, true, null)).ToList());
    }

    // Background-job client that executes enqueued campaign jobs inline (synchronously),
    // so the tests observe the same terminal NotificationLog/snapshot state the real
    // Hangfire worker would eventually produce. Only campaign send jobs are supported.
    private sealed class InlineBackgroundJobs(
        AppDbContext db,
        ISmsSender smsSender,
        ISmsBalanceChecker balanceChecker) : IBackgroundJobClient
    {
        public string Create(Job job, IState state)
        {
            var args = job.Args;
            var campaignId = (int)args[0]!;
            var memberIds = (List<int>)args[1]!;

            if (job.Type == typeof(CampaignSmsJob))
            {
                var smsJob = new CampaignSmsJob(db, smsSender, balanceChecker, NullLogger<CampaignSmsJob>.Instance);
                smsJob.RunAsync(campaignId, memberIds).GetAwaiter().GetResult();
            }
            else if (job.Type == typeof(CampaignEmailJob))
            {
                var emailJob = new CampaignEmailJob(
                    db,
                    new FakeEmailSender(),
                    Microsoft.Extensions.Options.Options.Create(new EmailSettings()),
                    NullLogger<CampaignEmailJob>.Instance);
                emailJob.RunAsync(campaignId, memberIds).GetAwaiter().GetResult();
            }

            return "inline";
        }

        public bool ChangeState(string jobId, IState state, string expectedState) => true;
    }
}
