using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using UdoWcl.ApiService.Jobs;
using UdoWcl.ApiService.Services;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;
using Xunit;

namespace UdoWcl.Tests;

public class CampaignEvidenceMeasureTests
{
    private static readonly DateTime T0 = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

    private static AppDbContext CreateContext(string? name = null)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(name ?? Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new AppDbContext(options);
    }

    private static async Task<Company> SeedCompanyAsync(AppDbContext db)
    {
        var company = new Company { Name = "C", VatNumber = "V", Email = "e@x", Phone = "p" };
        db.Companies.Add(company);
        await db.SaveChangesAsync();
        return company;
    }

    private static Member AddMember(AppDbContext db, int companyId, string mobile)
    {
        var member = new Member { CompanyId = companyId, MobileNumber = mobile, ProfileCompleted = true };
        db.Members.Add(member);
        return member;
    }

    private static async Task<Campaign> SeedOfferCampaignAsync(
        AppDbContext db, Company company, SpecialOffer offer, Member[] treatment, Member[] control, DateTime sentAt)
    {
        var campaign = new Campaign
        {
            CompanyId = company.Id,
            Name = "Offer " + offer.Id,
            Channel = "Sms",
            Content = "Come in",
            Status = "Sent",
            SentAt = sentAt,
            SpecialOfferId = offer.Id
        };
        db.Campaigns.Add(campaign);
        await db.SaveChangesAsync();

        foreach (var member in treatment)
        {
            db.NotificationLogs.Add(new NotificationLog
            {
                CampaignId = campaign.Id, MemberId = member.Id, Channel = "Sms",
                Recipient = member.MobileNumber, Status = "Sent", SentAt = sentAt
            });
            db.CampaignAssignments.Add(new CampaignAssignment
            {
                CampaignId = campaign.Id, MemberId = member.Id,
                Group = CampaignAssignment.GroupTreatment, AssignedAt = sentAt
            });
        }

        foreach (var member in control)
        {
            db.NotificationLogs.Add(new NotificationLog
            {
                CampaignId = campaign.Id, MemberId = member.Id, Channel = "Sms",
                Recipient = member.MobileNumber, Status = "ControlHoldout"
            });
            db.CampaignAssignments.Add(new CampaignAssignment
            {
                CampaignId = campaign.Id, MemberId = member.Id,
                Group = CampaignAssignment.GroupControl, AssignedAt = sentAt
            });
        }

        db.CampaignResults.Add(new CampaignResult
        {
            CampaignId = campaign.Id,
            WindowStart = sentAt,
            WindowEnd = offer.ValidTo ?? sentAt.AddDays(30),
            IncrementalRevenue = -20m,
            NetValue = -20m
        });
        await db.SaveChangesAsync();
        return campaign;
    }

