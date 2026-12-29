using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using UdoWcl.ApiService.Jobs;
using UdoWcl.ApiService.Services;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;
using UdoWcl.Tests.Fakes;

namespace UdoWcl.Tests;

/// <summary>
/// FIFO consumption of PointsExpiry lots: spends use up the soonest-expiring lots first so the
/// expiry job only ever removes points that are genuinely left.
/// </summary>
public class PointsExpiryLotTests
{
    private static AppDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static PointsEngine CreateEngine(AppDbContext db) =>
        new(db, NullLogger<PointsEngine>.Instance, new FakeSmsSender(), new IdempotencyService(db), new FakeAuthService());

    private static async Task<(Member Member, RewardScheme Scheme)> SeedAsync(
        AppDbContext db, int usable = 0)
    {
        var company = new Company { Name = "C", VatNumber = "V", Email = "c@x", Phone = "1" };
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        var scheme = new RewardScheme { CompanyId = company.Id, IsActive = true, ExpiryPolicy = "Rolling", ExpiryMonths = 12 };
        db.RewardSchemes.Add(scheme);

        var member = new Member
        {
            CompanyId = company.Id,
            MobileNumber = "6900000001",
            ProfileCompleted = true,
            TotalUsablePoints = usable,
            LifeTimePoints = usable
        };
        db.Members.Add(member);
        await db.SaveChangesAsync();
        return (member, scheme);
    }

    private static PointsExpiry Lot(int memberId, int points, int? remaining, DateTime expiresAt) =>
        new() { MemberId = memberId, Points = points, RemainingPoints = remaining, ExpiresAt = expiresAt };

    [Fact]
    public async Task EarnRedeemEarn_ThenOldLotExpires_MemberKeepsNewerPoints()
    {
        await using var db = CreateContext();
        var (member, scheme) = await SeedAsync(db);
        var engine = CreateEngine(db);

        await engine.ApplyDeltaAsync(member, 100, "PointsEarned", scheduleExpiry: true, scheme: scheme, evaluateTier: false);
        await db.SaveChangesAsync();
        await engine.ApplyDeltaAsync(member, -100, "PointsRedeemed", evaluateTier: false);
        await db.SaveChangesAsync();
        await engine.ApplyDeltaAsync(member, 50, "PointsEarned", scheduleExpiry: true, scheme: scheme, evaluateTier: false);
        await db.SaveChangesAsync();

        var lotA = await db.PointsExpiries.SingleAsync(e => e.Points == 100);
        Assert.Equal(0, lotA.RemainingPoints);
        Assert.Equal(50, (await db.PointsExpiries.SingleAsync(e => e.Points == 50)).RemainingPoints);

        lotA.ExpiresAt = DateTime.UtcNow.AddMinutes(-1);
        await db.SaveChangesAsync();
        await new PointsExpiryJob(db, NullLogger<PointsExpiryJob>.Instance, engine).RunAsync();

        var persisted = await db.Members.AsNoTracking().SingleAsync();
        Assert.Equal(50, persisted.TotalUsablePoints);
        Assert.Equal(0, persisted.ExpiredPoints);
        Assert.False(await db.MemberTransactions.AnyAsync(t => t.TransactionKind == "PointsExpired"));
    }

    [Fact]
    public async Task Spend_ConsumesSoonestExpiringLotFirst_ThenTheNext()
    {
        await using var db = CreateContext();
        var (member, _) = await SeedAsync(db, usable: 180);
        db.PointsExpiries.AddRange(
            Lot(member.Id, 80, 80, DateTime.UtcNow.AddMonths(6)),
            Lot(member.Id, 100, 100, DateTime.UtcNow.AddMonths(3)));
        await db.SaveChangesAsync();

        await CreateEngine(db).ApplyDeltaAsync(member, -130, "PointsRedeemed", evaluateTier: false);
        await db.SaveChangesAsync();

        Assert.Equal(0, (await db.PointsExpiries.SingleAsync(e => e.Points == 100)).RemainingPoints);
        Assert.Equal(50, (await db.PointsExpiries.SingleAsync(e => e.Points == 80)).RemainingPoints);
        Assert.Equal(50, (await db.Members.AsNoTracking().SingleAsync()).TotalUsablePoints);
    }

    [Fact]
    public async Task Spend_LargerThanLots_EmptiesLotsAndTakesRestFromNonExpiringPoints()
    {
        await using var db = CreateContext();
        var (member, _) = await SeedAsync(db, usable: 100); // 30 lotted + 70 non-expiring (e.g. welcome bonus)
        db.PointsExpiries.Add(Lot(member.Id, 30, 30, DateTime.UtcNow.AddMonths(2)));
        await db.SaveChangesAsync();

        await CreateEngine(db).ApplyDeltaAsync(member, -60, "PointsRedeemed", evaluateTier: false);
        await db.SaveChangesAsync();

        Assert.Equal(0, (await db.PointsExpiries.SingleAsync()).RemainingPoints);
        Assert.Equal(40, (await db.Members.AsNoTracking().SingleAsync()).TotalUsablePoints);
    }

    [Fact]
    public async Task NegativeManualAdjustment_ConsumesLotsLikeARedemption()
    {
        await using var db = CreateContext();
        var (member, _) = await SeedAsync(db, usable: 50);
        db.PointsExpiries.Add(Lot(member.Id, 50, 50, DateTime.UtcNow.AddMonths(2)));
        await db.SaveChangesAsync();

        await CreateEngine(db).ApplyDeltaAsync(member, -20, "ManualAdjustment", evaluateTier: false);
        await db.SaveChangesAsync();

        Assert.Equal(30, (await db.PointsExpiries.SingleAsync()).RemainingPoints);
    }

    [Fact]
    public async Task Spend_ConsumesLotAddedEarlierInSameUnitOfWork()
    {
        await using var db = CreateContext();
        var (member, scheme) = await SeedAsync(db);
        var engine = CreateEngine(db);

        await engine.ApplyDeltaAsync(member, 40, "PointsEarned", scheduleExpiry: true, scheme: scheme, evaluateTier: false);
        await engine.ApplyDeltaAsync(member, -10, "PointsRedeemed", evaluateTier: false);
        await db.SaveChangesAsync();

        Assert.Equal(30, (await db.PointsExpiries.SingleAsync()).RemainingPoints);
    }

    [Fact]
    public async Task Spend_LeavesLotsWithUnknownRemainderUntouched()
    {
        await using var db = CreateContext();
        var (member, _) = await SeedAsync(db, usable: 100);
        db.PointsExpiries.Add(Lot(member.Id, 100, null, DateTime.UtcNow.AddMonths(2)));
        await db.SaveChangesAsync();

        await CreateEngine(db).ApplyDeltaAsync(member, -40, "PointsRedeemed", evaluateTier: false);
        await db.SaveChangesAsync();

        Assert.Null((await db.PointsExpiries.SingleAsync()).RemainingPoints);
    }
}
