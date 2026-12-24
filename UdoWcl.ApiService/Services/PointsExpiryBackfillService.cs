using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.DTOs;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Services;

/// <summary>
/// Side-effect-free replay of a member's history that works out how many points are left in each
/// <see cref="PointsExpiry"/> lot, using the same rule as the live engine: every spend consumes the
/// open lots soonest-expiring first; whatever they cannot cover came from non-expiring points.
/// </summary>
public static class ExpiryLotReplay
{
    /// <param name="AvailableFrom">When the lot's points became spendable.</param>
    /// <param name="ClosedAt">When the expiry job closed the lot; null while still open.</param>
    public sealed record Lot(int Id, int Points, DateTime AvailableFrom, DateTime ExpiresAt, DateTime CreatedAt, DateTime? ClosedAt);

    public sealed record Debit(DateTime At, int Amount);

    /// <param name="Remaining">Lot id → remaining points (0 for closed lots).</param>
    /// <param name="ExcessTrimmed">Points trimmed from open lots so they never exceed the balance.</param>
    public sealed record Result(IReadOnlyDictionary<int, int> Remaining, int ExcessTrimmed);

    public static Result Compute(IReadOnlyList<Lot> lots, IReadOnlyList<Debit> debits, int currentBalance)
    {
        // Same timestamp: open lots first, then spends, then closes.
        var events = new List<(DateTime At, int Order, Lot? Lot, int Amount)>();
        foreach (var lot in lots)
        {
            events.Add((lot.AvailableFrom, 0, lot, 0));
            if (lot.ClosedAt is { } closedAt)
                events.Add((closedAt, 2, lot, 0));
        }
        foreach (var debit in debits)
            events.Add((debit.At, 1, null, debit.Amount));

        var remaining = new Dictionary<int, int>();
        var open = new List<Lot>();

        foreach (var e in events.OrderBy(e => e.At).ThenBy(e => e.Order))
        {
            switch (e.Order)
            {
                case 0:
                    remaining[e.Lot!.Id] = e.Lot.Points;
                    open.Add(e.Lot);
                    break;
                case 1:
                    var amount = e.Amount;
                    foreach (var lot in Fifo(open))
                    {
                        if (amount <= 0) break;
                        var take = Math.Min(amount, remaining[lot.Id]);
                        remaining[lot.Id] -= take;
                        amount -= take;
                    }
                    break;
                case 2:
                    remaining[e.Lot!.Id] = 0;
                    open.Remove(e.Lot);
                    break;
            }
        }

        // Open lots can never hold more than the member actually has.
        var excess = open.Sum(l => remaining[l.Id]) - Math.Max(currentBalance, 0);
        var trimmed = Math.Max(excess, 0);
        foreach (var lot in Fifo(open))
        {
            if (excess <= 0) break;
            var take = Math.Min(excess, remaining[lot.Id]);
            remaining[lot.Id] -= take;
            excess -= take;
        }

        return new Result(remaining, trimmed);
    }

    private static IEnumerable<Lot> Fifo(IEnumerable<Lot> lots) =>
        lots.OrderBy(l => l.ExpiresAt).ThenBy(l => l.CreatedAt).ThenBy(l => l.Id).ToList();
}

/// <summary>
/// One-time (idempotent, re-runnable) rebuild of <see cref="PointsExpiry.RemainingPoints"/> for lots
/// created before FIFO consumption existed. Replays each member's <see cref="MemberTransaction"/>
/// ledger through <see cref="ExpiryLotReplay"/> and rewrites all of that member's lots.
/// Until a member is rebuilt, PointsExpiryJob skips their NULL lots.
/// </summary>
public class PointsExpiryBackfillService(AppDbContext db, ILogger<PointsExpiryBackfillService> logger)
{
    /// <summary>Notes stamped on the Qivos opening-balance ManualAdjustment.</summary>
    public const string MigrationOpeningBalanceNote = "εκ μεταφοράς";

    private const int MaxAnomalies = 200;
    private const int MaxErrors = 50;
    private static readonly TimeSpan LotToEarnMatchWindow = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Rebuilds every member that still has a lot with NULL RemainingPoints, or only
    /// <paramref name="memberId"/> when given (forced, even if already rebuilt).
    /// </summary>
    public async Task<PointsExpiryBackfillResultDto> RunAsync(
        bool dryRun = false, int? memberId = null, CancellationToken ct = default)
    {
        List<int> memberIds = memberId is int id
            ? [id]
            : await db.PointsExpiries
                .Where(e => e.RemainingPoints == null)
                .Select(e => e.MemberId)
                .Distinct()
                .OrderBy(x => x)
                .ToListAsync(ct);

        return await RebuildMembersAsync(memberIds, dryRun, ct);
    }