    [Fact]
    public async Task Evidence_DoesNotChangeLegacyRevenue_AndCountsAPackagePurchaseOnce()
    {
        await using var db = CreateContext();
        var company = await SeedCompanyAsync(db);
        var from = T0.AddDays(-1);
        var to = T0.AddDays(20);
        var package = new SpecialOfferPackage
        {
            CompanyId = company.Id, Name = "Fluids", TriggerThreshold = 25m,
            IsActive = true, ValidFrom = from, ValidTo = to
        };
        db.SpecialOfferPackages.Add(package);
        await db.SaveChangesAsync();

        var large = new SpecialOffer
        {
            CompanyId = company.Id, Name = "Large", ProductName = "Large", PackageId = package.Id,
            TriggerThreshold = 25m, ValidFrom = from, ValidTo = to
        };
        var small = new SpecialOffer
        {
            CompanyId = company.Id, Name = "Small", ProductName = "Small", PackageId = package.Id,
            TriggerThreshold = 25m, ValidFrom = from, ValidTo = to
        };
        db.SpecialOffers.AddRange(large, small);
        var treated = AddMember(db, company.Id, "6900000001");
        var held = AddMember(db, company.Id, "6900000002");
        await db.SaveChangesAsync();

        var campaign = new Campaign
        {
            CompanyId = company.Id, Name = "Fluids", Channel = "Sms", Content = "Pick one",
            Status = "Sent", SentAt = T0, SpecialOfferPackageId = package.Id
        };
        db.Campaigns.Add(campaign);
        await db.SaveChangesAsync();
        db.NotificationLogs.Add(new NotificationLog
        {
            CampaignId = campaign.Id, MemberId = treated.Id, Channel = "Sms",
            Recipient = treated.MobileNumber, Status = "Sent", SentAt = T0
        });
        db.NotificationLogs.Add(new NotificationLog
        {
            CampaignId = campaign.Id, MemberId = held.Id, Channel = "Sms",
            Recipient = held.MobileNumber, Status = "ControlHoldout"
        });
        db.Receipts.Add(new Receipt
        {
            Id = "R1", MemberId = treated.Id, TaxMachineSerial = "TM",
            TotalValue = 40m, Litres = 30, ReceiptDateTime = T0.AddDays(1)
        });
        db.SpecialOfferCoupons.AddRange(
            new SpecialOfferCoupon
            {
                SpecialOfferId = large.Id, SpecialOfferPackageId = package.Id, MemberId = treated.Id,
                StoreId = 1, QualifyingReceiptId = "R1", CycleKey = "cycle-1", ProductNameSnapshot = "Large",
                Status = "Used", IssuedAt = T0.AddDays(1), CashPriceSnapshot = 3m, UnitCostSnapshot = 8m
            },
            new SpecialOfferCoupon
            {
                SpecialOfferId = small.Id, SpecialOfferPackageId = package.Id, MemberId = treated.Id,
                StoreId = 1, QualifyingReceiptId = "R1", CycleKey = "cycle-1", ProductNameSnapshot = "Small",
                Status = "Cancelled", CancelReason = "SiblingUsed", IssuedAt = T0.AddDays(1)
            });
        await db.SaveChangesAsync();

        await new CampaignAttributionJob(db, NullLogger<CampaignAttributionJob>.Instance).RunAsync();

        var result = await db.CampaignResults.SingleAsync(r => r.CampaignId == campaign.Id);
        Assert.Equal(1, result.TreatmentConverted);
        Assert.Equal(1, result.MeasurementVersion);
        Assert.Equal("CouponUsed", result.OutcomeKind);
        var group = await db.CampaignGroupMeasures.SingleAsync(g => g.CampaignId == campaign.Id && g.Group == "Treatment");
        Assert.Equal(1, group.QualifyingPurchases);
        Assert.Equal(1, group.UsedPurchases);
        Assert.Equal(1, group.MembersUsed);
        Assert.Equal(8m, group.ProductCost);
        Assert.Equal(3m, group.CashCollected);
    }

    [Fact]
    public async Task Assignments_WinOverNotificationLogs()
    {
        await using var db = CreateContext();
        var company = await SeedCompanyAsync(db);
        var offer = new SpecialOffer
        {
            CompanyId = company.Id, Name = "Coffee", ProductName = "Coffee", ValidTo = T0.AddDays(30)
        };
        db.SpecialOffers.Add(offer);
        var loggedAsSent = AddMember(db, company.Id, "6900000011");
        var loggedAsHoldout = AddMember(db, company.Id, "6900000012");
        await db.SaveChangesAsync();

        var campaign = new Campaign
        {
            CompanyId = company.Id, Name = "Coffee", Channel = "Sms", Content = "Coffee",
            Status = "Sent", SentAt = T0, SpecialOfferId = offer.Id
        };
        db.Campaigns.Add(campaign);
        await db.SaveChangesAsync();
        db.NotificationLogs.AddRange(
            new NotificationLog
            {
                CampaignId = campaign.Id, MemberId = loggedAsSent.Id, Channel = "Sms",
                Recipient = loggedAsSent.MobileNumber, Status = "Sent", SentAt = T0
            },
            new NotificationLog
            {
                CampaignId = campaign.Id, MemberId = loggedAsHoldout.Id, Channel = "Sms",
                Recipient = loggedAsHoldout.MobileNumber, Status = "ControlHoldout"
            });
        db.CampaignAssignments.AddRange(
            new CampaignAssignment
            {
                CampaignId = campaign.Id, MemberId = loggedAsSent.Id,
                Group = CampaignAssignment.GroupControl, AssignedAt = T0
            },
            new CampaignAssignment
            {
                CampaignId = campaign.Id, MemberId = loggedAsHoldout.Id,
                Group = CampaignAssignment.GroupTreatment, AssignedAt = T0
            });
        db.CampaignResults.Add(new CampaignResult
        {
            CampaignId = campaign.Id, WindowStart = T0, WindowEnd = offer.ValidTo
        });
        db.SpecialOfferCoupons.Add(new SpecialOfferCoupon
        {
            SpecialOfferId = offer.Id, MemberId = loggedAsHoldout.Id, StoreId = 1,
            QualifyingReceiptId = "R-asg", CycleKey = "R-asg", ProductNameSnapshot = "Coffee",
            Status = "Used", IssuedAt = T0.AddDays(1)
        });
        await db.SaveChangesAsync();

        await CampaignEvidenceMeasure.MeasureOneAsync(db, campaign.Id, T0.AddDays(2));
        await db.SaveChangesAsync();

        var treatment = await db.CampaignGroupMeasures.SingleAsync(g => g.CampaignId == campaign.Id && g.Group == "Treatment");
        var control = await db.CampaignGroupMeasures.SingleAsync(g => g.CampaignId == campaign.Id && g.Group == "Control");
        Assert.Equal(1, treatment.MembersUsed);
        Assert.Equal(0, control.MembersUsed);
    }

