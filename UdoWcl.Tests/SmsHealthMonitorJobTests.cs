using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using UdoWcl.ApiService.Jobs;
using UdoWcl.ApiService.Services;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.Tests;

public class SmsHealthMonitorJobTests
{
    private const string Recipients = "k_tasiopoulos@hotmail.com;ops@udo.gr";
    private static readonly DateTime T0 = new(2026, 12, 9, 6, 0, 0, DateTimeKind.Utc);

    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private static SmsHealthMonitorJob CreateJob(
        AppDbContext db, StubBalanceChecker balance, RecordingEmailSender email,
        string emails = Recipients, decimal lowBalance = 0) =>
        new(db, balance, email,
            Options.Create(new AlertOptions { Emails = emails, SmsLowBalance = lowBalance }),
            NullLogger<SmsHealthMonitorJob>.Instance);

    private static void AddOtpSends(AppDbContext db, DateTime at, int count)
    {
        for (var i = 0; i < count; i++)
            db.OtpRequests.Add(new OtpRequest
            {
                MobileNumber = $"69000000{i:00}",
                OtpCode = "123456",
                Purpose = "MemberLogin",
                ExpiresAt = at.AddMinutes(5),
                CreatedAt = at.AddSeconds(i),
                ProviderMessageId = $"otp-{at.Ticks}-{i}"
            });
    }

    [Fact]
    public async Task NoRecipientsConfigured_MonitorIsDisabled()
    {
        await using var db = CreateContext();
        var balance = new StubBalanceChecker { Result = new SmsBalanceResult(false, 0m, SmsPreflightError.ProviderError, "HTTP 503") };
        var email = new RecordingEmailSender();

        await CreateJob(db, balance, email, emails: "").RunAtAsync(T0);
        await CreateJob(db, balance, email, emails: "").RunAtAsync(T0.AddHours(1));

        Assert.Equal(0, balance.CallCount);
        Assert.Empty(email.Sent);
        Assert.Empty(db.SystemAlertStates);
    }

    [Fact]
    public async Task ApiDown_EmailsBothRecipientsOnceAfterPersistence_ThenRecoveryOnce()
    {
        await using var db = CreateContext();
        var balance = new StubBalanceChecker { Result = new SmsBalanceResult(false, 0m, SmsPreflightError.ProviderError, "SMS provider HTTP 503") };
        var email = new RecordingEmailSender();

        await CreateJob(db, balance, email).RunAtAsync(T0);
        await CreateJob(db, balance, email).RunAtAsync(T0.AddMinutes(10));
        Assert.Empty(email.Sent); // a short blip must stay quiet

        await CreateJob(db, balance, email).RunAtAsync(T0.AddMinutes(20));
        Assert.Equal(2, email.Sent.Count);
        Assert.Equal(["k_tasiopoulos@hotmail.com", "ops@udo.gr"], email.Sent.Select(s => s.To));
        Assert.All(email.Sent, s => Assert.Contains("μη διαθέσιμο", s.Subject));
        Assert.Contains("HTTP 503", email.Sent[0].Body);

        await CreateJob(db, balance, email).RunAtAsync(T0.AddMinutes(30));
        await CreateJob(db, balance, email).RunAtAsync(T0.AddHours(2));
        Assert.Equal(2, email.Sent.Count); // no duplicates before the reminder interval

        balance.Result = new SmsBalanceResult(true, 4000m);
        await CreateJob(db, balance, email).RunAtAsync(T0.AddHours(3));
        Assert.Equal(4, email.Sent.Count);
        Assert.All(email.Sent.Skip(2), s => Assert.Contains("διαθέσιμο ξανά", s.Subject));

        await CreateJob(db, balance, email).RunAtAsync(T0.AddHours(4));
        Assert.Equal(4, email.Sent.Count);

        var state = await db.SystemAlertStates.AsNoTracking().SingleAsync(s => s.Key == SmsHealthKeys.Api);
        Assert.Null(state.ProblemSince);
        Assert.Null(state.AlertSentAt);
    }

    [Fact]
    public async Task ApiBlipShorterThanPersistence_NeverEmails()
    {
        await using var db = CreateContext();
        var balance = new StubBalanceChecker { Result = new SmsBalanceResult(false, 0m, SmsPreflightError.ProviderError, "HTTP 503") };
        var email = new RecordingEmailSender();

        await CreateJob(db, balance, email).RunAtAsync(T0);
        await CreateJob(db, balance, email).RunAtAsync(T0.AddMinutes(10));
        balance.Result = new SmsBalanceResult(true, 4000m);
        await CreateJob(db, balance, email).RunAtAsync(T0.AddMinutes(20));
        balance.Result = new SmsBalanceResult(false, 0m, SmsPreflightError.ProviderError, "HTTP 503");
        await CreateJob(db, balance, email).RunAtAsync(T0.AddMinutes(30));

        Assert.Empty(email.Sent);
    }