    public async Task<PointsExpiryBackfillResultDto> RebuildMembersAsync(
        IEnumerable<int> memberIds, bool dryRun, CancellationToken ct = default)
    {
        int processed = 0, lotsUpdated = 0, anomalyCount = 0;
        long released = 0;
        var anomalies = new List<PointsExpiryBackfillAnomalyDto>();
        var errors = new List<string>();

        foreach (var memberId in memberIds.Distinct())
        {
            const int maxAttempts = 2;
            for (var attempt = 1; attempt <= maxAttempts; attempt++)
            {
                db.ChangeTracker.Clear();
                try
                {
                    var outcome = await RebuildMemberAsync(memberId, dryRun, ct);
                    if (outcome is null) break;

                    processed++;
                    lotsUpdated += outcome.Value.LotsUpdated;
                    released    += outcome.Value.Released;
                    if (outcome.Value.ExcessTrimmed > 0)
                    {
                        anomalyCount++;
                        if (anomalies.Count < MaxAnomalies)
                            anomalies.Add(new PointsExpiryBackfillAnomalyDto(memberId, outcome.Value.CompanyId,
                                outcome.Value.ExcessTrimmed, "OpenLotsExceededBalance"));
                    }
                    break;
                }
                catch (DbUpdateConcurrencyException) when (attempt < maxAttempts)
                {
                    // A live spend touched this member meanwhile — replay again on fresh data.
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "PointsExpiryBackfill: member {MemberId} failed", memberId);
                    if (errors.Count < MaxErrors)
                        errors.Add($"Member {memberId}: {ex.GetBaseException().Message}");
                    break;
                }
            }
        }

        db.ChangeTracker.Clear();

        logger.LogInformation(
            "PointsExpiryBackfill: dryRun={DryRun} members={Members} lotsUpdated={Lots} released={Released} anomalies={Anomalies} errors={Errors}",
            dryRun, processed, lotsUpdated, released, anomalyCount, errors.Count);

        return new PointsExpiryBackfillResultDto(dryRun, processed, lotsUpdated, released, anomalyCount, anomalies, errors);
    }

    private async Task<(int CompanyId, int LotsUpdated, long Released, int ExcessTrimmed)?> RebuildMemberAsync(
        int memberId, bool dryRun, CancellationToken ct)
    {
        var member = await db.Members.FirstOrDefaultAsync(m => m.Id == memberId, ct);
        if (member is null) return null;

        var lots = await db.PointsExpiries.Where(e => e.MemberId == memberId).ToListAsync(ct);
        if (lots.Count == 0) return (member.CompanyId, 0, 0, 0);

        var txs = await db.MemberTransactions.AsNoTracking()
            .Where(t => t.MemberId == memberId)
            .OrderBy(t => t.CreatedAt).ThenBy(t => t.Id)
            .Select(t => new { t.Id, t.TransactionKind, t.Points, t.Notes, t.CreatedAt })
            .ToListAsync(ct);

        var debits = txs
            .Where(t => t.Points < 0 && t.TransactionKind != "PointsExpired")
            .Select(t => new ExpiryLotReplay.Debit(t.CreatedAt, -t.Points))
            .ToList();

        // Migrated (Qivos) lots are stamped with the migration run time, which may be later than
        // the member's first spends. Their points were spendable from the opening balance on, so
        // any lot that does not correspond to an earn in this platform is treated as such.
        DateTime? openingAt = null;
        var earnCandidates = new List<(int Id, int Points, DateTime At)>();
        if (member.QivosId is not null)
        {
            var opening = txs.FirstOrDefault(t => t.TransactionKind == "ManualAdjustment"
                                               && t.Points > 0 && t.Notes == MigrationOpeningBalanceNote);
            openingAt = opening?.CreatedAt ?? member.CreatedAt;
            earnCandidates = txs
                .Where(t => t.Points > 0 && t.Id != opening?.Id)
                .Select(t => (t.Id, t.Points, t.CreatedAt))
                .ToList();
        }

        var replayLots = new List<ExpiryLotReplay.Lot>(lots.Count);
        foreach (var lot in lots)
        {
            var availableFrom = lot.CreatedAt;
            if (openingAt is { } opened)
            {
                var match = earnCandidates.FindIndex(c => c.Points == lot.Points
                    && (c.At - lot.CreatedAt).Duration() <= LotToEarnMatchWindow);
                if (match >= 0)
                    earnCandidates.RemoveAt(match);
                else if (opened < availableFrom)
                    availableFrom = opened;
            }

            DateTime? closedAt = lot.IsExpired ? lot.ProcessedAt ?? lot.ExpiresAt : null;
            replayLots.Add(new ExpiryLotReplay.Lot(lot.Id, lot.Points, availableFrom, lot.ExpiresAt, lot.CreatedAt, closedAt));
        }

        var result = ExpiryLotReplay.Compute(replayLots, debits, member.TotalUsablePoints);

        int updated = 0;
        long released = 0;
        foreach (var lot in lots)
        {
            var remaining = result.Remaining[lot.Id];
            if (lot.RemainingPoints != remaining) updated++;
            if (!lot.IsExpired) released += lot.Points - remaining;
            lot.RemainingPoints = remaining;
        }

        if (!dryRun && updated > 0)
        {
            // Touch the member row so its xmin concurrency token detects a spend that
            // committed between our read and this save (that spend would then be missing
            // from the replay); the caller retries on DbUpdateConcurrencyException.
            member.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
        }

        return (member.CompanyId, updated, released, result.ExcessTrimmed);
    }
}