    [Fact]
    public async Task BeforePeriod_MatchesElapsedDays()
    {
        await using var db = CreateContext();
        var company = await SeedCompanyAsync(db);
        var offer = new SpecialOffer
        {
            CompanyId = company.Id, Name = "Coffee", ProductName = "Coffee", ValidTo = T0.AddDays(30)
        };
        db.SpecialOffers.Add(offer);
        var member = AddMember(db, company.Id, "6900000021");
        var held = AddMember(db, company.Id, "6900000022");
        await db.SaveChangesAsync();
        var campaign = await SeedOfferCampaignAsync(db, company, offer, [member], [held], T0);

        db.Receipts.AddRange(
            new Receipt
            {
                Id = "before-in", MemberId = member.Id, TaxMachineSerial = "TM",
                TotalValue = 15m, Litres = 10, ReceiptDateTime = T0.AddDays(-6)
            },
            new Receipt
            {
                Id = "before-out", MemberId = member.Id, TaxMachineSerial = "TM",
                TotalValue = 99m, Litres = 10, ReceiptDateTime = T0.AddDays(-20)
            },
            new Receipt
            {
                Id = "during", MemberId = member.Id, TaxMachineSerial = "TM",
                TotalValue = 40m, Litres = 20, ReceiptDateTime = T0.AddDays(4)
            });
        await db.SaveChangesAsync();

        var now = T0.AddDays(10);
        await CampaignEvidenceMeasure.MeasureOneAsync(db, campaign.Id, now);
        await db.SaveChangesAsync();

        var treatment = await db.CampaignGroupMeasures.SingleAsync(g => g.CampaignId == campaign.Id && g.Group == "Treatment");
        Assert.Equal(10, treatment.BeforeDays);
        Assert.Equal(15m, treatment.BeforeSpend);
        Assert.Equal(1, treatment.BeforeVisits);
        Assert.Equal(40m, treatment.Spend);
        Assert.Equal(1, treatment.Visits);
    }

