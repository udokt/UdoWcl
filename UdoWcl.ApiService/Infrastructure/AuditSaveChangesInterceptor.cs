using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Infrastructure;

/// <summary>
/// Writes <see cref="AuditLog"/> rows for changes to loyalty-programme configuration.
/// <para>
/// Scope is deliberately narrow — only the entities in <see cref="AuditedEntities"/> are
/// recorded, because those are the settings that silently change the economics of the
/// programme (points rates, rounding, tier thresholds, earning formulas, special-offer
/// rules). Station stock (<c>SpecialOfferStore</c>) is not included. High-volume
/// transactional tables are NOT audited: they are either immutable facts (<c>Receipt</c>)
/// or already carry their own actor trail (<c>MemberTransaction.CreatedByUserId</c>).
/// </para>
/// <para>
/// Only <c>Modified</c> and <c>Deleted</c> states are captured. Inserts are omitted because
/// the created row already contains its own values plus <c>CreatedAt</c>, and the primary key
/// is not yet generated at this point in the save pipeline.
/// </para>
/// <para>
/// Known blind spot: <c>ExecuteUpdate</c>/<c>ExecuteDelete</c> bypass the change tracker and
/// are therefore invisible here. GDPR purges (<c>DeletionPurgeJob</c>) use those APIs and must
/// write their own audit rows if evidence of deletion is required. Child collections are also
/// invisible: <c>PointsRulesController</c> writes the store-exclusion audit row itself.
/// </para>
/// </summary>
public sealed class AuditSaveChangesInterceptor(
    IHttpContextAccessor httpContextAccessor,
    ILogger<AuditSaveChangesInterceptor> logger) : SaveChangesInterceptor
{
    /// <summary>Entity types whose changes are recorded. Add here to widen the scope.</summary>
    private static readonly HashSet<Type> AuditedEntities =
    [
        typeof(RewardScheme),
        typeof(MemberCategory),
        typeof(PointsRule),
        typeof(SpecialOffer),
        typeof(SpecialOfferPackage)
    ];

    /// <summary>Framework-managed columns that carry no decision-relevant information.</summary>
    private static readonly HashSet<string> IgnoredProperties =
    [
        nameof(Models.Entities.Base.BaseEntity.CreatedAt),
        nameof(Models.Entities.Base.BaseEntity.UpdatedAt)
    ];

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        if (eventData.Context is not null)
            WriteAuditEntries(eventData.Context);

        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    public override InterceptionResult<int> SavingChanges(
        DbContextEventData eventData,
        InterceptionResult<int> result)
    {
        if (eventData.Context is not null)
            WriteAuditEntries(eventData.Context);

        return base.SavingChanges(eventData, result);
    }

    private void WriteAuditEntries(DbContext context)
    {
        try
        {
            var tracked = context.ChangeTracker.Entries()
                .Where(e => (e.State == EntityState.Modified || e.State == EntityState.Deleted)
                            && AuditedEntities.Contains(e.Entity.GetType()))
                .ToList();

            if (tracked.Count == 0)
                return;

            var userId = ResolveUserId();
            var ipAddress = httpContextAccessor.HttpContext?.Connection.RemoteIpAddress?.ToString();

            foreach (var entry in tracked)
            {
                var audit = BuildAuditLog(entry, userId, ipAddress);
                if (audit is not null)
                    context.Add(audit);
            }
        }
        catch (Exception ex)
        {
            // Auditing must never block a legitimate configuration change.
            logger.LogError(ex, "AuditSaveChangesInterceptor: failed to build audit entries");
        }
    }

    private static AuditLog? BuildAuditLog(EntityEntry entry, string? userId, string? ipAddress)
    {
        var isDelete = entry.State == EntityState.Deleted;

        var oldValues = new Dictionary<string, object?>();
        var newValues = new Dictionary<string, object?>();

        foreach (var property in entry.Properties)
        {
            var name = property.Metadata.Name;
            if (IgnoredProperties.Contains(name))
                continue;

            if (isDelete)
            {
                oldValues[name] = property.OriginalValue;
            }
            else if (property.IsModified && !Equals(property.OriginalValue, property.CurrentValue))
            {
                oldValues[name] = property.OriginalValue;
                newValues[name] = property.CurrentValue;
            }
        }

        // An update that touched nothing but UpdatedAt is not worth a row.
        if (oldValues.Count == 0)
            return null;

        return new AuditLog
        {
            CompanyId  = TryGetCompanyId(entry),
            UserId     = userId,
            Action     = isDelete ? "Delete" : "Update",
            EntityName = entry.Entity.GetType().Name,
            EntityId   = GetPrimaryKey(entry),
            OldValues  = JsonSerializer.Serialize(oldValues),
            NewValues  = isDelete ? null : JsonSerializer.Serialize(newValues),
            IpAddress  = ipAddress,
            CreatedAt  = DateTime.UtcNow
        };
    }

    private static int? TryGetCompanyId(EntityEntry entry)
    {
        var property = entry.Properties
            .FirstOrDefault(p => p.Metadata.Name == "CompanyId");

        if (property is null)
            return null;

        // On delete the current value is unreliable — prefer the original.
        var value = entry.State == EntityState.Deleted
            ? property.OriginalValue
            : property.CurrentValue;

        return value as int?;
    }

    private static string? GetPrimaryKey(EntityEntry entry)
    {
        var key = entry.Metadata.FindPrimaryKey();
        if (key is null)
            return null;

        var values = key.Properties
            .Select(p => entry.Property(p.Name).OriginalValue?.ToString() ?? string.Empty);

        return string.Join(",", values);
    }

    /// <summary>
    /// Resolves the acting user. Background jobs have no HTTP context, so they are stamped
    /// with a sentinel rather than null — a null therefore means "capture failed", not "job".
    /// </summary>
    private string? ResolveUserId()
    {
        var user = httpContextAccessor.HttpContext?.User;
        if (user?.Identity?.IsAuthenticated != true)
            return httpContextAccessor.HttpContext is null ? "system" : null;

        return user.FindFirstValue(ClaimTypes.NameIdentifier)
               ?? user.FindFirstValue("sub");
    }
}
