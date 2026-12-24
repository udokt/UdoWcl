using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using UdoWcl.ApiService.Services;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.Tests;

public class RedemptionNotificationServiceTests
{
    private const int CompanyId = 1;
    private const int GoldTierId = 10;
    private const int SilverTierId = 11;

    [Fact]
    public async Task Notify_TieredReward_EmailsOnlyThatTiersRecipients()
    {
        await using var db = await SeedAsync();
        var sender = new RecordingEmailSender();
        var svc = new RedemptionNotificationService(db, sender, NullLogger<RedemptionNotificationService>.Instance);

        await svc.NotifyTierRedemptionConfirmedAsync(
            Confirmation(), Reward(GoldTierId), redemptionId: 42, couponCode: "U-ABCD1234");

        Assert.Equal(["a@partner.gr", "b@ops.gr"], sender.Sent.Select(m => m.To).Order().ToArray());
        Assert.All(sender.Sent, m =>
        {
            Assert.Contains("Gift <Box>", m.Subject);
            Assert.Contains("U-ABCD1234", m.HtmlBody);
            Assert.Contains("Gold", m.HtmlBody);
            Assert.Contains("Gift &lt;Box&gt;", m.HtmlBody);
            Assert.Contains("Κεντρικό", m.HtmlBody);
            Assert.Contains("Κατάστημα εγγραφής", m.HtmlBody);
            Assert.DoesNotContain("6912345678", m.HtmlBody);
        });
    }

    [Fact]
    public async Task Notify_RewardForAllTiers_SendsNothing()
    {
        await using var db = await SeedAsync();
        var sender = new RecordingEmailSender();
        var svc = new RedemptionNotificationService(db, sender, NullLogger<RedemptionNotificationService>.Instance);

        await svc.NotifyTierRedemptionConfirmedAsync(Confirmation(), Reward(null), 42, "U-X");

        Assert.Empty(sender.Sent);
        Assert.Equal(0, sender.BatchCalls);
    }

    [Fact]
    public async Task Notify_TierWithoutRecipients_SendsNothing()
    {
        await using var db = await SeedAsync();
        var sender = new RecordingEmailSender();
        var svc = new RedemptionNotificationService(db, sender, NullLogger<RedemptionNotificationService>.Instance);

        await svc.NotifyTierRedemptionConfirmedAsync(Confirmation(), Reward(99), 42, "U-X");

        Assert.Equal(0, sender.BatchCalls);
    }

    [Fact]
    public async Task Notify_SenderThrows_DoesNotPropagate()
    {
        await using var db = await SeedAsync();
        var svc = new RedemptionNotificationService(db, new ThrowingEmailSender(),
            NullLogger<RedemptionNotificationService>.Instance);

        var ex = await Record.ExceptionAsync(() =>
            svc.NotifyTierRedemptionConfirmedAsync(Confirmation(), Reward(GoldTierId), 42, "U-X"));

        Assert.Null(ex);
    }

    private static RedemptionConfirmation Confirmation() => new()
    {
        CompanyId = CompanyId,
        MemberId = 5,
        RewardTypeId = 7,
        MobileNumber = "6912345678",
        MemberFirstName = "Maria",
        MemberLastName = "Papa",
        Status = "Confirmed",
        ConfirmedAt = DateTime.UtcNow
    };

    private static RewardType Reward(int? tierId) => new()
    {
        Id = 7,
        CompanyId = CompanyId,
        Name = "Gift <Box>",
        PointsCost = 500,
        RewardKind = "Coupon",
        MemberCategoryId = tierId
    };

    private static async Task<AppDbContext> SeedAsync()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        db.MemberCategories.AddRange(
            new MemberCategory { Id = GoldTierId, CompanyId = CompanyId, Name = "Gold" },
            new MemberCategory { Id = SilverTierId, CompanyId = CompanyId, Name = "Silver" });
        db.Stores.Add(new Store
        {
            Id = 3,
            CompanyId = CompanyId,
            BusinessName = "Κεντρικό",
            VatNumber = "1",
            ZipCode = "1",
            Address = "1",
            City = "1",
            Region = "1",
            Phone = "1",
            Email = "s@x.gr"
        });
        db.Members.Add(new Member
        {
            Id = 5,
            CompanyId = CompanyId,
            MobileNumber = "6912345678",
            RegStoreId = 3,
            IsActive = true
        });
        db.TierNotificationRecipients.AddRange(
            new TierNotificationRecipient { CompanyId = CompanyId, MemberCategoryId = GoldTierId, Email = "a@partner.gr", Name = "Partner" },
            new TierNotificationRecipient { CompanyId = CompanyId, MemberCategoryId = GoldTierId, Email = "b@ops.gr" },
            new TierNotificationRecipient { CompanyId = CompanyId, MemberCategoryId = SilverTierId, Email = "silver@ops.gr" },
            new TierNotificationRecipient { CompanyId = 2, MemberCategoryId = GoldTierId, Email = "other@company.gr" });
        await db.SaveChangesAsync();
        return db;
    }

    private sealed class RecordingEmailSender : IEmailSender
    {
        public List<BulkEmailMessage> Sent { get; } = [];
        public int BatchCalls { get; private set; }

        public Task SendAsync(string to, string subject, string htmlBody)
        {
            Sent.Add(new BulkEmailMessage(to, subject, htmlBody));
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<BulkEmailResult>> SendBatchAsync(IEnumerable<BulkEmailMessage> messages, CancellationToken ct = default)
        {
            BatchCalls++;
            var list = messages.ToList();
            Sent.AddRange(list);
            return Task.FromResult<IReadOnlyList<BulkEmailResult>>(
                list.Select(m => new BulkEmailResult(m.To, true, null)).ToList());
        }
    }

    private sealed class ThrowingEmailSender : IEmailSender
    {
        public Task SendAsync(string to, string subject, string htmlBody) =>
            throw new InvalidOperationException("SMTP down");

        public Task<IReadOnlyList<BulkEmailResult>> SendBatchAsync(IEnumerable<BulkEmailMessage> messages, CancellationToken ct = default) =>
            throw new InvalidOperationException("SMTP down");
    }
}