    [Fact]
    public async Task RuleCampaign_MeasuresBothGroupsTheSameWay_FromTheSend()
    {
        await using var db = CreateContext();
        var company = await SeedCompanyAsync(db);
        var rule = new PointsRule
        {
            CompanyId = company.Id, Name = "double", TriggerType = "PerLitre",
            ValidFrom = T0.AddDays(-30), ValidTo = T0.AddDays(30)
        };
        db.PointsRules.Add(rule);
        var treated = AddMember(db, company.Id, "6900000041");
        var held = AddMember(db, company.Id, "6900000042");
        await db.SaveChangesAsync();

        var campaign = new Campaign
        {
            CompanyId = company.Id, Name = "Rule", Channel = "Sms", Content = "x",
            Status = "Sent", SentAt = T0, PointsRuleId = rule.Id
        };
        db.Campaigns.Add(campaign);
        await db.SaveChangesAsync();
        db.CampaignAssignments.AddRange(
            new CampaignAssignment { CampaignId = campaign.Id, MemberId = treated.Id, Group = CampaignAssignment.GroupTreatment, AssignedAt = T0 },
            new CampaignAssignment { CampaignId = campaign.Id, MemberId = held.Id, Group = CampaignAssignment.GroupControl, AssignedAt = T0 });
        // The legacy rule pass stores the rule's ValidFrom, which is before the send.
        db.CampaignResults.Add(new CampaignResult { CampaignId = campaign.Id, WindowStart = rule.ValidFrom, WindowEnd = rule.ValidTo });
        db.MemberTransactions.AddRange(
            // Control earned before the message existed: must not count.
            new MemberTransaction { MemberId = held.Id, TransactionKind = "PointsEarned", Points = 10, PointsRuleId = rule.Id, CreatedAt = T0.AddDays(-10) },
            // Treatment earned after the send but the earn was attributed elsewhere: must still count.
            new MemberTransaction { MemberId = treated.Id, TransactionKind = "PointsEarned", Points = 10, PointsRuleId = rule.Id, CreatedAt = T0.AddDays(2) });
        await db.SaveChangesAsync();

        await CampaignEvidenceMeasure.MeasureOneAsync(db, campaign.Id, T0.AddDays(5));
        await db.SaveChangesAsync();

        var treatment = await db.CampaignGroupMeasures.SingleAsync(g => g.CampaignId == campaign.Id && g.Group == "Treatment");
        var control = await db.CampaignGroupMeasures.SingleAsync(g => g.CampaignId == campaign.Id && g.Group == "Control");
        Assert.Equal(1, treatment.MembersQualified);
        Assert.Equal(0, control.MembersQualified);
        Assert.Equal(5, treatment.BeforeDays);
        var result = await db.CampaignResults.SingleAsync(r => r.CampaignId == campaign.Id);
        Assert.Equal(CampaignMeasurement.OutcomeRuleEarn, result.OutcomeKind);
        Assert.Equal(rule.ValidFrom, result.WindowStart);
    }

    [Fact]
    public async Task FinalResult_IsNotRecalculated_AndOpenEndedNeverFinalises()
    {
        await using var db = CreateContext();
        var company = await SeedCompanyAsync(db);
        var frozenOffer = new SpecialOffer
        {
            CompanyId = company.Id, Name = "Frozen", ProductName = "Frozen", ValidTo = T0.AddDays(-5)
        };
        var openOffer = new SpecialOffer
        {
            CompanyId = company.Id, Name = "Open", ProductName = "Open", ValidTo = null
        };
        db.SpecialOffers.AddRange(frozenOffer, openOffer);
        var member = AddMember(db, company.Id, "6900000031");
        await db.SaveChangesAsync();

        var frozen = new Campaign
        {
            CompanyId = company.Id, Name = "Frozen", Channel = "Sms", Content = "x",
            Status = "Sent", SentAt = T0.AddDays(-20), SpecialOfferId = frozenOffer.Id
        };
        var open = new Campaign
        {
            CompanyId = company.Id, Name = "Open", Channel = "Sms", Content = "x",
            Status = "Sent", SentAt = T0.AddDays(-20), SpecialOfferId = openOffer.Id
        };
        db.Campaigns.AddRange(frozen, open);
        await db.SaveChangesAsync();
        db.NotificationLogs.Add(new NotificationLog
        {
            CampaignId = frozen.Id, MemberId = member.Id, Channel = "Sms",
            Recipient = member.MobileNumber, Status = "Sent", SentAt = frozen.SentAt
        });
        db.CampaignResults.AddRange(
            new CampaignResult
            {
                CampaignId = frozen.Id,
                WindowStart = frozen.SentAt,
                WindowEnd = frozenOffer.ValidTo,
                IncrementalRevenue = 12.34m,
                MeasurementVersion = 1,
                EvidenceLabel = "LikelyPositive",
                FinalizedAt = T0.AddDays(-1)
            },
            new CampaignResult
            {
                CampaignId = open.Id,
                WindowStart = open.SentAt,
                WindowEnd = T0,
                IncrementalRevenue = 1m
            });
        db.SpecialOfferCoupons.Add(new SpecialOfferCoupon
        {
            SpecialOfferId = frozenOffer.Id, MemberId = member.Id, StoreId = 1,
            QualifyingReceiptId = "late", CycleKey = "late", ProductNameSnapshot = "Frozen",
            Status = "Used", IssuedAt = T0
        });
        await db.SaveChangesAsync();

        await new CampaignAttributionJob(db, NullLogger<CampaignAttributionJob>.Instance).RunAsync();
        await CampaignEvidenceMeasure.MeasureOneAsync(db, open.Id, T0.AddDays(40));
        await db.SaveChangesAsync();

        var frozenResult = await db.CampaignResults.SingleAsync(r => r.CampaignId == frozen.Id);
        Assert.Equal(12.34m, frozenResult.IncrementalRevenue);
        Assert.Equal("LikelyPositive", frozenResult.EvidenceLabel);
        Assert.Equal(T0.AddDays(-1), frozenResult.FinalizedAt);
        Assert.Empty(await db.CampaignGroupMeasures.Where(g => g.CampaignId == frozen.Id).ToListAsync());

        var openResult = await db.CampaignResults.SingleAsync(r => r.CampaignId == open.Id);
        Assert.Equal("OpenEnded", openResult.Status);
        Assert.Null(openResult.FinalizedAt);
    }

