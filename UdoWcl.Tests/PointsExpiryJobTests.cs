using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Jobs;
using UdoWcl.ApiService.Services;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;
using UdoWcl.Tests.Fakes;

namespace UdoWcl.Tests;

public class PointsExpiryJobTests
{
    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private static PointsEngine CreateEngine(AppDbContext db) =>
        new(db, NullLogger<PointsEngine>.Instance, new FakeSmsSender(), new IdempotencyService(db), new FakeAuthService());

    private static async Task<Member> SeedMemberAsync(
        AppDbContext db, string mobile, int usable, int lifetime, bool isActive = true)
    {
        var company = new Company { Name = "C-" + mobile, VatNumber = "V-" + mobile, Email = mobile + "@x", Phone = mobile };
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        db.RewardSchemes.Add(new RewardScheme
        {
            CompanyId = company.Id,
            IsActive = true,
            AutoUpgradeTier = true
        });
        db.MemberCategories.Add(new MemberCategory
        {
            CompanyId = company.Id,
            Name = "Gold",
            MinLifeTimePoints = 10
        });

        var member = new Member
        {
            CompanyId = company.Id,
            MobileNumber = mobile,
            ProfileCompleted = true,
            IsActive = isActive,
            TotalUsablePoints = usable,
            LifeTimePoints = lifetime
        };
        db.Members.Add(member);
        await db.SaveChangesAsync();
        return member;
    }

    [Fact]
    public async Task RunAsync_ExpiresDuePoints_WritesLedgerWithoutChangingLifetimeOrTier()
    {
        await using var db = CreateContext();
        var member = await SeedMemberAsync(db, "6900000001", usable: 80, lifetime: 120);
        var due = new PointsExpiry
        {
            MemberId = member.Id,
            Points = 30,
            RemainingPoints = 30,
            ExpiresAt = DateTime.UtcNow.AddMinutes(-1)
        };
        db.PointsExpiries.Add(due);
        await db.SaveChangesAsync();

        var job = new PointsExpiryJob(db, NullLogger<PointsExpiryJob>.Instance, CreateEngine(db));
        await job.RunAsync();

        var persistedMember = await db.Members.AsNoTracking().SingleAsync(m => m.Id == member.Id);
        Assert.Equal(50, persistedMember.TotalUsablePoints);
        Assert.Equal(30, persistedMember.ExpiredPoints);
        Assert.Equal(120, persistedMember.LifeTimePoints);
        Assert.Null(persistedMember.CategoryId);

        var persistedExpiry = await db.PointsExpiries.AsNoTracking().SingleAsync(e => e.Id == due.Id);
        Assert.True(persistedExpiry.IsExpired);
        Assert.NotNull(persistedExpiry.ProcessedAt);

        var tx = await db.MemberTransactions.AsNoTracking().SingleAsync();
        Assert.Equal(member.Id, tx.MemberId);
        Assert.Equal("PointsExpired", tx.TransactionKind);
        Assert.Equal(-30, tx.Points);
        Assert.Contains("Πόντοι έληξαν στις", tx.Notes);
        Assert.Contains(DateTime.UtcNow.ToString("dd/MM/yyyy"), tx.Notes);
        Assert.False(await db.MemberTierHistories.AnyAsync());
    }

    [Fact]
    public async Task RunAsync_ClampsDeductionToUsableBalance_WhenExpiryExceedsBalance()
    {
        await using var db = CreateContext();
        var member = await SeedMemberAsync(db, "6900000002", usable: 40, lifetime: 100);
        db.PointsExpiries.Add(new PointsExpiry
        {
            MemberId = member.Id,
            Points = 100,
            RemainingPoints = 100,
            ExpiresAt = DateTime.UtcNow.AddDays(-1)
        });
        await db.SaveChangesAsync();

        var job = new PointsExpiryJob(db, NullLogger<PointsExpiryJob>.Instance, CreateEngine(db));
        await job.RunAsync();

        var persistedMember = await db.Members.AsNoTracking().SingleAsync(m => m.Id == member.Id);
        Assert.Equal(0, persistedMember.TotalUsablePoints);
        Assert.Equal(40, persistedMember.ExpiredPoints);
        Assert.Equal(100, persistedMember.LifeTimePoints);

        var tx = await db.MemberTransactions.AsNoTracking().SingleAsync();
        Assert.Equal(-40, tx.Points);
        Assert.Equal("PointsExpired", tx.TransactionKind);
    }