    [Fact]
    public async Task ApiDown_SendsReminderAfterSixHours()
    {
        await using var db = CreateContext();
        var balance = new StubBalanceChecker { Result = new SmsBalanceResult(false, 0m, SmsPreflightError.CredentialsOrIp, "Check your credentials") };
        var email = new RecordingEmailSender();

        await CreateJob(db, balance, email, emails: "a@x.gr").RunAtAsync(T0);
        await CreateJob(db, balance, email, emails: "a@x.gr").RunAtAsync(T0.AddMinutes(20));
        await CreateJob(db, balance, email, emails: "a@x.gr").RunAtAsync(T0.AddMinutes(20).AddHours(6));

        Assert.Equal(2, email.Sent.Count);
        Assert.StartsWith("Υπενθύμιση", email.Sent[1].Subject);
        Assert.Contains("IP whitelist", email.Sent[0].Body);
    }

    [Fact]
    public async Task EmailFailure_KeepsAlertPending_AndRetriesNextRun()
    {
        await using var db = CreateContext();
        var balance = new StubBalanceChecker { Result = new SmsBalanceResult(false, 0m, SmsPreflightError.ProviderError, "HTTP 503") };
        var email = new RecordingEmailSender { Fail = true };

        await CreateJob(db, balance, email, emails: "a@x.gr").RunAtAsync(T0);
        await CreateJob(db, balance, email, emails: "a@x.gr").RunAtAsync(T0.AddMinutes(20));
        var state = await db.SystemAlertStates.AsNoTracking().SingleAsync(s => s.Key == SmsHealthKeys.Api);
        Assert.Null(state.AlertSentAt);

        email.Fail = false;
        await CreateJob(db, balance, email, emails: "a@x.gr").RunAtAsync(T0.AddMinutes(30));
        Assert.Single(email.Sent);
    }

    [Fact]
    public async Task SentButNeverDelivered_RaisesDeliveryAlert_AndRecoversOnDeliveredReport()
    {
        await using var db = CreateContext();
        var balance = new StubBalanceChecker { Result = new SmsBalanceResult(true, 4068m) };
        var email = new RecordingEmailSender();

        await CreateJob(db, balance, email).RunAtAsync(T0); // monitoring starts

        AddOtpSends(db, T0.AddMinutes(5), 2);
        db.NotificationLogs.Add(new NotificationLog
        {
            MemberId = 1, Channel = "Sms", Recipient = "6900000099", Status = "Sent",
            ProviderMessageId = "campaign-1", SentAt = T0.AddMinutes(10)
        });
        await db.SaveChangesAsync();

        await CreateJob(db, balance, email).RunAtAsync(T0.AddMinutes(30));
        Assert.Empty(email.Sent); // still inside the 30-minute delivery grace

        await CreateJob(db, balance, email).RunAtAsync(T0.AddMinutes(45));
        Assert.Equal(2, email.Sent.Count);
        Assert.All(email.Sent, s => Assert.Contains("δεν παραδίδονται", s.Subject));
        Assert.Contains("3 SMS (1 καμπάνιας, 2 OTP)", email.Sent[0].Body);

        // Delivery-report poll receives a "d" report.
        var heartbeat = await db.SystemAlertStates.SingleAsync(s => s.Key == SmsHealthKeys.Delivery);
        heartbeat.LastHealthySignalAt = T0.AddMinutes(50);
        await db.SaveChangesAsync();

        await CreateJob(db, balance, email).RunAtAsync(T0.AddMinutes(55));
        Assert.Equal(4, email.Sent.Count);
        Assert.All(email.Sent.Skip(2), s => Assert.Contains("παραδίδονται ξανά", s.Subject));
    }

    [Fact]
    public async Task DeliveredReportAfterFirstSend_IsHealthy()
    {
        await using var db = CreateContext();
        var balance = new StubBalanceChecker { Result = new SmsBalanceResult(true, 4068m) };
        var email = new RecordingEmailSender();

        db.SystemAlertStates.Add(new SystemAlertState
        {
            Key = SmsHealthKeys.Delivery, CreatedAt = T0, LastHealthySignalAt = T0.AddMinutes(20)
        });
        AddOtpSends(db, T0.AddMinutes(10), 5);
        await db.SaveChangesAsync();

        await CreateJob(db, balance, email).RunAtAsync(T0.AddMinutes(60));

        Assert.Empty(email.Sent);
        var state = await db.SystemAlertStates.AsNoTracking().SingleAsync(s => s.Key == SmsHealthKeys.Delivery);
        Assert.Null(state.ProblemSince);
    }