    [Fact]
    public async Task AmbiguousCoupon_IsNotLinked_AndCouponStatusStaysUntouched()
    {
        await using var db = CreateContext();
        var company = await SeedCompanyAsync(db);
        var offer = new SpecialOffer
        {
            CompanyId = company.Id, Name = "Coffee", ProductName = "Coffee", ValidTo = T0.AddDays(30)
        };
        db.SpecialOffers.Add(offer);
        var member = AddMember(db, company.Id, "6900000041");
        var other = AddMember(db, company.Id, "6900000042");
        await db.SaveChangesAsync();

        var first = await SeedOfferCampaignAsync(db, company, offer, [member], [other], T0);
        var second = await SeedOfferCampaignAsync(db, company, offer, [member], [other], T0);
        var coupon = new SpecialOfferCoupon
        {
            SpecialOfferId = offer.Id, MemberId = member.Id, StoreId = 1,
            QualifyingReceiptId = "R-amb", CycleKey = "R-amb", ProductNameSnapshot = "Coffee",
            Status = "Used", IssuedAt = T0.AddDays(1), CashPriceSnapshot = 2m, UnitCostSnapshot = 5m
        };
        db.SpecialOfferCoupons.Add(coupon);
        await db.SaveChangesAsync();

        await CampaignEvidenceMeasure.MeasureOneAsync(db, first.Id, T0.AddDays(2));
        await CampaignEvidenceMeasure.MeasureOneAsync(db, second.Id, T0.AddDays(2));
        await db.SaveChangesAsync();

        Assert.Empty(await db.CampaignCouponLinks.ToListAsync());
        var stored = await db.SpecialOfferCoupons.SingleAsync();
        Assert.Equal("Used", stored.Status);
        Assert.Equal(0u, stored.Version);
    }

    [Fact]
    public async Task SiblingWithoutAWindow_SkipsLinking()
    {
        await using var db = CreateContext();
        var company = await SeedCompanyAsync(db);
        var offer = new SpecialOffer
        {
            CompanyId = company.Id, Name = "Coffee", ProductName = "Coffee", ValidTo = T0.AddDays(30)
        };
        db.SpecialOffers.Add(offer);
        var member = AddMember(db, company.Id, "6900000051");
        var held = AddMember(db, company.Id, "6900000052");
        await db.SaveChangesAsync();
        var ready = await SeedOfferCampaignAsync(db, company, offer, [member], [held], T0);
        db.Campaigns.Add(new Campaign
        {
            CompanyId = company.Id, Name = "Later", Channel = "Sms", Content = "x",
            Status = "Sent", SentAt = T0, SpecialOfferId = offer.Id
        });
        db.SpecialOfferCoupons.Add(new SpecialOfferCoupon
        {
            SpecialOfferId = offer.Id, MemberId = member.Id, StoreId = 1,
            QualifyingReceiptId = "R-one", CycleKey = "R-one", ProductNameSnapshot = "Coffee",
            Status = "Used", IssuedAt = T0.AddDays(1)
        });
        await db.SaveChangesAsync();

        await CampaignEvidenceMeasure.MeasureOneAsync(db, ready.Id, T0.AddDays(2));
        await db.SaveChangesAsync();

        Assert.Empty(await db.CampaignCouponLinks.ToListAsync());
    }