    [Fact]
    public async Task RunAsync_ProcessesMultipleDueRowsForSameMember_AgainstTheRunningBalance()
    {
        await using var db = CreateContext();
        var member = await SeedMemberAsync(db, "6900000003", usable: 50, lifetime: 50);
        db.PointsExpiries.AddRange(
            new PointsExpiry { MemberId = member.Id, Points = 30, RemainingPoints = 30, ExpiresAt = DateTime.UtcNow.AddHours(-2) },
            new PointsExpiry { MemberId = member.Id, Points = 30, RemainingPoints = 30, ExpiresAt = DateTime.UtcNow.AddHours(-1) });
        await db.SaveChangesAsync();

        var job = new PointsExpiryJob(db, NullLogger<PointsExpiryJob>.Instance, CreateEngine(db));
        await job.RunAsync();

        var persistedMember = await db.Members.AsNoTracking().SingleAsync(m => m.Id == member.Id);
        Assert.Equal(0, persistedMember.TotalUsablePoints);
        Assert.Equal(50, persistedMember.ExpiredPoints);
        Assert.Equal(50, persistedMember.LifeTimePoints);
        Assert.Equal(-50, await db.MemberTransactions.SumAsync(t => t.Points));
        Assert.Equal(2, await db.PointsExpiries.CountAsync(e => e.IsExpired && e.ProcessedAt != null));
    }

    [Fact]
    public async Task RunAsync_SkipsFutureAlreadyProcessedAndInactiveMembers()
    {
        await using var db = CreateContext();
        var active = await SeedMemberAsync(db, "6900000004", usable: 20, lifetime: 20);
        var inactive = await SeedMemberAsync(db, "6900000005", usable: 20, lifetime: 20, isActive: false);

        db.PointsExpiries.AddRange(
            new PointsExpiry { MemberId = active.Id, Points = 5, RemainingPoints = 5, ExpiresAt = DateTime.UtcNow.AddDays(2) },
            new PointsExpiry { MemberId = active.Id, Points = 5, RemainingPoints = 5, ExpiresAt = DateTime.UtcNow.AddDays(-1), IsExpired = true, ProcessedAt = DateTime.UtcNow.AddDays(-1) },
            new PointsExpiry { MemberId = inactive.Id, Points = 5, RemainingPoints = 5, ExpiresAt = DateTime.UtcNow.AddDays(-1) });
        await db.SaveChangesAsync();

        var job = new PointsExpiryJob(db, NullLogger<PointsExpiryJob>.Instance, CreateEngine(db));
        await job.RunAsync();

        Assert.False(await db.MemberTransactions.AnyAsync());
        Assert.Equal(20, (await db.Members.AsNoTracking().SingleAsync(m => m.Id == active.Id)).TotalUsablePoints);
        Assert.Equal(20, (await db.Members.AsNoTracking().SingleAsync(m => m.Id == inactive.Id)).TotalUsablePoints);
        Assert.Equal(1, await db.PointsExpiries.CountAsync(e => e.IsExpired));
        Assert.False(await db.PointsExpiries.AnyAsync(e => e.MemberId == inactive.Id && e.IsExpired));
    }

    [Fact]
    public async Task RunAsync_ContinuesAfterFailure_AndStillPersistsSuccessfulExpiries()
    {
        await using var db = CreateContext();
        var failing = await SeedMemberAsync(db, "6900000006", usable: 15, lifetime: 15);
        var succeeding = await SeedMemberAsync(db, "6900000007", usable: 15, lifetime: 15);
        db.PointsExpiries.AddRange(
            new PointsExpiry { MemberId = failing.Id, Points = 10, RemainingPoints = 10, ExpiresAt = DateTime.UtcNow.AddMinutes(-5) },
            new PointsExpiry { MemberId = succeeding.Id, Points = 10, RemainingPoints = 10, ExpiresAt = DateTime.UtcNow.AddMinutes(-5) });
        await db.SaveChangesAsync();

        var engine = new ThrowingPointsEngine(CreateEngine(db), failing.Id);
        var job = new PointsExpiryJob(db, NullLogger<PointsExpiryJob>.Instance, engine);
        await job.RunAsync();

        var failedExpiry = await db.PointsExpiries.AsNoTracking().SingleAsync(e => e.MemberId == failing.Id);
        Assert.False(failedExpiry.IsExpired);
        Assert.Null(failedExpiry.ProcessedAt);
        Assert.Equal(15, (await db.Members.AsNoTracking().SingleAsync(m => m.Id == failing.Id)).TotalUsablePoints);

        var succeededExpiry = await db.PointsExpiries.AsNoTracking().SingleAsync(e => e.MemberId == succeeding.Id);
        Assert.True(succeededExpiry.IsExpired);
        Assert.NotNull(succeededExpiry.ProcessedAt);
        Assert.Equal(5, (await db.Members.AsNoTracking().SingleAsync(m => m.Id == succeeding.Id)).TotalUsablePoints);
        Assert.Equal(-10, await db.MemberTransactions.AsNoTracking().SumAsync(t => t.Points));
    }

