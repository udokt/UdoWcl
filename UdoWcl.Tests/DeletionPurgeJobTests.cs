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

public class DeletionPurgeJobTests
{
    // ExecuteUpdateAsync/ExecuteDeleteAsync (used by DeletionPurgeJob) are not supported by the
    // EF Core InMemory provider, so these tests use a real SQLite in-memory database instead.
    // The connection must stay open for the lifetime of the context or the database is dropped.
    private static AppDbContext CreateContext()
    {
        var connection = new Microsoft.Data.Sqlite.SqliteConnection("DataSource=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;
        var db = new SqliteAppDbContext(options, connection);
        db.Database.EnsureCreated();
        return db;
    }

    /// <summary>
    /// Owns the underlying SQLite connection so it is disposed together with the context, and
    /// re-maps Member.Version away from Postgres's xmin system column (SQLite has no equivalent)
    /// to a plain client-generated concurrency token so inserts/updates work under test.
    /// </summary>
    private sealed class SqliteAppDbContext(DbContextOptions<AppDbContext> options, Microsoft.Data.Sqlite.SqliteConnection connection)
        : AppDbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);

            builder.Entity<Member>()
                .Property(m => m.Version)
                .HasColumnName("Version")
                .ValueGeneratedNever();
        }

        public override void Dispose()
        {
            base.Dispose();
            connection.Dispose();
        }

        public override ValueTask DisposeAsync()
        {
            var result = base.DisposeAsync();
            connection.Dispose();
            return result;
        }
    }

    private static async Task<Member> SeedMemberDueForPurgeAsync(AppDbContext db)
    {
        var company = new Company { Name = "C", VatNumber = "V", Email = "e@x", Phone = "p" };
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        var member = new Member
        {
            CompanyId = company.Id,
            MobileNumber = "6900000001",
            FirstName = "John",
            LastName = "Doe",
            ProfileCompleted = true,
            IsPendingDeletion = true,
            DeletionRequestedAt = DateTime.UtcNow.AddDays(-21),
            DeletionScheduledFor = DateTime.UtcNow.AddDays(-1)
        };
        db.Members.Add(member);
        await db.SaveChangesAsync();
        return member;
    }

    [Fact]
    public async Task RunAsync_RedactsRecipientOnNotificationLogs_ButDoesNotDeleteThem()
    {
        await using var db = CreateContext();
        var member = await SeedMemberDueForPurgeAsync(db);

        var campaign = new Campaign
        {
            CompanyId = member.CompanyId,
            Name = "Weekend x2",
            Channel = "Sms",
            Content = "Double points this weekend!",
            Status = "Sent",
            SentAt = DateTime.UtcNow.AddDays(-5)
        };
        db.Campaigns.Add(campaign);
        await db.SaveChangesAsync();

        var log = new NotificationLog
        {
            CampaignId = campaign.Id,
            MemberId = member.Id,
            Channel = "Sms",
            Recipient = member.MobileNumber,
            Body = "You earned double points!",
            Subject = null,
            Status = "Sent",
            SnapshotUsablePoints = 120,
            SnapshotCategoryName = "Gold"
        };
        db.NotificationLogs.Add(log);
        await db.SaveChangesAsync();

        var job = new DeletionPurgeJob(db, NullLogger<DeletionPurgeJob>.Instance);
        await job.RunAsync();

        var persisted = await db.NotificationLogs.AsNoTracking().SingleAsync(n => n.Id == log.Id);
        Assert.Equal("REDACTED", persisted.Recipient);
        Assert.Equal("You earned double points!", persisted.Body);
        Assert.Equal(campaign.Id, persisted.CampaignId);
        Assert.Equal("Sent", persisted.Status);
        Assert.Equal(120, persisted.SnapshotUsablePoints);
        Assert.Equal("Gold", persisted.SnapshotCategoryName);
    }

    [Fact]
    public async Task RunAsync_RedactsNotesOnMemberTransactions_ButDoesNotDeleteThem()
    {
        await using var db = CreateContext();
        var member = await SeedMemberDueForPurgeAsync(db);

        var transaction = new MemberTransaction
        {
            MemberId = member.Id,
            TransactionKind = "PointsEarned",
            Points = 50,
            Value = 10m,
            Notes = "Manual bonus for John Doe"
        };
        db.MemberTransactions.Add(transaction);
        await db.SaveChangesAsync();

        var job = new DeletionPurgeJob(db, NullLogger<DeletionPurgeJob>.Instance);
        await job.RunAsync();

        var persisted = await db.MemberTransactions.AsNoTracking().SingleAsync(t => t.Id == transaction.Id);
        Assert.Null(persisted.Notes);
        Assert.Equal(50, persisted.Points);
        Assert.Equal("PointsEarned", persisted.TransactionKind);
    }

    [Fact]
    public async Task RunAsync_StillAnonymizesMemberAndDeletesScratchData()
    {
        await using var db = CreateContext();
        var member = await SeedMemberDueForPurgeAsync(db);

        db.PointsExpiries.Add(new PointsExpiry { MemberId = member.Id, Points = 10, ExpiresAt = DateTime.UtcNow.AddDays(30) });
        db.PendingReceipts.Add(new PendingReceipt { QrUrl = "http://x", MemberId = member.Id });
        await db.SaveChangesAsync();

        var job = new DeletionPurgeJob(db, NullLogger<DeletionPurgeJob>.Instance);
        await job.RunAsync();

        var persistedMember = await db.Members.SingleAsync(m => m.Id == member.Id);
        Assert.Null(persistedMember.FirstName);
        Assert.Null(persistedMember.LastName);
        Assert.False(persistedMember.IsPendingDeletion);
        Assert.False(persistedMember.IsActive);

        Assert.False(await db.PointsExpiries.AnyAsync(e => e.MemberId == member.Id));
        Assert.False(await db.PendingReceipts.AnyAsync(p => p.MemberId == member.Id));
    }
    [Fact]
    public async Task RunAsync_RedactsRawFieldsOnReceiptScanAttempts_ButKeepsTheAuditRow()
    {
        await using var db = CreateContext();
        var member = await SeedMemberDueForPurgeAsync(db);

        var attempt = new ReceiptScanAttempt
        {
            CompanyId = member.CompanyId,
            MemberId = member.Id,
            Provider = "aade",
            Outcome = ScanAttemptOutcome.Rejected,
            ReasonCode = "TaxMachineNotRegistered",
            RawQrPayload = "https://example.com/qr?full-payload",
            RawMemberIdentifier = member.MobileNumber
        };
        db.ReceiptScanAttempts.Add(attempt);
        await db.SaveChangesAsync();

        var job = new DeletionPurgeJob(db, NullLogger<DeletionPurgeJob>.Instance);
        await job.RunAsync();

        var persisted = await db.ReceiptScanAttempts.AsNoTracking().SingleAsync(a => a.Id == attempt.Id);
        Assert.Null(persisted.RawQrPayload);
        Assert.Null(persisted.RawMemberIdentifier);
        Assert.Equal("TaxMachineNotRegistered", persisted.ReasonCode);
        Assert.Equal(ScanAttemptOutcome.Rejected, persisted.Outcome);
        Assert.Equal(member.Id, persisted.MemberId);
    }
}
