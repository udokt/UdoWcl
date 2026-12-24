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
/// expiry job only ever removes points that are genuinely left, plus the one-time backfill that
/// rebuilds RemainingPoints for legacy lots by replaying the ledger.
/// </summary>
public class PointsExpiryLotTests
{
    private static AppDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static PointsEngine CreateEngine(AppDbContext db) =>
        new(db, NullLogger<PointsEngine>.Instance, new FakeSmsSender(), new IdempotencyService(db), new FakeAuthService());

    private static PointsExpiryBackfillService CreateBackfill(AppDbContext db) =>
        new(db, NullLogger<PointsExpiryBackfillService>.Instance);

    private static async Task<(Member Member, RewardScheme Scheme)> SeedAsync(
        AppDbContext db, int usable = 0, Guid? qivosId = null, DateTime? memberCreatedAt = null)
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
            LifeTimePoints = usable,
            QivosId = qivosId,
            CreatedAt = memberCreatedAt ?? DateTime.UtcNow
        };
        db.Members.Add(member);
        await db.SaveChangesAsync();
        return (member, scheme);
    }

    private static PointsExpiry Lot(int memberId, int points, int? remaining, DateTime expiresAt, DateTime? createdAt = null) =>
        new() { MemberId = memberId, Points = points, RemainingPoints = remaining, ExpiresAt = expiresAt, CreatedAt = createdAt ?? DateTime.UtcNow };

    // ── Live engine ─────────────────────────────────────────────────────────────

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
    public async Task Spend_LeavesNotYetBackfilledLotsUntouched()
    {
        await using var db = CreateContext();
        var (member, _) = await SeedAsync(db, usable: 100);
        db.PointsExpiries.Add(Lot(member.Id, 100, null, DateTime.UtcNow.AddMonths(2)));
        await db.SaveChangesAsync();

        await CreateEngine(db).ApplyDeltaAsync(member, -40, "PointsRedeemed", evaluateTier: false);
        await db.SaveChangesAsync();

        Assert.Null((await db.PointsExpiries.SingleAsync()).RemainingPoints);
    }

    // ── Pure replay ─────────────────────────────────────────────────────────────

    [Fact]
    public void Replay_EarnRedeemEarn_AttributesSpendToOldestLot()
    {
        var t0 = new DateTime(2025, 1, 10, 0, 0, 0, DateTimeKind.Utc);
        var lots = new List<ExpiryLotReplay.Lot>
        {
            new(1, 100, t0, t0.AddMonths(12), t0, null),
            new(2, 50, t0.AddMonths(11), t0.AddMonths(23), t0.AddMonths(11), null)
        };
        var debits = new List<ExpiryLotReplay.Debit> { new(t0.AddMonths(2), 100) };

        var result = ExpiryLotReplay.Compute(lots, debits, currentBalance: 50);

        Assert.Equal(0, result.Remaining[1]);
        Assert.Equal(50, result.Remaining[2]);
        Assert.Equal(0, result.ExcessTrimmed);
    }

    // ── Backfill service ────────────────────────────────────────────────────────

    [Fact]
    public async Task Backfill_RebuildsLegacyLotsFromLedger_AndIsIdempotent()
    {
        await using var db = CreateContext();
        var (member, _) = await SeedAsync(db, usable: 50);
        var t0 = DateTime.UtcNow.AddMonths(-11);
        db.PointsExpiries.AddRange(
            Lot(member.Id, 100, null, t0.AddMonths(12), t0),
            Lot(member.Id, 50, null, t0.AddMonths(22), t0.AddMonths(10)));
        db.MemberTransactions.AddRange(
            new MemberTransaction { MemberId = member.Id, TransactionKind = "PointsEarned", Points = 100, CreatedAt = t0 },
            new MemberTransaction { MemberId = member.Id, TransactionKind = "PointsRedeemed", Points = -100, CreatedAt = t0.AddMonths(2) },
            new MemberTransaction { MemberId = member.Id, TransactionKind = "PointsEarned", Points = 50, CreatedAt = t0.AddMonths(10) });
        await db.SaveChangesAsync();

        var first = await CreateBackfill(db).RunAsync();

        Assert.Equal(1, first.MembersProcessed);
        Assert.Equal(2, first.LotsUpdated);
        Assert.Equal(100, first.PointsReleasedFromExpiry);
        Assert.Equal(0, first.AnomalyCount);
        Assert.Equal(0, (await db.PointsExpiries.AsNoTracking().SingleAsync(e => e.Points == 100)).RemainingPoints);
        Assert.Equal(50, (await db.PointsExpiries.AsNoTracking().SingleAsync(e => e.Points == 50)).RemainingPoints);

        // Nothing left with NULL → a plain re-run has no work; a forced re-run changes nothing.
        Assert.Equal(0, (await CreateBackfill(db).RunAsync()).MembersProcessed);
        var forced = await CreateBackfill(db).RunAsync(memberId: member.Id);
        Assert.Equal(1, forced.MembersProcessed);
        Assert.Equal(0, forced.LotsUpdated);
    }

    [Fact]
    public async Task Backfill_DryRun_DoesNotPersist()
    {
        await using var db = CreateContext();
        var (member, _) = await SeedAsync(db, usable: 100);
        db.PointsExpiries.Add(Lot(member.Id, 100, null, DateTime.UtcNow.AddMonths(3), DateTime.UtcNow.AddMonths(-1)));
        await db.SaveChangesAsync();

        var result = await CreateBackfill(db).RunAsync(dryRun: true);

        Assert.True(result.IsDryRun);
        Assert.Equal(1, result.LotsUpdated);
        Assert.Null((await db.PointsExpiries.AsNoTracking().SingleAsync()).RemainingPoints);
    }

    [Fact]
    public async Task Backfill_PastOverExpiry_TrimsOpenLotsToBalance_AndReportsAnomaly()
    {
        await using var db = CreateContext();
        // Earned A=100 and B=100, redeemed 100 (from A), then the old job wrongly expired
        // A's full 100 again, leaving a balance of 0 while B still looks full.
        var (member, _) = await SeedAsync(db, usable: 0);
        var t0 = DateTime.UtcNow.AddMonths(-13);
        db.PointsExpiries.AddRange(
            new PointsExpiry { MemberId = member.Id, Points = 100, ExpiresAt = t0.AddMonths(12), CreatedAt = t0, IsExpired = true, ProcessedAt = t0.AddMonths(12) },
            Lot(member.Id, 100, null, t0.AddMonths(13).AddDays(20), t0.AddMonths(1)));
        db.MemberTransactions.AddRange(
            new MemberTransaction { MemberId = member.Id, TransactionKind = "PointsEarned", Points = 100, CreatedAt = t0 },
            new MemberTransaction { MemberId = member.Id, TransactionKind = "PointsEarned", Points = 100, CreatedAt = t0.AddMonths(1) },
            new MemberTransaction { MemberId = member.Id, TransactionKind = "PointsRedeemed", Points = -100, CreatedAt = t0.AddMonths(2) },
            new MemberTransaction { MemberId = member.Id, TransactionKind = "PointsExpired", Points = -100, CreatedAt = t0.AddMonths(12) });
        await db.SaveChangesAsync();

        var result = await CreateBackfill(db).RunAsync();

        Assert.Equal(1, result.AnomalyCount);
        Assert.Equal(member.Id, result.Anomalies.Single().MemberId);
        Assert.Equal(member.CompanyId, result.Anomalies.Single().CompanyId);
        Assert.Equal(100, result.Anomalies.Single().ExcessTrimmed);
        Assert.All(await db.PointsExpiries.AsNoTracking().ToListAsync(), e => Assert.Equal(0, e.RemainingPoints));
    }

    [Fact]
    public async Task Backfill_MigratedMember_TreatsImportedLotsAsSpendableFromOpeningBalance()
    {
        await using var db = CreateContext();
        var opening = DateTime.UtcNow.AddMonths(-2);
        var (member, _) = await SeedAsync(db, usable: 40, qivosId: Guid.NewGuid(), memberCreatedAt: opening);
        db.MemberTransactions.AddRange(
            new MemberTransaction { MemberId = member.Id, TransactionKind = "ManualAdjustment", Points = 100,
                Notes = PointsExpiryBackfillService.MigrationOpeningBalanceNote, CreatedAt = opening },
            new MemberTransaction { MemberId = member.Id, TransactionKind = "PointsRedeemed", Points = -60, CreatedAt = opening.AddDays(10) });
        // Expiry migration run after the member had already redeemed.
        db.PointsExpiries.Add(Lot(member.Id, 100, null, DateTime.UtcNow.AddMonths(4), opening.AddDays(20)));
        await db.SaveChangesAsync();

        var result = await CreateBackfill(db).RunAsync();

        Assert.Equal(0, result.AnomalyCount);
        Assert.Equal(40, (await db.PointsExpiries.AsNoTracking().SingleAsync()).RemainingPoints);
    }
}
