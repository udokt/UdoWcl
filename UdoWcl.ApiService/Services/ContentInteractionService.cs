using UdoWcl.ApiService.DTOs;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Services;

public interface IContentInteractionService
{
    /// <summary>
    /// Validates and persists a batch of interaction events for one member in one call. Skips
    /// (does not throw for) individually invalid entries so one bad row from a stale client
    /// doesn't discard an otherwise-good batch; returns how many rows were actually recorded.
    /// Calls SaveChangesAsync itself — this is a leaf write with no other entity to commit
    /// alongside, unlike the points/consent primitives.
    /// </summary>
    Task<int> RecordBatchAsync(int companyId, int memberId,
        IReadOnlyList<RecordInteractionRequest> interactions, CancellationToken ct = default);
}

public class ContentInteractionService(AppDbContext db) : IContentInteractionService
{
    /// <summary>How far in the past a client-supplied OccurredAt is trusted before being clamped to now.</summary>
    private static readonly TimeSpan MaxBackdate = TimeSpan.FromDays(30);

    public async Task<int> RecordBatchAsync(int companyId, int memberId,
        IReadOnlyList<RecordInteractionRequest> interactions, CancellationToken ct = default)
    {
        if (interactions.Count == 0)
            return 0;

        var now = DateTime.UtcNow;
        var rows = new List<ContentInteraction>(interactions.Count);

        foreach (var req in interactions)
        {
            if (!Enum.TryParse<ContentInteractionType>(req.ContentType, ignoreCase: true, out var contentType))
                continue;

            if (!Enum.TryParse<ContentInteractionEventType>(req.EventType, ignoreCase: true, out var eventType))
                continue;

            if (req.ContentId <= 0)
                continue;

            var occurredAt = req.OccurredAt?.ToUniversalTime() ?? now;
            // Clamp: never trust a future device clock, and don't let very old client timestamps
            // (e.g. a queued offline batch flushed weeks later) distort recent funnel reporting.
            if (occurredAt > now)
                occurredAt = now;
            else if (occurredAt < now - MaxBackdate)
                occurredAt = now - MaxBackdate;

            rows.Add(new ContentInteraction
            {
                CompanyId = companyId,
                MemberId = memberId,
                ContentType = contentType,
                ContentId = req.ContentId,
                EventType = eventType,
                StoreId = req.StoreId,
                OccurredAt = occurredAt,
                CreatedAt = now
            });
        }

        if (rows.Count == 0)
            return 0;

        db.ContentInteractions.AddRange(rows);
        await db.SaveChangesAsync(ct);
        return rows.Count;
    }
}
