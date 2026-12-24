using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using UdoWcl.ApiService.Jobs;
using UdoWcl.ApiService.Services;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;
using UdoWcl.Tests.Fakes;

namespace UdoWcl.Tests;

public class CampaignSmsJobTests
{
    [Fact]
    public async Task RunAsync_AcceptedRecipients_MarksSentAndCompletesCampaign()
    {
        await using var db = CreateContext();
        var (company, category) = await SeedCompanyAsync(db);
        var m1 = await AddMemberAsync(db, company.Id, category.Id, "6911110001");
        var m2 = await AddMemberAsync(db, company.Id, category.Id, "6911110002");
        var campaign = await AddSmsCampaignAsync(db, company.Id);

        var sms = new FakeSmsSender();
        var job = new CampaignSmsJob(db, sms, new FakeSmsBalanceChecker(), NullLogger<CampaignSmsJob>.Instance);

        await job.RunAsync(campaign.Id, [m1.Id, m2.Id]);

        var logs = await db.NotificationLogs.Where(n => n.CampaignId == campaign.Id).ToListAsync();
        Assert.Equal(2, logs.Count);
        Assert.All(logs, l => Assert.Equal("Sent", l.Status));
        Assert.All(logs, l => Assert.Equal("fake-id", l.ProviderMessageId));
        Assert.All(logs, l => Assert.NotNull(l.SnapshotAt));

        var updated = await db.Campaigns.FirstAsync(c => c.Id == campaign.Id);
        Assert.Equal("Sent", updated.Status);
        Assert.Equal(2, updated.AcceptedCount);
        Assert.Equal(0, updated.SendFailedCount);
        Assert.NotNull(updated.SentAt);
    }

    [Fact]
    public async Task RunAsync_MixedOutcomes_RecordsRejectedAndFailedCounts()
    {
        await using var db = CreateContext();
        var (company, category) = await SeedCompanyAsync(db);
        var accepted = await AddMemberAsync(db, company.Id, category.Id, "6911110001");
        var rejected = await AddMemberAsync(db, company.Id, category.Id, "6911110002");
        var campaign = await AddSmsCampaignAsync(db, company.Id);

        var sms = new FakeSmsSender();
        sms.BulkOutcomes[rejected.MobileNumber] = SmsBulkOutcome.Rejected;
        var job = new CampaignSmsJob(db, sms, new FakeSmsBalanceChecker(), NullLogger<CampaignSmsJob>.Instance);

        await job.RunAsync(campaign.Id, [accepted.Id, rejected.Id]);

        var updated = await db.Campaigns.FirstAsync(c => c.Id == campaign.Id);
        Assert.Equal("Sent", updated.Status);       // at least one accepted, no transient failures
        Assert.Equal(1, updated.AcceptedCount);
        Assert.Equal(1, updated.RejectedCount);
        Assert.Equal(0, updated.SendFailedCount);

        var rejectedLog = await db.NotificationLogs.SingleAsync(n => n.MemberId == rejected.Id);
        Assert.Equal("Failed", rejectedLog.Status);
        Assert.NotNull(rejectedLog.ErrorMessage);
    }

    [Fact]
    public async Task RunAsync_TransientSendFailure_MarksRetryAndThrowsForHangfireRetry()
    {
        await using var db = CreateContext();
        var (company, category) = await SeedCompanyAsync(db);
        var accepted = await AddMemberAsync(db, company.Id, category.Id, "6911110001");
        var transient = await AddMemberAsync(db, company.Id, category.Id, "6911110002");
        var campaign = await AddSmsCampaignAsync(db, company.Id);

        var sms = new FakeSmsSender();
        sms.BulkOutcomes[transient.MobileNumber] = SmsBulkOutcome.SendFailed;
        var job = new CampaignSmsJob(db, sms, new FakeSmsBalanceChecker(), NullLogger<CampaignSmsJob>.Instance);

        // A transient failure must throw so Hangfire retries rather than finalizing "Sent".
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => job.RunAsync(campaign.Id, [accepted.Id, transient.Id]));