    [Fact]
    public async Task UnambiguousCoupon_IsLinkedWithoutChangingTheCoupon()
    {
        await using var db = CreateContext();
        var company = await SeedCompanyAsync(db);
        var offer = new SpecialOffer
        {
            CompanyId = company.Id, Name = "Coffee", ProductName = "Coffee",
            ValidTo = T0.AddDays(-3)
        };
        db.SpecialOffers.Add(offer);
        var member = AddMember(db, company.Id, "6900000061");
        var held = AddMember(db, company.Id, "6900000062");
        await db.SaveChangesAsync();
        var campaign = await SeedOfferCampaignAsync(db, company, offer, [member], [held], T0.AddDays(-10));
        var result = await db.CampaignResults.SingleAsync(r => r.CampaignId == campaign.Id);
        result.WindowEnd = T0.AddDays(-3);
        var coupon = new SpecialOfferCoupon
        {
            SpecialOfferId = offer.Id, MemberId = member.Id, StoreId = 1,
            QualifyingReceiptId = "R-ok", CycleKey = "R-ok", ProductNameSnapshot = "Coffee",
            Status = "Used", CancelReason = null, IssuedAt = T0.AddDays(-4),
            CashPriceSnapshot = 3m, UnitCostSnapshot = 8m
        };
        db.SpecialOfferCoupons.Add(coupon);
        await db.SaveChangesAsync();

        var now = T0;
        await CampaignEvidenceMeasure.MeasureOneAsync(db, campaign.Id, now);
        await db.SaveChangesAsync();

        var link = await db.CampaignCouponLinks.SingleAsync();
        Assert.Equal(campaign.Id, link.CampaignId);
        Assert.Equal(coupon.Id, link.SpecialOfferCouponId);
        var stored = await db.SpecialOfferCoupons.SingleAsync();
        Assert.Equal("Used", stored.Status);
        Assert.Null(stored.CancelReason);
        var measured = await db.CampaignResults.SingleAsync(r => r.CampaignId == campaign.Id);
        Assert.Equal("Final", measured.Status);
        Assert.Equal(now, measured.FinalizedAt);
        Assert.Null(measured.NetValueEstimate); // one member per group: not enough data for an estimate
        Assert.Empty(await db.CampaignResultSnapshots.Where(s => s.CampaignId == campaign.Id).ToListAsync());
    }

    [Fact]
    public async Task UnknownOfferCost_LeavesNetValueEmpty()
    {
        await using var db = CreateContext();
        var company = await SeedCompanyAsync(db);
        var offer = new SpecialOffer
        {
            CompanyId = company.Id, Name = "Coffee", ProductName = "Coffee", ValidTo = T0.AddDays(10)
        };
        db.SpecialOffers.Add(offer);
        var member = AddMember(db, company.Id, "6900000071");
        var held = AddMember(db, company.Id, "6900000072");
        await db.SaveChangesAsync();
        var campaign = await SeedOfferCampaignAsync(db, company, offer, [member], [held], T0);
        db.SpecialOfferCoupons.Add(new SpecialOfferCoupon
        {
            SpecialOfferId = offer.Id, MemberId = member.Id, StoreId = 1,
            QualifyingReceiptId = "R-unk", CycleKey = "R-unk", ProductNameSnapshot = "Coffee",
            Status = "Used", IssuedAt = T0.AddDays(1), CashPriceSnapshot = 3m, UnitCostSnapshot = null
        });
        await db.SaveChangesAsync();

        await CampaignEvidenceMeasure.MeasureOneAsync(db, campaign.Id, T0.AddDays(2));
        await db.SaveChangesAsync();

        var result = await db.CampaignResults.SingleAsync(r => r.CampaignId == campaign.Id);
        Assert.Null(result.NetValueEstimate);
        Assert.Equal("Insufficient", result.EvidenceLabel);
        Assert.Null(result.RateDifferenceLow);
    }

