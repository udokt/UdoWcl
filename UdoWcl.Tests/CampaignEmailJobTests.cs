using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using UdoWcl.ApiService.Jobs;
using UdoWcl.ApiService.Services;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.Tests;

public class CampaignEmailJobTests
{
    [Fact]
    public async Task RunAsync_WritesMemberSnapshotOnEmailLogs()
    {
        await using var db = CreateContext();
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

        var store = new Store
        {
            CompanyId = company.Id,
            BusinessName = "Store",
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

        var category = new MemberCategory
        {
            CompanyId = company.Id,
            Name = "Silver",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        db.MemberCategories.Add(category);
        await db.SaveChangesAsync();

        var lastReceipt = DateTime.SpecifyKind(DateTime.UtcNow.AddDays(-3), DateTimeKind.Utc);
        var member = new Member
        {
            CompanyId = company.Id,
            MobileNumber = "6911110099",
            Email = "member@test.local",
            ConsentEmail = true,
            ConsentSms = true,
            IsActive = true,
            CategoryId = category.Id,
            TotalUsablePoints = 55,
            LifeTimePoints = 200,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        db.Members.Add(member);
        await db.SaveChangesAsync();

        db.Receipts.Add(new Receipt
        {
            Id = $"R-{member.Id}-1",
            MemberId = member.Id,
            StoreId = store.Id,
            TaxMachineSerial = $"TM-{store.Id}",
            TotalValue = 25,
            ReceiptDateTime = lastReceipt,
            CreatedAt = lastReceipt
        });

        var campaign = new Campaign
        {
            CompanyId = company.Id,
            Name = "Email promo",
            Channel = "Email",
            Kind = Campaign.KindOffer,
            Subject = "Hi",
            Content = "Body",
            Status = "Queued",
            CreatedAt = DateTime.UtcNow
        };
        db.Campaigns.Add(campaign);
        await db.SaveChangesAsync();

        var job = new CampaignEmailJob(
            db,
            new FakeEmailSender(),
            Options.Create(new EmailSettings { BatchSize = 10 }),
            NullLogger<CampaignEmailJob>.Instance);

        await job.RunAsync(campaign.Id, [member.Id]);

        var log = Assert.Single(await db.NotificationLogs.Where(n => n.CampaignId == campaign.Id).ToListAsync());
        Assert.Equal("Sent", log.Status);
        Assert.NotNull(log.SnapshotAt);
        Assert.Equal(1, log.SnapshotReceiptCount);
        Assert.Equal(25m, log.SnapshotTotalSpend);
        Assert.Equal(lastReceipt, log.SnapshotLastReceiptAt);
        Assert.Equal(55, log.SnapshotUsablePoints);
        Assert.Equal(200, log.SnapshotLifetimePoints);
        Assert.Equal(category.Id, log.SnapshotCategoryId);
        Assert.Equal("Silver", log.SnapshotCategoryName);
        Assert.True(log.SnapshotConsentSms);
        Assert.True(log.SnapshotConsentEmail);
        Assert.False(log.SnapshotConsentViber);
    }

    [Fact]
    public async Task RunAsync_AbortedWhenCampaignCancelled()
    {
        await using var db = CreateContext();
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

        var member = new Member
        {
            CompanyId = company.Id,
            MobileNumber = "6911110088",
            Email = "skip@test.local",
            ConsentEmail = true,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        db.Members.Add(member);

        var campaign = new Campaign
        {
            CompanyId = company.Id,
            Name = "Cancelled email",
            Channel = "Email",
            Kind = Campaign.KindAnnouncement,
            Subject = "Hi",
            Content = "Body",
            Status = "Cancelled",
            CreatedAt = DateTime.UtcNow
        };
        db.Campaigns.Add(campaign);
        await db.SaveChangesAsync();

        var job = new CampaignEmailJob(
            db,
            new FakeEmailSender(),
            Options.Create(new EmailSettings { BatchSize = 10 }),
            NullLogger<CampaignEmailJob>.Instance);

        await job.RunAsync(campaign.Id, [member.Id]);

        Assert.False(await db.NotificationLogs.AnyAsync(n => n.CampaignId == campaign.Id));
        Assert.Equal("Cancelled", (await db.Campaigns.FirstAsync(c => c.Id == campaign.Id)).Status);
    }

    [Fact]
    public async Task RunAsync_DoesNotMarkCancelledCampaignSent()
    {
        await using var db = CreateContext();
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

        var member = new Member
        {
            CompanyId = company.Id,
            MobileNumber = "6911110077",
            Email = "keep@test.local",
            ConsentEmail = true,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        db.Members.Add(member);

        var campaign = new Campaign
        {
            CompanyId = company.Id,
            Name = "Mid cancel",
            Channel = "Email",
            Kind = Campaign.KindAnnouncement,
            Subject = "Hi",
            Content = "Body",
            Status = "Queued",
            CreatedAt = DateTime.UtcNow
        };
        db.Campaigns.Add(campaign);
        await db.SaveChangesAsync();

        var sender = new CancellingEmailSender(db, campaign.Id);
        var job = new CampaignEmailJob(
            db,
            sender,
            Options.Create(new EmailSettings { BatchSize = 1 }),
            NullLogger<CampaignEmailJob>.Instance);

        await job.RunAsync(campaign.Id, [member.Id]);

        Assert.Equal("Cancelled", (await db.Campaigns.FirstAsync(c => c.Id == campaign.Id)).Status);
    }

    [Fact]
    public async Task RunAsync_MemberWhoWithdrewEmailConsentAfterQueueing_IsNotEmailed()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        var keep = await AddMemberAsync(db, company.Id, "keep@test.local");
        var withdrew = await AddMemberAsync(db, company.Id, "gone@test.local");
        var campaign = await AddEmailCampaignAsync(db, company.Id);

        // Consent revoked between dispatch (IDs queued) and the job running.
        withdrew.ConsentEmail = false;
        await db.SaveChangesAsync();

        var sender = new CapturingEmailSender();
        await CreateJob(db, sender).RunAsync(campaign.Id, [keep.Id, withdrew.Id]);

        Assert.Equal(["keep@test.local"], sender.Sent.Select(m => m.To));
        Assert.False(await db.NotificationLogs.AnyAsync(n => n.MemberId == withdrew.Id));
    }

    [Fact]
    public async Task RunAsync_Resume_DoesNotResendSent_AndStalePendingBecomesUnknown()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        var alreadySent = await AddMemberAsync(db, company.Id, "a@test.local");
        var crashed = await AddMemberAsync(db, company.Id, "b@test.local");
        var fresh = await AddMemberAsync(db, company.Id, "c@test.local");
        var campaign = await AddEmailCampaignAsync(db, company.Id);
        campaign.Status = "Sending";
        campaign.AcceptedCount = 1;

        db.NotificationLogs.AddRange(
            new NotificationLog { MemberId = alreadySent.Id, CampaignId = campaign.Id, Channel = "Email", Recipient = "a@test.local", Status = "Sent", CreatedAt = DateTime.UtcNow, SentAt = DateTime.UtcNow },
            // Handed to SMTP before a crash; outcome never recorded.
            new NotificationLog { MemberId = crashed.Id, CampaignId = campaign.Id, Channel = "Email", Recipient = "b@test.local", Status = "Pending", CreatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();

        var sender = new CapturingEmailSender();
        await CreateJob(db, sender).RunAsync(campaign.Id, [alreadySent.Id, crashed.Id, fresh.Id]);

        Assert.Equal(["c@test.local"], sender.Sent.Select(m => m.To));

        var crashedLog = await db.NotificationLogs.SingleAsync(n => n.MemberId == crashed.Id);
        Assert.Equal("Unknown", crashedLog.Status);
        Assert.Equal(1, await db.NotificationLogs.CountAsync(n => n.MemberId == alreadySent.Id));

        var updated = await db.Campaigns.FirstAsync(c => c.Id == campaign.Id);
        Assert.Equal("Sent", updated.Status);
        Assert.Equal(2, updated.AcceptedCount);
        Assert.Equal(1, updated.SendFailedCount);
    }

    [Fact]
    public async Task RunAsync_LogsArePersistedAsPendingBeforeSmtpSubmit()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        var member = await AddMemberAsync(db, company.Id, "m@test.local");
        var campaign = await AddEmailCampaignAsync(db, company.Id);

        var sender = new CapturingEmailSender(db, campaign.Id);
        await CreateJob(db, sender).RunAsync(campaign.Id, [member.Id]);

        Assert.Equal(["Pending"], sender.StatusesSeenAtSubmit);
        Assert.Equal("Sent", (await db.NotificationLogs.SingleAsync(n => n.MemberId == member.Id)).Status);
    }

    [Fact]
    public async Task RunAsync_TwoMembersSharingAnAddress_AreEmailedOnce()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        var first = await AddMemberAsync(db, company.Id, "shared@test.local");
        var second = await AddMemberAsync(db, company.Id, "Shared@Test.local ");
        var campaign = await AddEmailCampaignAsync(db, company.Id);

        var sender = new CapturingEmailSender();
        await CreateJob(db, sender).RunAsync(campaign.Id, [first.Id, second.Id]);

        Assert.Single(sender.Sent);
        Assert.Equal("Sent", (await db.NotificationLogs.SingleAsync(n => n.MemberId == first.Id)).Status);
        var dup = await db.NotificationLogs.SingleAsync(n => n.MemberId == second.Id);
        Assert.Equal("Failed", dup.Status);
        Assert.Contains("Duplicate", dup.ErrorMessage);

        var updated = await db.Campaigns.FirstAsync(c => c.Id == campaign.Id);
        Assert.Equal(1, updated.AcceptedCount);
        Assert.Equal(1, updated.SendFailedCount);
    }

    [Fact]
    public async Task RunAsync_WithUnsubscribeLinks_AddsFooterAndOneClickUrl()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        var member = await AddMemberAsync(db, company.Id, "m@test.local");
        var campaign = await AddEmailCampaignAsync(db, company.Id, "<html><body><p>Offer</p></body></html>");

        var links = new UnsubscribeLinkService(UnsubscribeLinkServiceTests.Config("https://api.example.test/"));
        var sender = new CapturingEmailSender();
        await CreateJob(db, sender, links).RunAsync(campaign.Id, [member.Id]);

        var msg = Assert.Single(sender.Sent);
        Assert.NotNull(msg.UnsubscribeUrl);
        Assert.StartsWith("https://api.example.test/api/public/unsubscribe?t=", msg.UnsubscribeUrl);
        Assert.EndsWith("</body></html>", msg.HtmlBody);
        Assert.Contains("Διαγραφή από τη λίστα", msg.HtmlBody);

        var token = Uri.UnescapeDataString(msg.UnsubscribeUrl!.Split("?t=")[1]);
        Assert.True(links.TryValidateEmailToken(token, out var memberId));
        Assert.Equal(member.Id, memberId);

        // The stored log keeps the original campaign content, not the per-member link.
        Assert.Equal(campaign.Content, (await db.NotificationLogs.SingleAsync()).Body);
    }

    [Fact]
    public async Task RunAsync_WithoutUnsubscribeConfig_StillSends()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db);
        var member = await AddMemberAsync(db, company.Id, "m@test.local");
        var campaign = await AddEmailCampaignAsync(db, company.Id);

        var links = new UnsubscribeLinkService(UnsubscribeLinkServiceTests.Config(baseUrl: null));
        var sender = new CapturingEmailSender();
        await CreateJob(db, sender, links).RunAsync(campaign.Id, [member.Id]);

        var msg = Assert.Single(sender.Sent);
        Assert.Null(msg.UnsubscribeUrl);
        Assert.Equal(campaign.Content, msg.HtmlBody);
    }