    [Fact]
    public async Task RunAsync_ExpiresOnlyRemainingPoints_NotTheOriginalLotAmount()
    {
        await using var db = CreateContext();
        var member = await SeedMemberAsync(db, "6900000008", usable: 70, lifetime: 100);
        var lot = new PointsExpiry { MemberId = member.Id, Points = 100, RemainingPoints = 20, ExpiresAt = DateTime.UtcNow.AddMinutes(-1) };
        db.PointsExpiries.Add(lot);
        await db.SaveChangesAsync();

        await new PointsExpiryJob(db, NullLogger<PointsExpiryJob>.Instance, CreateEngine(db)).RunAsync();

        var persistedMember = await db.Members.AsNoTracking().SingleAsync(m => m.Id == member.Id);
        Assert.Equal(50, persistedMember.TotalUsablePoints);
        Assert.Equal(20, persistedMember.ExpiredPoints);
        var persistedLot = await db.PointsExpiries.AsNoTracking().SingleAsync();
        Assert.True(persistedLot.IsExpired);
        Assert.Equal(0, persistedLot.RemainingPoints);
        Assert.Equal(-20, (await db.MemberTransactions.AsNoTracking().SingleAsync()).Points);
    }

    [Fact]
    public async Task RunAsync_FullySpentLot_IsClosedWithoutLedgerRow()
    {
        await using var db = CreateContext();
        var member = await SeedMemberAsync(db, "6900000009", usable: 50, lifetime: 150);
        db.PointsExpiries.Add(new PointsExpiry { MemberId = member.Id, Points = 100, RemainingPoints = 0, ExpiresAt = DateTime.UtcNow.AddMinutes(-1) });
        await db.SaveChangesAsync();

        await new PointsExpiryJob(db, NullLogger<PointsExpiryJob>.Instance, CreateEngine(db)).RunAsync();

        Assert.Equal(50, (await db.Members.AsNoTracking().SingleAsync(m => m.Id == member.Id)).TotalUsablePoints);
        Assert.False(await db.MemberTransactions.AnyAsync());
        var lot = await db.PointsExpiries.AsNoTracking().SingleAsync();
        Assert.True(lot.IsExpired);
        Assert.NotNull(lot.ProcessedAt);
    }

    [Fact]
    public async Task RunAsync_SkipsLotsWithUnknownRemainder()
    {
        await using var db = CreateContext();
        var member = await SeedMemberAsync(db, "6900000010", usable: 50, lifetime: 100);
        db.PointsExpiries.Add(new PointsExpiry { MemberId = member.Id, Points = 100, RemainingPoints = null, ExpiresAt = DateTime.UtcNow.AddDays(-1) });
        await db.SaveChangesAsync();

        await new PointsExpiryJob(db, NullLogger<PointsExpiryJob>.Instance, CreateEngine(db)).RunAsync();

        Assert.Equal(50, (await db.Members.AsNoTracking().SingleAsync(m => m.Id == member.Id)).TotalUsablePoints);
        Assert.False(await db.MemberTransactions.AnyAsync());
        Assert.False((await db.PointsExpiries.AsNoTracking().SingleAsync()).IsExpired);
    }

    /// <summary>Throws before the real engine mutates state, so a failed row must not be marked processed.</summary>
    private sealed class ThrowingPointsEngine(PointsEngine inner, int failingMemberId) : IPointsEngine
    {
        public Task<MemberTransaction> ApplyDeltaAsync(
            Member member, int delta, string transactionKind, string? notes = null, string? receiptId = null,
            int? pointsRuleId = null, int? rewardTypeId = null, string? createdByUserId = null, decimal? value = null,
            bool isExpiry = false, bool scheduleExpiry = false, RewardScheme? scheme = null, bool evaluateTier = true,
            bool forceTierEvaluate = false, CancellationToken ct = default)
        {
            if (member.Id == failingMemberId)
                throw new InvalidOperationException("simulated expiry failure");

            return inner.ApplyDeltaAsync(member, delta, transactionKind, notes, receiptId, pointsRuleId, rewardTypeId,
                createdByUserId, value, isExpiry, scheduleExpiry, scheme, evaluateTier, forceTierEvaluate, ct);
        }

        public Task<int> EarnAsync(int companyId, int memberId, string receiptId, decimal totalValue, double litres,
            int? productCategoryId, int? memberCategoryId, string? fuelCode = null, int? storeId = null,
            CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<(bool success, string? error, RedemptionDto? redemption)> RedeemAsync(
            int companyId, CreateRedemptionRequest request, string? operatorUserId, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<(bool success, string? error)> UseRedemptionAsync(
            int companyId, int redemptionId, int storeId, string operatorUserId, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task CheckTierAsync(Member member, RewardScheme? scheme, bool forceEvaluate = false,
            string reason = "AutomaticEvaluation", CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task ScheduleExpiryAsync(int memberId, int companyId, int points, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<(bool success, string? error, ChallengeRedemptionResponse? data)> ChallengeRedemptionAsync(
            int companyId, ChallengeRedemptionRequest request, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<(bool success, string? error, RedemptionDto? redemption)> ConfirmRedemptionAsync(
            int companyId, ConfirmRedemptionRequest request, string? operatorUserId, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }
}