    [Fact]
    public async Task NetValueEstimate_IsStoredWithEnoughEvidence()
    {
        await using var db = CreateContext();
        var company = await SeedCompanyAsync(db);
        var offer = new SpecialOffer
        {
            CompanyId = company.Id, Name = "Coffee", ProductName = "Coffee", ValidTo = T0.AddDays(10)
        };
        db.SpecialOffers.Add(offer);
        var treated = Enumerable.Range(0, 30).Select(i => AddMember(db, company.Id, $"69100000{i:D2}")).ToArray();
        var held = Enumerable.Range(0, 30).Select(i => AddMember(db, company.Id, $"69200000{i:D2}")).ToArray();
        await db.SaveChangesAsync();
        var campaign = await SeedOfferCampaignAsync(db, company, offer, treated, held, T0);
        for (var i = 0; i < 20; i++)
        {
            db.SpecialOfferCoupons.Add(new SpecialOfferCoupon
            {
                SpecialOfferId = offer.Id, MemberId = treated[i].Id, StoreId = 1,
                QualifyingReceiptId = $"R-{i}", CycleKey = $"R-{i}", ProductNameSnapshot = "Coffee",
                Status = "Used", IssuedAt = T0.AddDays(1), CashPriceSnapshot = 3m, UnitCostSnapshot = 8m
            });
        }
        await db.SaveChangesAsync();

        await CampaignEvidenceMeasure.MeasureOneAsync(db, campaign.Id, T0.AddDays(2));
        await db.SaveChangesAsync();

        var result = await db.CampaignResults.SingleAsync(r => r.CampaignId == campaign.Id);
        Assert.Equal("LikelyPositive", result.EvidenceLabel);
        Assert.NotNull(result.RateDifferenceLow);
        // No spend difference; 20 uses × (€8 cost − €3 cash) more than the held-out group.
        Assert.Equal(-100m, result.NetValueEstimate);
    }

    [Fact]
    public async Task OneFailingCampaign_DoesNotStopTheNext()
    {
        var name = Guid.NewGuid().ToString();
        await using var db = CreateContext(name);
        var company = await SeedCompanyAsync(db);
        var offer = new SpecialOffer
        {
            CompanyId = company.Id, Name = "Coffee", ProductName = "Coffee", ValidTo = T0.AddDays(10)
        };
        db.SpecialOffers.Add(offer);
        await db.SaveChangesAsync();
        db.Campaigns.AddRange(
            new Campaign
            {
                CompanyId = company.Id, Name = "A", Channel = "Sms", Content = "a",
                Status = "Sent", SentAt = T0, SpecialOfferId = offer.Id
            },
            new Campaign
            {
                CompanyId = company.Id, Name = "B", Channel = "Sms", Content = "b",
                Status = "Sent", SentAt = T0, SpecialOfferId = offer.Id
            });
        await db.SaveChangesAsync();

        var job = new CampaignAttributionJob(
            db,
            NullLogger<CampaignAttributionJob>.Instance,
            new ThrowOnceScopeFactory(name));
        await job.RunAsync();

        var versions = await db.CampaignResults.Select(r => r.MeasurementVersion).ToListAsync();
        Assert.Equal(2, versions.Count);
        Assert.Equal(1, versions.Count(v => v == 1));
    }

    private sealed class ThrowOnceScopeFactory(string databaseName) : IServiceScopeFactory
    {
        private int _calls;

        public IServiceScope CreateScope()
        {
            if (Interlocked.Increment(ref _calls) == 1)
                throw new InvalidOperationException("boom");
            return new Scope(CreateContext(databaseName));
        }

        private sealed class Scope(AppDbContext db) : IServiceScope
        {
            public IServiceProvider ServiceProvider { get; } = new Provider(db);
            public void Dispose() => db.Dispose();
        }

        private sealed class Provider(AppDbContext db) : IServiceProvider
        {
            public object? GetService(Type serviceType) =>
                serviceType == typeof(AppDbContext) ? db : null;
        }
    }
}
