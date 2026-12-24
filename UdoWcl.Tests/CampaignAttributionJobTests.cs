using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using UdoWcl.ApiService.Jobs;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;
using Xunit;

namespace UdoWcl.Tests;

public class CampaignAttributionJobTests
{
    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new AppDbContext(options);
    }

    private static async Task<(Company company, PointsRule rule)> SeedCompanyAndRuleAsync(AppDbContext db)
    {
        var company = new Company { Name = "C", VatNumber = "V", Email = "e@x", Phone = "p" };
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        var rule = new PointsRule
        {
            CompanyId = company.Id,
            Name = "double points",
            TriggerType = "PerLitre",
            BasePointsPerUnit = 1,
            Multiplier = 2m,
            IsActive = true,
            ValidFrom = DateTime.UtcNow.AddDays(-3),
            ValidTo = DateTime.UtcNow.AddDays(3)
        };
        db.PointsRules.Add(rule);
        await db.SaveChangesAsync();
        return (company, rule);
    }

    private static Member AddMember(AppDbContext db, int companyId, string mobile)
    {
        var m = new Member { CompanyId = companyId, MobileNumber = mobile, ProfileCompleted = true };
        db.Members.Add(m);
        return m;
    }

    [Fact]
    public async Task Attribution_StampsCampaignId_WhenMemberWasSentAndEarnedViaRule()
    {
        await using var db = CreateContext();
        var (company, rule) = await SeedCompanyAndRuleAsync(db);

        var member = AddMember(db, company.Id, "6900000001");
        await db.SaveChangesAsync();

        var campaign = new Campaign
        {
            CompanyId = company.Id,
            Name = "Weekend x2",
            Channel = "Sms",
            Content = "Double points this weekend!",
            Status = "Sent",
            SentAt = DateTime.UtcNow.AddDays(-1),
            PointsRuleId = rule.Id
        };
        db.Campaigns.Add(campaign);
        await db.SaveChangesAsync();

        db.NotificationLogs.Add(new NotificationLog
        {
            CampaignId = campaign.Id,
            MemberId = member.Id,
            Channel = "Sms",
            Recipient = member.MobileNumber,
            Status = "Sent",
            SentAt = DateTime.UtcNow.AddDays(-1)
        });

        var earn = new MemberTransaction
        {
            MemberId = member.Id,
            TransactionKind = "PointsEarned",
            Points = 20,
            Value = 30m,
            PointsRuleId = rule.Id,
            CreatedAt = DateTime.UtcNow.AddHours(-2)
        };
        db.MemberTransactions.Add(earn);
        await db.SaveChangesAsync();

        var job = new CampaignAttributionJob(db, NullLogger<CampaignAttributionJob>.Instance);
        await job.RunAsync();

        var updated = await db.MemberTransactions.FindAsync(earn.Id);
        Assert.Equal(campaign.Id, updated!.CampaignId);
    }

    [Fact]
    public async Task Attribution_DoesNotStamp_WhenMemberWasNotSent()
    {
        await using var db = CreateContext();
        var (company, rule) = await SeedCompanyAndRuleAsync(db);

        var member = AddMember(db, company.Id, "6900000002");
        await db.SaveChangesAsync();

        var campaign = new Campaign
        {
            CompanyId = company.Id,
            Name = "Weekend x2",
            Channel = "Sms",
            Content = "Double points!",
            Status = "Sent",
            SentAt = DateTime.UtcNow.AddDays(-1),
            PointsRuleId = rule.Id
        };
        db.Campaigns.Add(campaign);
        await db.SaveChangesAsync();

        // No NotificationLog for this member -> organic earn, must not be attributed.
        var earn = new MemberTransaction
        {
            MemberId = member.Id,
            TransactionKind = "PointsEarned",
            Points = 20,
            Value = 30m,
            PointsRuleId = rule.Id,
            CreatedAt = DateTime.UtcNow.AddHours(-2)
        };
        db.MemberTransactions.Add(earn);
        await db.SaveChangesAsync();

        var job = new CampaignAttributionJob(db, NullLogger<CampaignAttributionJob>.Instance);
        await job.RunAsync();

        var updated = await db.MemberTransactions.FindAsync(earn.Id);
        Assert.Null(updated!.CampaignId);
    }

    [Fact]
    public async Task Attribution_DoesNotStamp_WhenEarnPrecedesSend()
    {
        await using var db = CreateContext();
        var (company, rule) = await SeedCompanyAndRuleAsync(db);

        var member = AddMember(db, company.Id, "6900000003");
        await db.SaveChangesAsync();

        var campaign = new Campaign
        {
            CompanyId = company.Id,
            Name = "Weekend x2",
            Channel = "Sms",
            Content = "Double points!",
            Status = "Sent",
            SentAt = DateTime.UtcNow.AddDays(-1),
            PointsRuleId = rule.Id
        };
        db.Campaigns.Add(campaign);
        await db.SaveChangesAsync();

        db.NotificationLogs.Add(new NotificationLog
        {
            CampaignId = campaign.Id,
            MemberId = member.Id,
            Channel = "Sms",
            Recipient = member.MobileNumber,
            Status = "Sent",
            SentAt = DateTime.UtcNow.AddHours(-1)
        });

        // Earn happened before the send -> cannot be caused by the campaign.
        var earn = new MemberTransaction
        {
            MemberId = member.Id,
            TransactionKind = "PointsEarned",
            Points = 20,
            Value = 30m,
            PointsRuleId = rule.Id,
            CreatedAt = DateTime.UtcNow.AddHours(-5)
        };
        db.MemberTransactions.Add(earn);
        await db.SaveChangesAsync();

        var job = new CampaignAttributionJob(db, NullLogger<CampaignAttributionJob>.Instance);
        await job.RunAsync();

        var updated = await db.MemberTransactions.FindAsync(earn.Id);
        Assert.Null(updated!.CampaignId);
    }

    [Fact]
    public async Task Attribution_IsIdempotent_OnRerun()
    {
        await using var db = CreateContext();
        var (company, rule) = await SeedCompanyAndRuleAsync(db);

        var member = AddMember(db, company.Id, "6900000004");
        await db.SaveChangesAsync();

        var campaign = new Campaign
        {
            CompanyId = company.Id,
            Name = "Weekend x2",
            Channel = "Sms",
            Content = "Double points!",
            Status = "Sent",
            SentAt = DateTime.UtcNow.AddDays(-1),
            PointsRuleId = rule.Id
        };
        db.Campaigns.Add(campaign);
        await db.SaveChangesAsync();

        db.NotificationLogs.Add(new NotificationLog
        {
            CampaignId = campaign.Id,
            MemberId = member.Id,
            Channel = "Sms",
            Recipient = member.MobileNumber,
            Status = "Sent",
            SentAt = DateTime.UtcNow.AddDays(-1)
        });

        var earn = new MemberTransaction
        {
            MemberId = member.Id,
            TransactionKind = "PointsEarned",
            Points = 20,
            Value = 30m,
            PointsRuleId = rule.Id,
            CreatedAt = DateTime.UtcNow.AddHours(-2)
        };
        db.MemberTransactions.Add(earn);
        await db.SaveChangesAsync();

        var job = new CampaignAttributionJob(db, NullLogger<CampaignAttributionJob>.Instance);
        await job.RunAsync();
        await job.RunAsync();

        var updated = await db.MemberTransactions.FindAsync(earn.Id);
        Assert.Equal(campaign.Id, updated!.CampaignId);
    }

    [Fact]
    public async Task Measurement_ComputesLift_WithTreatmentAndControl()
    {
        await using var db = CreateContext();
        var (company, rule) = await SeedCompanyAndRuleAsync(db);

        // Explicit euro-per-point so the cost math is deterministic.
        db.RewardSchemes.Add(new RewardScheme
        {
            CompanyId = company.Id,
            IsActive = true,
            EuroPerPoint = 0.10m
        });

        var treated = AddMember(db, company.Id, "6900001001");
        var control = AddMember(db, company.Id, "6900001002");
        await db.SaveChangesAsync();

        var campaign = new Campaign
        {
            CompanyId = company.Id,
            Name = "Weekend x2",
            Channel = "Sms",
            Content = "Double points!",
            Status = "Sent",
            SentAt = DateTime.UtcNow.AddDays(-1),
            PointsRuleId = rule.Id,
            ControlPercent = 50
        };
        db.Campaigns.Add(campaign);
        await db.SaveChangesAsync();

        db.NotificationLogs.Add(new NotificationLog
        {
            CampaignId = campaign.Id,
            MemberId = treated.Id,
            Channel = "Sms",
            Recipient = treated.MobileNumber,
            Status = "Sent",
            SentAt = DateTime.UtcNow.AddDays(-1)
        });
        db.NotificationLogs.Add(new NotificationLog
        {
            CampaignId = campaign.Id,
            MemberId = control.Id,
            Channel = "Sms",
            Recipient = control.MobileNumber,
            Status = "ControlHoldout"
        });

        // Treated member converted (attributed); control member did not.
        db.MemberTransactions.Add(new MemberTransaction
        {
            MemberId = treated.Id,
            TransactionKind = "PointsEarned",
            Points = 20,
            Value = 30m,
            PointsRuleId = rule.Id,
            CampaignId = campaign.Id,
            CreatedAt = DateTime.UtcNow.AddHours(-2)
        });
        await db.SaveChangesAsync();

        var job = new CampaignAttributionJob(db, NullLogger<CampaignAttributionJob>.Instance);
        await job.RunAsync();

        var result = await db.CampaignResults.FirstOrDefaultAsync(r => r.CampaignId == campaign.Id);
        Assert.NotNull(result);
        Assert.Equal(1, result!.SentCount);
        Assert.Equal(1, result.ControlCount);
        Assert.Equal(1, result.TreatmentConverted);
        Assert.Equal(0, result.ControlConverted);
        Assert.Equal(1.0, result.TreatmentRate, 3);
        Assert.Equal(0.0, result.ControlRate, 3);
        // pointsCost 20 * 0.10 = 2.00 euro
        Assert.Equal(2.00m, result.PointsCostEuro);
    }

    [Fact]
    public async Task Measurement_InferredRate_UsesFundedCostOverValue_RedemptionWeighted()
    {
        await using var db = CreateContext();
        var (company, rule) = await SeedCompanyAndRuleAsync(db);

        // No explicit RewardScheme.EuroPerPoint -> the job must infer a redemption-weighted
        // blended rate from the real resolved cost of each redemption.
        // Reward with a big perceived Value but a small FundedCost (the company's true share).
        var reward = new RewardType
        {
            CompanyId = company.Id,
            Name = "4 euro fuel",
            PointsCost = 600,
            Value = 4m,        // perceived / face value — must NOT be used
            FundedCost = 2m    // company's funded share — must be used
        };
        db.RewardTypes.Add(reward);

        var treated = AddMember(db, company.Id, "6900002001");
        var control = AddMember(db, company.Id, "6900002002");
        await db.SaveChangesAsync();

        // A redemption of 600 points for this reward -> resolved cost 2.0 -> rate 2.0/600.
        var redemptionTx = new MemberTransaction
        {
            MemberId = treated.Id,
            TransactionKind = "PointsRedeemed",
            Points = -600,
            Value = 4m,
            CreatedAt = DateTime.UtcNow.AddDays(-2)
        };
        db.MemberTransactions.Add(redemptionTx);
        await db.SaveChangesAsync();

        db.Redemptions.Add(new Redemption
        {
            MemberId = treated.Id,
            RewardTypeId = reward.Id,
            MemberTransactionId = redemptionTx.Id,
            PointsSpent = 600,
            Value = 4m,
            // Snapshot of RewardType.FundedCost as it was at redemption time — the job must
            // read this, not RewardType.FundedCost live, so later edits to the reward type
            // can never change a historical redemption's resolved cost.
            FundedCost = reward.FundedCost,
            Status = "Issued",
            CouponCode = "TEST-COUPON-1"
        });

        var campaign = new Campaign
        {
            CompanyId = company.Id,
            Name = "Weekend x2",
            Channel = "Sms",
            Content = "Double points!",
            Status = "Sent",
            SentAt = DateTime.UtcNow.AddDays(-1),
            PointsRuleId = rule.Id,
            ControlPercent = 50
        };
        db.Campaigns.Add(campaign);
        await db.SaveChangesAsync();

        db.NotificationLogs.Add(new NotificationLog
        {
            CampaignId = campaign.Id,
            MemberId = treated.Id,
            Channel = "Sms",
            Recipient = treated.MobileNumber,
            Status = "Sent",
            SentAt = DateTime.UtcNow.AddDays(-1)
        });
        db.NotificationLogs.Add(new NotificationLog
        {
            CampaignId = campaign.Id,
            MemberId = control.Id,
            Channel = "Sms",
            Recipient = control.MobileNumber,
            Status = "ControlHoldout"
        });

        // Treated member earned 100 points via the rule (attributed to the campaign).
        db.MemberTransactions.Add(new MemberTransaction
        {
            MemberId = treated.Id,
            TransactionKind = "PointsEarned",
            Points = 100,
            Value = 30m,
            PointsRuleId = rule.Id,
            CampaignId = campaign.Id,
            CreatedAt = DateTime.UtcNow.AddHours(-2)
        });
        await db.SaveChangesAsync();

        var job = new CampaignAttributionJob(db, NullLogger<CampaignAttributionJob>.Instance);
        await job.RunAsync();

        var result = await db.CampaignResults.FirstOrDefaultAsync(r => r.CampaignId == campaign.Id);
        Assert.NotNull(result);
        // Inferred rate = FundedCost/PointsSpent = 2/600. Stored cost is rounded to euro cents.
        Assert.Equal(0.33m, result!.PointsCostEuro);
    }

    [Fact]
    public async Task Measurement_LaterRewardTypeCostEdit_DoesNotChangeHistoricalRedemptionCost()
    {
        // Regression test for the "snapshot reward cost on redemption" fix: a redemption's
        // resolved cost must be frozen at the FundedCost/EstimatedCost/Value that existed at
        // redemption time. Editing the RewardType afterwards must not retroactively change
        // the cost used to price historical campaign lift/ROI.
        await using var db = CreateContext();
        var (company, rule) = await SeedCompanyAndRuleAsync(db);

        var reward = new RewardType
        {
            CompanyId = company.Id,
            Name = "4 euro fuel",
            PointsCost = 600,
            Value = 4m,
            FundedCost = 2m
        };
        db.RewardTypes.Add(reward);

        var treated = AddMember(db, company.Id, "6900003001");
        var control = AddMember(db, company.Id, "6900003002");
        await db.SaveChangesAsync();

        var redemptionTx = new MemberTransaction
        {
            MemberId = treated.Id,
            TransactionKind = "PointsRedeemed",
            Points = -600,
            Value = 4m,
            CreatedAt = DateTime.UtcNow.AddDays(-2)
        };
        db.MemberTransactions.Add(redemptionTx);
        await db.SaveChangesAsync();

        // Redemption snapshots the reward's FundedCost as it was at the time (2m).
        db.Redemptions.Add(new Redemption
        {
            MemberId = treated.Id,
            RewardTypeId = reward.Id,
            MemberTransactionId = redemptionTx.Id,
            PointsSpent = 600,
            Value = 4m,
            FundedCost = reward.FundedCost,
            Status = "Issued",
            CouponCode = "TEST-COUPON-2"
        });

        var campaign = new Campaign
        {
            CompanyId = company.Id,
            Name = "Weekend x2",
            Channel = "Sms",
            Content = "Double points!",
            Status = "Sent",
            SentAt = DateTime.UtcNow.AddDays(-1),
            PointsRuleId = rule.Id,
            ControlPercent = 50
        };
        db.Campaigns.Add(campaign);
        await db.SaveChangesAsync();

        db.NotificationLogs.Add(new NotificationLog
        {
            CampaignId = campaign.Id,
            MemberId = treated.Id,
            Channel = "Sms",
            Recipient = treated.MobileNumber,
            Status = "Sent",
            SentAt = DateTime.UtcNow.AddDays(-1)
        });
        db.NotificationLogs.Add(new NotificationLog
        {
            CampaignId = campaign.Id,
            MemberId = control.Id,
            Channel = "Sms",
            Recipient = control.MobileNumber,
            Status = "ControlHoldout"
        });

        db.MemberTransactions.Add(new MemberTransaction
        {
            MemberId = treated.Id,
            TransactionKind = "PointsEarned",
            Points = 100,
            Value = 30m,
            PointsRuleId = rule.Id,
            CampaignId = campaign.Id,
            CreatedAt = DateTime.UtcNow.AddHours(-2)
        });
        await db.SaveChangesAsync();

        // Now the operator edits the reward type's economics *after* the redemption happened.
        reward.FundedCost = 3.5m;
        reward.Value = 5m;
        await db.SaveChangesAsync();

        var job = new CampaignAttributionJob(db, NullLogger<CampaignAttributionJob>.Instance);
        await job.RunAsync();

        var result = await db.CampaignResults.FirstOrDefaultAsync(r => r.CampaignId == campaign.Id);
        Assert.NotNull(result);
        // Must still resolve from the frozen Redemption.FundedCost snapshot (2/600 = 0.33),
        // not the RewardType's current (edited) FundedCost of 3.5.
        Assert.Equal(0.33m, result!.PointsCostEuro);
    }

    [Fact]
    public async Task Measure_SpecialOfferCampaign_CountsCouponConversionsPerGroup()
    {
        await using var db = CreateContext();
        var (company, _) = await SeedCompanyAndRuleAsync(db);

        var offer = new SpecialOffer
        {
            CompanyId = company.Id,
            Name = "Free coffee",
            ProductName = "Coffee",
            ValidFrom = DateTime.UtcNow.AddDays(-10),
            ValidTo = DateTime.UtcNow.AddDays(10)
        };
        db.SpecialOffers.Add(offer);

        var t1 = AddMember(db, company.Id, "6900000101");
        var t2 = AddMember(db, company.Id, "6900000102");
        var t3 = AddMember(db, company.Id, "6900000103");
        var c1 = AddMember(db, company.Id, "6900000201");
        var c2 = AddMember(db, company.Id, "6900000202");
        var outsider = AddMember(db, company.Id, "6900000301");
        await db.SaveChangesAsync();

        var sentAt = DateTime.UtcNow.AddDays(-2);
        var campaign = new Campaign
        {
            CompanyId = company.Id,
            Name = "Coffee promo",
            Channel = "Sms",
            Content = "Free coffee!",
            Status = "Sent",
            SentAt = sentAt,
            SpecialOfferId = offer.Id,
            ControlPercent = 40
        };
        db.Campaigns.Add(campaign);
        await db.SaveChangesAsync();

        foreach (var m in new[] { t1, t2, t3 })
            db.NotificationLogs.Add(new NotificationLog { CampaignId = campaign.Id, MemberId = m.Id, Channel = "Sms", Recipient = m.MobileNumber, Status = "Sent", SentAt = sentAt });
        foreach (var m in new[] { c1, c2 })
            db.NotificationLogs.Add(new NotificationLog { CampaignId = campaign.Id, MemberId = m.Id, Channel = "Sms", Recipient = m.MobileNumber, Status = "ControlHoldout" });

        db.Receipts.Add(new Receipt { Id = "R-T1", TaxMachineSerial = "TM", TotalValue = 40m, ReceiptDateTime = DateTime.UtcNow });

        SpecialOfferCoupon Coupon(Member m, string receiptId, string status, DateTime issuedAt, string? cancelReason = null) => new()
        {
            SpecialOfferId = offer.Id,
            MemberId = m.Id,
            StoreId = 1,
            QualifyingReceiptId = receiptId,
            CycleKey = receiptId,
            ProductNameSnapshot = "Coffee",
            Status = status,
            CancelReason = cancelReason,
            IssuedAt = issuedAt
        };

        var inWindow = DateTime.UtcNow.AddDays(-1);
        db.SpecialOfferCoupons.AddRange(
            // t1 converts once; the sibling from the same receipt must not double-count the member or receipt.
            Coupon(t1, "R-T1", "Used", inWindow),
            Coupon(t1, "R-T1", "Cancelled", inWindow, "SiblingUsed"),
            // t2's qualifying receipt was reversed — not a conversion.
            Coupon(t2, "R-T2", "Cancelled", inWindow, "ReceiptReversed"),
            // t3's coupon predates the send — outside the window.
            Coupon(t3, "R-T3", "Issued", sentAt.AddDays(-1)),
            // Control member converts organically.
            Coupon(c1, "R-C1", "Issued", inWindow),
            // Not in the experiment at all.
            Coupon(outsider, "R-O1", "Issued", inWindow));
        await db.SaveChangesAsync();

        await new CampaignAttributionJob(db, NullLogger<CampaignAttributionJob>.Instance).RunAsync();

        var result = await db.CampaignResults.SingleAsync(r => r.CampaignId == campaign.Id);
        Assert.Equal(3, result.SentCount);
        Assert.Equal(2, result.ControlCount);
        Assert.Equal(1, result.TreatmentConverted);
        Assert.Equal(1, result.ControlConverted);
        Assert.Equal(sentAt, result.WindowStart);
        Assert.Equal(offer.ValidTo, result.WindowEnd);
        // (1/3 - 1/2) * 3 = -0.5 incremental conversions × €40 average qualifying receipt.
        Assert.Equal(-0.5, result.IncrementalConversions, 6);
        Assert.Equal(-20m, result.IncrementalRevenue);
        Assert.Equal(1, result.MeasurementVersion);
        Assert.Equal(0, result.PointsCost);
        Assert.Equal(0m, result.PointsCostEuro);
        Assert.Equal(-20m, result.NetValue);
        Assert.False(result.IsSignificant);
    }

    [Fact]
    public async Task Measure_PackageCampaign_CountsOnePurchasePerMember_AcrossOptions()
    {
        await using var db = CreateContext();
        var (company, _) = await SeedCompanyAndRuleAsync(db);

        var packageFrom = DateTime.UtcNow.AddDays(-10);
        var packageTo = DateTime.UtcNow.AddDays(10);
        var package = new SpecialOfferPackage
        {
            CompanyId = company.Id, Name = "Fluid choice", TriggerThreshold = 25m,
            IsActive = true, ValidFrom = packageFrom, ValidTo = packageTo
        };
        db.SpecialOfferPackages.Add(package);
        await db.SaveChangesAsync();

        SpecialOffer Option(string product) => new()
        {
            CompanyId = company.Id, Name = product, ProductName = product, PackageId = package.Id,
            TriggerThreshold = 25m, ValidFrom = packageFrom, ValidTo = packageTo
        };
        var large = Option("Large fluid");
        var small = Option("Small fluid");
        // A standalone offer outside the package: its coupons must not count.
        var standalone = new SpecialOffer { CompanyId = company.Id, Name = "Coffee", ProductName = "Coffee", ValidTo = packageTo };
        db.SpecialOffers.AddRange(large, small, standalone);

        var t1 = AddMember(db, company.Id, "6900000101");
        var t2 = AddMember(db, company.Id, "6900000102");
        var c1 = AddMember(db, company.Id, "6900000201");
        await db.SaveChangesAsync();

        var sentAt = DateTime.UtcNow.AddDays(-2);
        var campaign = new Campaign
        {
            CompanyId = company.Id, Name = "Fluid promo", Channel = "Sms", Content = "Pick one!",
            Status = "Sent", SentAt = sentAt, SpecialOfferPackageId = package.Id, ControlPercent = 30
        };
        db.Campaigns.Add(campaign);
        await db.SaveChangesAsync();

        foreach (var m in new[] { t1, t2 })
            db.NotificationLogs.Add(new NotificationLog { CampaignId = campaign.Id, MemberId = m.Id, Channel = "Sms", Recipient = m.MobileNumber, Status = "Sent", SentAt = sentAt });
        db.NotificationLogs.Add(new NotificationLog { CampaignId = campaign.Id, MemberId = c1.Id, Channel = "Sms", Recipient = c1.MobileNumber, Status = "ControlHoldout" });

        db.Receipts.Add(new Receipt { Id = "R-T1", TaxMachineSerial = "TM", TotalValue = 40m, ReceiptDateTime = DateTime.UtcNow });

        var inWindow = DateTime.UtcNow.AddDays(-1);
        SpecialOfferCoupon Coupon(SpecialOffer o, Member m, string receiptId, string status, string? reason = null) => new()
        {
            SpecialOfferId = o.Id, MemberId = m.Id, StoreId = 1, QualifyingReceiptId = receiptId,
            CycleKey = receiptId, ProductNameSnapshot = o.ProductName, Status = status, CancelReason = reason,
            IssuedAt = inWindow, SpecialOfferPackageId = o.PackageId
        };
        db.SpecialOfferCoupons.AddRange(
            // t1's single purchase unlocked both options: one conversion, not two.
            Coupon(large, t1, "R-T1", "Used"),
            Coupon(small, t1, "R-T1", "Cancelled", "SiblingUsed"),
            // t2 only earned a standalone coupon — not a package conversion.
            Coupon(standalone, t2, "R-T2", "Issued"));
        await db.SaveChangesAsync();

        await new CampaignAttributionJob(db, NullLogger<CampaignAttributionJob>.Instance).RunAsync();

        var result = await db.CampaignResults.SingleAsync(r => r.CampaignId == campaign.Id);
        Assert.Equal(2, result.SentCount);
        Assert.Equal(1, result.ControlCount);
        Assert.Equal(1, result.TreatmentConverted);
        Assert.Equal(0, result.ControlConverted);
        Assert.Equal(sentAt, result.WindowStart);
        Assert.Equal(packageTo, result.WindowEnd);
        var treatment = await db.CampaignGroupMeasures.SingleAsync(g => g.CampaignId == campaign.Id && g.Group == "Treatment");
        Assert.Equal(1, treatment.QualifyingPurchases);
        Assert.Equal(1, treatment.MembersUsed);
    }
}