        var transientLog = await db.NotificationLogs.SingleAsync(n => n.MemberId == transient.Id);
        Assert.Equal("Retry", transientLog.Status);   // non-terminal — eligible for re-attempt

        var updated = await db.Campaigns.FirstAsync(c => c.Id == campaign.Id);
        Assert.NotEqual("Sent", updated.Status);      // never a false "Sent" while retries remain
        Assert.Null(updated.SentAt);
    }

    [Fact]
    public async Task RunAsync_UnknownOutcome_IsTerminal_NotRetriedOrResent()
    {
        await using var db = CreateContext();
        var (company, category) = await SeedCompanyAsync(db);
        var accepted = await AddMemberAsync(db, company.Id, category.Id, "6911110001");
        var ambiguous = await AddMemberAsync(db, company.Id, category.Id, "6911110002");
        var campaign = await AddSmsCampaignAsync(db, company.Id);

        var sms1 = new FakeSmsSender();
        sms1.BulkOutcomes[ambiguous.MobileNumber] = SmsBulkOutcome.Unknown;
        var job1 = new CampaignSmsJob(db, sms1, new FakeSmsBalanceChecker(), NullLogger<CampaignSmsJob>.Instance);

        // Must NOT throw: a Hangfire retry could deliver (and charge for) the SMS twice.
        await job1.RunAsync(campaign.Id, [accepted.Id, ambiguous.Id]);

        var log = await db.NotificationLogs.SingleAsync(n => n.MemberId == ambiguous.Id);
        Assert.Equal("Unknown", log.Status);
        Assert.Null(log.SentAt);

        var updated = await db.Campaigns.FirstAsync(c => c.Id == campaign.Id);
        Assert.Equal("Sent", updated.Status);
        Assert.Equal(1, updated.AcceptedCount);
        Assert.Equal(1, updated.SendFailedCount);

        // A later re-run (e.g. orphan recovery) must not resend to the ambiguous recipient.
        var sms2 = new FakeSmsSender();
        var job2 = new CampaignSmsJob(db, sms2, new FakeSmsBalanceChecker(), NullLogger<CampaignSmsJob>.Instance);
        await job2.RunAsync(campaign.Id, [accepted.Id, ambiguous.Id]);
        Assert.Empty(sms2.Sent);
    }

    [Fact]
    public async Task RunAsync_RetryRecipient_IsReattemptedAndSucceedsOnNextRun()
    {
        await using var db = CreateContext();
        var (company, category) = await SeedCompanyAsync(db);
        var accepted = await AddMemberAsync(db, company.Id, category.Id, "6911110001");
        var transient = await AddMemberAsync(db, company.Id, category.Id, "6911110002");
        var campaign = await AddSmsCampaignAsync(db, company.Id);

        // First run: one recipient fails transiently → Retry row + throw.
        var sms1 = new FakeSmsSender();
        sms1.BulkOutcomes[transient.MobileNumber] = SmsBulkOutcome.SendFailed;
        var job1 = new CampaignSmsJob(db, sms1, new FakeSmsBalanceChecker(), NullLogger<CampaignSmsJob>.Instance);
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => job1.RunAsync(campaign.Id, [accepted.Id, transient.Id]));

        // Second run: provider recovers. Only the Retry recipient is re-attempted; the already
        // accepted recipient is skipped (no duplicate send).
        var sms2 = new FakeSmsSender();
        var job2 = new CampaignSmsJob(db, sms2, new FakeSmsBalanceChecker(), NullLogger<CampaignSmsJob>.Instance);
        await job2.RunAsync(campaign.Id, [accepted.Id, transient.Id]);

        Assert.DoesNotContain(sms2.Sent, s => s.Mobile == accepted.MobileNumber);
        Assert.Contains(sms2.Sent, s => s.Mobile == transient.MobileNumber);

        var logs = await db.NotificationLogs.Where(n => n.CampaignId == campaign.Id).ToListAsync();
        Assert.Equal(2, logs.Count);                  // Retry row reused, not duplicated
        Assert.All(logs, l => Assert.Equal("Sent", l.Status));

        var updated = await db.Campaigns.FirstAsync(c => c.Id == campaign.Id);
        Assert.Equal("Sent", updated.Status);
        Assert.NotNull(updated.SentAt);
    }

    [Fact]
    public async Task RunAsync_PreflightFails_MarksCampaignFailedAndSendsNothing()
    {
        await using var db = CreateContext();
        var (company, category) = await SeedCompanyAsync(db);
        var member = await AddMemberAsync(db, company.Id, category.Id, "6911110001");
        var campaign = await AddSmsCampaignAsync(db, company.Id);

        var sms = new FakeSmsSender();
        var failedPreflight = new FakeSmsBalanceChecker(
            new SmsBalanceResult(false, 0m, SmsPreflightError.CredentialsOrIp, "IP not whitelisted"));
        var job = new CampaignSmsJob(db, sms, failedPreflight, NullLogger<CampaignSmsJob>.Instance);

        await job.RunAsync(campaign.Id, [member.Id]);

        Assert.Empty(sms.Sent);
        Assert.Empty(await db.NotificationLogs.Where(n => n.CampaignId == campaign.Id).ToListAsync());
        var updated = await db.Campaigns.FirstAsync(c => c.Id == campaign.Id);
        Assert.Equal("Failed", updated.Status);
        Assert.True(updated.PreflightFailed);
        Assert.Equal(SmsPreflightError.CredentialsOrIp.ToString(), updated.PreflightReason);
        Assert.Equal("IP not whitelisted", updated.PreflightMessage);
    }

    [Fact]
    public async Task RunAsync_PreflightTransientOutage_ThrowsForHangfireRetry_AndDoesNotFail()
    {
        await using var db = CreateContext();
        var (company, category) = await SeedCompanyAsync(db);
        var member = await AddMemberAsync(db, company.Id, category.Id, "6911110001");
        var campaign = await AddSmsCampaignAsync(db, company.Id);

        var sms = new FakeSmsSender();
        var transientPreflight = new FakeSmsBalanceChecker(
            new SmsBalanceResult(false, 0m, SmsPreflightError.ProviderError, "Provider timeout"));
        var job = new CampaignSmsJob(db, sms, transientPreflight, NullLogger<CampaignSmsJob>.Instance);

        // A transient provider outage must throw so Hangfire retries — not permanently fail.
        await Assert.ThrowsAsync<InvalidOperationException>(() => job.RunAsync(campaign.Id, [member.Id]));

        Assert.Empty(sms.Sent);
        var updated = await db.Campaigns.FirstAsync(c => c.Id == campaign.Id);
        Assert.NotEqual("Failed", updated.Status);
        Assert.Null(updated.SentAt);
    }

    [Fact]
    public async Task RunAsync_Resume_SkipsAlreadyProcessedRecipients()
    {
        await using var db = CreateContext();
        var (company, category) = await SeedCompanyAsync(db);
        var already = await AddMemberAsync(db, company.Id, category.Id, "6911110001");
        var pending = await AddMemberAsync(db, company.Id, category.Id, "6911110002");
        var campaign = await AddSmsCampaignAsync(db, company.Id);

        // Simulate a prior partial run: 'already' has a Sent log and the counter reflects it.
        db.NotificationLogs.Add(new NotificationLog
        {
            MemberId = already.Id,
            CampaignId = campaign.Id,
            Channel = "Sms",
            Recipient = already.MobileNumber,
            Status = "Sent",
            SentAt = DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow
        });
        campaign.AcceptedCount = 1;
        await db.SaveChangesAsync();

        var sms = new FakeSmsSender();
        var job = new CampaignSmsJob(db, sms, new FakeSmsBalanceChecker(), NullLogger<CampaignSmsJob>.Instance);

        await job.RunAsync(campaign.Id, [already.Id, pending.Id]);

        // Only the pending member should have been contacted this run.
        Assert.Single(sms.Sent);
        Assert.Equal(pending.MobileNumber, sms.Sent[0].Mobile);

        var logs = await db.NotificationLogs.Where(n => n.CampaignId == campaign.Id).ToListAsync();
        Assert.Equal(2, logs.Count);

        var updated = await db.Campaigns.FirstAsync(c => c.Id == campaign.Id);
        Assert.Equal("Sent", updated.Status);
        Assert.Equal(2, updated.AcceptedCount); // seeded 1 + 1 new
    }

    [Fact]
    public async Task RunAsync_AllRejected_MarksCampaignFailed()
    {
        await using var db = CreateContext();
        var (company, category) = await SeedCompanyAsync(db);
        var member = await AddMemberAsync(db, company.Id, category.Id, "6911110001");
        var campaign = await AddSmsCampaignAsync(db, company.Id);

        var sms = new FakeSmsSender();
        sms.BulkOutcomes[member.MobileNumber] = SmsBulkOutcome.Rejected;
        var job = new CampaignSmsJob(db, sms, new FakeSmsBalanceChecker(), NullLogger<CampaignSmsJob>.Instance);

        await job.RunAsync(campaign.Id, [member.Id]);

        var updated = await db.Campaigns.FirstAsync(c => c.Id == campaign.Id);
        Assert.Equal("Failed", updated.Status);
        Assert.Equal(0, updated.AcceptedCount);
        Assert.Equal(1, updated.RejectedCount);
    }

    [Fact]
    public async Task RunAsync_OptedOutRecipient_IsExcludedFromSend()
    {
        await using var db = CreateContext();
        var (company, category) = await SeedCompanyAsync(db);
        var optedIn = await AddMemberAsync(db, company.Id, category.Id, "6911110001");
        var optedOut = await AddMemberAsync(db, company.Id, category.Id, "6911110002");
        optedOut.ConsentSms = false;
        await db.SaveChangesAsync();
        var campaign = await AddSmsCampaignAsync(db, company.Id);

        var sms = new FakeSmsSender();
        var job = new CampaignSmsJob(db, sms, new FakeSmsBalanceChecker(), NullLogger<CampaignSmsJob>.Instance);

        await job.RunAsync(campaign.Id, [optedIn.Id, optedOut.Id]);

        Assert.DoesNotContain(sms.Sent, s => s.Mobile == optedOut.MobileNumber);
        Assert.Contains(sms.Sent, s => s.Mobile == optedIn.MobileNumber);

        var logs = await db.NotificationLogs.Where(n => n.CampaignId == campaign.Id).ToListAsync();
        Assert.DoesNotContain(logs, n => n.MemberId == optedOut.Id);

        var updated = await db.Campaigns.FirstAsync(c => c.Id == campaign.Id);
        Assert.Equal(1, updated.AcceptedCount);
    }

    [Fact]
    public async Task RunAsync_CrashAfterProviderSubmit_LeavesPendingRows_NotResentOnRetry()
    {
        await using var db = CreateContext();
        var (company, category) = await SeedCompanyAsync(db);
        var m1 = await AddMemberAsync(db, company.Id, category.Id, "6911110001");
        var m2 = await AddMemberAsync(db, company.Id, category.Id, "6911110002");
        var campaign = await AddSmsCampaignAsync(db, company.Id);

        // First run: provider accepts the batch, then the process crashes before outcomes
        // are recorded. The pre-persisted Pending rows are the only durable trace.
        var crashing = new FakeSmsSender { ThrowAfterSubmit = true };
        var job1 = new CampaignSmsJob(db, crashing, new FakeSmsBalanceChecker(), NullLogger<CampaignSmsJob>.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(() => job1.RunAsync(campaign.Id, [m1.Id, m2.Id]));

        var afterCrash = await db.NotificationLogs.Where(n => n.CampaignId == campaign.Id).ToListAsync();
        Assert.Equal(2, afterCrash.Count);
        Assert.All(afterCrash, l => Assert.Equal("Pending", l.Status));
        Assert.Equal(2, crashing.Sent.Count); // provider already received both

        // Retry: a fresh sender must NOT resend the recipients that already have durable
        // (Pending) rows. They are reconciled to Unknown and left alone.
        var retrySender = new FakeSmsSender();
        var job2 = new CampaignSmsJob(db, retrySender, new FakeSmsBalanceChecker(), NullLogger<CampaignSmsJob>.Instance);

        await job2.RunAsync(campaign.Id, [m1.Id, m2.Id]);

        Assert.Empty(retrySender.Sent); // never double-sent

        var finalLogs = await db.NotificationLogs.Where(n => n.CampaignId == campaign.Id).ToListAsync();
        Assert.Equal(2, finalLogs.Count);
        Assert.All(finalLogs, l => Assert.Equal("Unknown", l.Status));
    }

    [Fact]
    public async Task RunAsync_OrphanedPendingRow_IsReconciledToUnknown()
    {
        await using var db = CreateContext();
        var (company, category) = await SeedCompanyAsync(db);
        var stale = await AddMemberAsync(db, company.Id, category.Id, "6911110001");
        var fresh = await AddMemberAsync(db, company.Id, category.Id, "6911110002");
        var campaign = await AddSmsCampaignAsync(db, company.Id);

        // A Pending row left behind by a crashed prior run.
        db.NotificationLogs.Add(new NotificationLog
        {
            MemberId = stale.Id,
            CampaignId = campaign.Id,
            Channel = "Sms",
            Recipient = stale.MobileNumber,
            Status = "Pending",
            CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        var sms = new FakeSmsSender();
        var job = new CampaignSmsJob(db, sms, new FakeSmsBalanceChecker(), NullLogger<CampaignSmsJob>.Instance);

        await job.RunAsync(campaign.Id, [stale.Id, fresh.Id]);

        // Stale recipient is never resent; only the fresh one is contacted.
        Assert.Single(sms.Sent);
        Assert.Equal(fresh.MobileNumber, sms.Sent[0].Mobile);

        var staleLog = await db.NotificationLogs.SingleAsync(n => n.MemberId == stale.Id);
        Assert.Equal("Unknown", staleLog.Status);

        var freshLog = await db.NotificationLogs.SingleAsync(n => n.MemberId == fresh.Id);
        Assert.Equal("Sent", freshLog.Status);
    }

    // ── Helpers ────────────────────────────────────────────────────────────────

    private static async Task<(Company company, MemberCategory category)> SeedCompanyAsync(AppDbContext db)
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

        var category = new MemberCategory
        {
            CompanyId = company.Id,
            Name = "Silver",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        db.MemberCategories.Add(category);
        await db.SaveChangesAsync();

        return (company, category);
    }

    private static async Task<Member> AddMemberAsync(AppDbContext db, int companyId, int categoryId, string mobile)
    {
        var member = new Member
        {
            CompanyId = companyId,
            MobileNumber = mobile,
            ConsentSms = true,
            IsActive = true,
            CategoryId = categoryId,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        db.Members.Add(member);
        await db.SaveChangesAsync();
        return member;
    }

    private static async Task<Campaign> AddSmsCampaignAsync(AppDbContext db, int companyId)
    {
        var campaign = new Campaign
        {
            CompanyId = companyId,
            Name = "SMS blast",
            Channel = "Sms",
            Kind = Campaign.KindAnnouncement,
            Content = "Hello",
            Status = "Queued",
            CreatedAt = DateTime.UtcNow
        };
        db.Campaigns.Add(campaign);
        await db.SaveChangesAsync();
        return campaign;
    }

    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }
}
