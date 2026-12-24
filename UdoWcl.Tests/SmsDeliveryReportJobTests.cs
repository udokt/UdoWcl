using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using UdoWcl.ApiService.Jobs;
using UdoWcl.ApiService.Services;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.Tests;

public class SmsDeliveryReportJobTests
{
    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    [Fact]
    public async Task RunAsync_BackfillsProviderMessageId_AndStillUpdatesDeliveryReports()
    {
        await using var db = CreateContext();
        var sentAt = new DateTime(2026, 9, 25, 12, 29, 47, DateTimeKind.Utc);

        var company = new Company { Name = "Demo", VatNumber = "094138086", Email = "a@x", Phone = "2100000000" };
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        var member = new Member { CompanyId = company.Id, MobileNumber = "6985592353" };
        var reward = new RewardType { CompanyId = company.Id, Name = "Umbrella", PointsCost = 2000, RewardKind = "Coupon" };
        db.Members.Add(member);
        db.RewardTypes.Add(reward);
        await db.SaveChangesAsync();

        db.OtpRequests.AddRange(
            new OtpRequest
            {
                MobileNumber = member.MobileNumber,
                OtpCode = "111111",
                Purpose = "RedemptionConfirm",
                ProviderMessageId = "older-sms",
                CreatedAt = sentAt.AddMinutes(-5)
            },
            new OtpRequest
            {
                MobileNumber = member.MobileNumber,
                OtpCode = "222222",
                Purpose = "RedemptionConfirm",
                ProviderMessageId = "matching-sms",
                CreatedAt = sentAt.AddSeconds(-2)
            },
            new OtpRequest
            {
                MobileNumber = member.MobileNumber,
                OtpCode = "333333",
                Purpose = "MemberLogin",
                ProviderMessageId = "wrong-purpose",
                CreatedAt = sentAt
            });

        var pending = new RedemptionConfirmation
        {
            CompanyId = company.Id,
            MemberId = member.Id,
            RewardTypeId = reward.Id,
            MobileNumber = member.MobileNumber,
            PointsBefore = 9065,
            SmsSentAt = sentAt,
            Status = "Pending"
        };
        var alreadyFilled = new RedemptionConfirmation
        {
            CompanyId = company.Id,
            MemberId = member.Id,
            RewardTypeId = reward.Id,
            MobileNumber = member.MobileNumber,
            PointsBefore = 100,
            SmsSentAt = sentAt,
            Status = "Confirmed",
            ProviderMessageId = "keep-me"
        };
        db.RedemptionConfirmations.AddRange(pending, alreadyFilled);

        db.NotificationLogs.Add(new NotificationLog
        {
            MemberId = member.Id,
            Channel = "Sms",
            Recipient = member.MobileNumber,
            Status = "Sent",
            ProviderMessageId = "campaign-sms"
        });
        await db.SaveChangesAsync();

        var sms = new StubSmsSender([new SmsDeliveryReport("campaign-sms", "d")]);
        var job = new SmsDeliveryReportJob(db, sms, NullLogger<SmsDeliveryReportJob>.Instance);

        await job.RunAsync();

        var persistedPending = await db.RedemptionConfirmations.AsNoTracking().SingleAsync(c => c.Id == pending.Id);
        var persistedFilled = await db.RedemptionConfirmations.AsNoTracking().SingleAsync(c => c.Id == alreadyFilled.Id);
        var log = await db.NotificationLogs.AsNoTracking().SingleAsync();

        Assert.Equal("matching-sms", persistedPending.ProviderMessageId);
        Assert.Equal("keep-me", persistedFilled.ProviderMessageId);
        Assert.Equal("Delivered", log.DeliveryStatus);
        Assert.NotNull(log.DeliveredAt);
        Assert.Equal(1, sms.PollCount);
    }

    [Fact]
    public async Task RunAsync_Backfills_WhenNoDeliveryReportsChanged()
    {
        await using var db = CreateContext();
        var sentAt = DateTime.UtcNow;

        var company = new Company { Name = "Demo", VatNumber = "094138086", Email = "a@x", Phone = "2100000000" };
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        var member = new Member { CompanyId = company.Id, MobileNumber = "6985592353" };
        var reward = new RewardType { CompanyId = company.Id, Name = "Umbrella", PointsCost = 2000, RewardKind = "Coupon" };
        db.Members.Add(member);
        db.RewardTypes.Add(reward);
        await db.SaveChangesAsync();

        db.OtpRequests.Add(new OtpRequest
        {
            MobileNumber = member.MobileNumber,
            OtpCode = "222222",
            Purpose = "RedemptionConfirm",
            ProviderMessageId = "quiet-cycle-sms",
            CreatedAt = sentAt.AddSeconds(-1)
        });
        var confirmation = new RedemptionConfirmation
        {
            CompanyId = company.Id,
            MemberId = member.Id,
            RewardTypeId = reward.Id,
            MobileNumber = member.MobileNumber,
            SmsSentAt = sentAt,
            Status = "Confirmed"
        };
        db.RedemptionConfirmations.Add(confirmation);
        await db.SaveChangesAsync();

        var job = new SmsDeliveryReportJob(db, new StubSmsSender([]), NullLogger<SmsDeliveryReportJob>.Instance);

        await job.RunAsync();

        var persisted = await db.RedemptionConfirmations.AsNoTracking().SingleAsync();
        Assert.Equal("quiet-cycle-sms", persisted.ProviderMessageId);
    }

    private sealed class StubSmsSender(IReadOnlyList<SmsDeliveryReport> reports) : ISmsSender
    {
        public int PollCount { get; private set; }

        public Task<bool> SendAsync(string toMobileNumber, string message) => Task.FromResult(true);

        public Task<(bool success, string? smsId)> SendTrackedAsync(string toMobileNumber, string message) =>
            Task.FromResult((true, (string?)"stub-sms"));

        public Task<IReadOnlyList<SmsBulkResult>> SendBulkAsync(IEnumerable<string> toMobileNumbers, string message) =>
            Task.FromResult<IReadOnlyList<SmsBulkResult>>([]);

        public Task<IReadOnlyList<SmsDeliveryReport>> GetChangedDeliveryReportsAsync()
        {
            PollCount++;
            return Task.FromResult(reports);
        }
    }
}