    [Fact]
    public async Task SendsBeforeMonitoringStarted_AreNotJudged()
    {
        await using var db = CreateContext();
        var balance = new StubBalanceChecker { Result = new SmsBalanceResult(true, 4068m) };
        var email = new RecordingEmailSender();

        AddOtpSends(db, T0.AddHours(-2), 10); // sent before the deploy; reports never polled
        await db.SaveChangesAsync();

        await CreateJob(db, balance, email).RunAtAsync(T0);
        await CreateJob(db, balance, email).RunAtAsync(T0.AddMinutes(40));

        Assert.Empty(email.Sent);
    }

    [Fact]
    public async Task TooFewSends_NoDeliveryAlert()
    {
        await using var db = CreateContext();
        var balance = new StubBalanceChecker { Result = new SmsBalanceResult(true, 4068m) };
        var email = new RecordingEmailSender();

        await CreateJob(db, balance, email).RunAtAsync(T0);
        AddOtpSends(db, T0.AddMinutes(5), SmsHealthMonitorJob.MinSendsForDeliveryCheck - 1);
        await db.SaveChangesAsync();

        await CreateJob(db, balance, email).RunAtAsync(T0.AddHours(1));

        Assert.Empty(email.Sent);
    }

    [Fact]
    public async Task LowBalance_EmailsImmediately_OnlyWhenThresholdConfigured()
    {
        await using var db = CreateContext();
        var balance = new StubBalanceChecker { Result = new SmsBalanceResult(true, 120m) };
        var email = new RecordingEmailSender();

        await CreateJob(db, balance, email, emails: "a@x.gr", lowBalance: 0).RunAtAsync(T0);
        Assert.Empty(email.Sent);

        await CreateJob(db, balance, email, emails: "a@x.gr", lowBalance: 500).RunAtAsync(T0.AddMinutes(10));
        Assert.Single(email.Sent);
        Assert.Contains("χαμηλό υπόλοιπο", email.Sent[0].Subject);
        Assert.Contains("120", email.Sent[0].Body);

        await CreateJob(db, balance, email, emails: "a@x.gr", lowBalance: 500).RunAtAsync(T0.AddHours(12));
        Assert.Single(email.Sent); // daily reminder only
    }

    [Fact]
    public async Task DeliveryReportJob_RecordsHeartbeat_OnDeliveredReport_EvenIfUnmatched()
    {
        await using var db = CreateContext();
        var job = new SmsDeliveryReportJob(db,
            new StubSmsSender([new SmsDeliveryReport("otp-sms-not-in-notification-logs", "d")]),
            NullLogger<SmsDeliveryReportJob>.Instance);

        await job.RunAsync();

        var state = await db.SystemAlertStates.AsNoTracking().SingleAsync(s => s.Key == SmsHealthKeys.Delivery);
        Assert.NotNull(state.LastHealthySignalAt);
    }

    [Fact]
    public async Task DeliveryReportJob_NoHeartbeat_WhenOnlySentReports()
    {
        await using var db = CreateContext();
        var job = new SmsDeliveryReportJob(db,
            new StubSmsSender([new SmsDeliveryReport("a", "s"), new SmsDeliveryReport("b", "f")]),
            NullLogger<SmsDeliveryReportJob>.Instance);

        await job.RunAsync();

        Assert.Empty(db.SystemAlertStates);
    }

    private sealed class StubBalanceChecker : ISmsBalanceChecker
    {
        public SmsBalanceResult Result { get; set; } = new(true, 1000m);
        public int CallCount { get; private set; }

        public Task<SmsBalanceResult> GetBalanceAsync()
        {
            CallCount++;
            return Task.FromResult(Result);
        }
    }

    private sealed class RecordingEmailSender : IEmailSender
    {
        public bool Fail { get; set; }
        public List<(string To, string Subject, string Body)> Sent { get; } = [];

        public Task SendAsync(string to, string subject, string htmlBody)
        {
            if (Fail)
                throw new InvalidOperationException("SMTP down");
            Sent.Add((to, subject, htmlBody));
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<BulkEmailResult>> SendBatchAsync(IEnumerable<BulkEmailMessage> messages, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<BulkEmailResult>>([]);
    }

    private sealed class StubSmsSender(IReadOnlyList<SmsDeliveryReport> reports) : ISmsSender
    {
        public Task<bool> SendAsync(string toMobileNumber, string message) => Task.FromResult(true);

        public Task<(bool success, string? smsId)> SendTrackedAsync(string toMobileNumber, string message) =>
            Task.FromResult((true, (string?)"stub-sms"));

        public Task<IReadOnlyList<SmsBulkResult>> SendBulkAsync(IEnumerable<string> toMobileNumbers, string message) =>
            Task.FromResult<IReadOnlyList<SmsBulkResult>>([]);

        public Task<IReadOnlyList<SmsDeliveryReport>> GetChangedDeliveryReportsAsync() => Task.FromResult(reports);
    }
}