    private static CampaignEmailJob CreateJob(AppDbContext db, IEmailSender sender, IUnsubscribeLinkService? links = null) =>
        new(db, sender, Options.Create(new EmailSettings { BatchSize = 10 }), NullLogger<CampaignEmailJob>.Instance, links);

    private static async Task<Company> AddCompanyAsync(AppDbContext db)
    {
        var company = new Company
        {
            Name = "Test Co", VatNumber = "123456789", Email = "co@test.local", Phone = "2100000000",
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };
        db.Companies.Add(company);
        await db.SaveChangesAsync();
        return company;
    }

    private static long _mobileSeq = 6911120000;

    private static async Task<Member> AddMemberAsync(AppDbContext db, int companyId, string email)
    {
        var member = new Member
        {
            CompanyId = companyId,
            MobileNumber = Interlocked.Increment(ref _mobileSeq).ToString(),
            Email = email,
            ConsentEmail = true,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        db.Members.Add(member);
        await db.SaveChangesAsync();
        return member;
    }

    private static async Task<Campaign> AddEmailCampaignAsync(AppDbContext db, int companyId, string content = "Body")
    {
        var campaign = new Campaign
        {
            CompanyId = companyId, Name = "Email", Channel = "Email", Kind = Campaign.KindAnnouncement,
            Subject = "Hi", Content = content, Status = "Queued", CreatedAt = DateTime.UtcNow
        };
        db.Campaigns.Add(campaign);
        await db.SaveChangesAsync();
        return campaign;
    }

    private sealed class CapturingEmailSender(AppDbContext? db = null, int campaignId = 0) : IEmailSender
    {
        public List<BulkEmailMessage> Sent { get; } = [];
        public List<string> StatusesSeenAtSubmit { get; } = [];

        public Task SendAsync(string to, string subject, string htmlBody) => Task.CompletedTask;

        public async Task<IReadOnlyList<BulkEmailResult>> SendBatchAsync(IEnumerable<BulkEmailMessage> messages, CancellationToken ct = default)
        {
            var list = messages.ToList();
            if (db is not null)
            {
                // Read through a fresh query so we see what was committed before the SMTP hand-off.
                StatusesSeenAtSubmit.AddRange(await db.NotificationLogs.AsNoTracking()
                    .Where(n => n.CampaignId == campaignId).Select(n => n.Status).ToListAsync(ct));
            }
            Sent.AddRange(list);
            return list.Select(m => new BulkEmailResult(m.To, true, null)).ToList();
        }
    }

    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private sealed class FakeEmailSender : IEmailSender
    {
        public Task SendAsync(string to, string subject, string htmlBody) => Task.CompletedTask;

        public Task<IReadOnlyList<BulkEmailResult>> SendBatchAsync(IEnumerable<BulkEmailMessage> messages, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<BulkEmailResult>>(
                messages.Select(m => new BulkEmailResult(m.To, true, null)).ToList());
    }

    private sealed class CancellingEmailSender(AppDbContext db, int campaignId) : IEmailSender
    {
        public Task SendAsync(string to, string subject, string htmlBody) => Task.CompletedTask;

        public async Task<IReadOnlyList<BulkEmailResult>> SendBatchAsync(IEnumerable<BulkEmailMessage> messages, CancellationToken ct = default)
        {
            var campaign = await db.Campaigns.FindAsync([campaignId], ct);
            if (campaign is not null)
            {
                campaign.Status = "Cancelled";
                await db.SaveChangesAsync(ct);
            }

            return messages.Select(m => new BulkEmailResult(m.To, true, null)).ToList();
        }
    }
}
