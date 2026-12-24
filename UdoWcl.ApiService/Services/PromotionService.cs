using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.DTOs;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Services;

public class PromotionService(AppDbContext db) : IPromotionService
{
    private static readonly HashSet<string> ValidActionTypes =
    [
        "None", "OpenReward", "OpenRewards", "OpenStores", "OpenUrl"
    ];

    public async Task<IReadOnlyList<PromotionDto>> GetActiveAsync(
        int companyId, int? memberCategoryId, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var query = db.Promotions
            .AsNoTracking()
            .Include(p => p.MemberCategory)
            .Include(p => p.ActionRewardType)
            .Where(p => p.CompanyId == companyId
                     && p.IsActive
                     && p.StartsAt <= now
                     && (p.EndsAt == null || p.EndsAt >= now)
                     && (p.MemberCategoryId == null || p.MemberCategoryId == memberCategoryId));

        var list = await query
            .OrderBy(p => p.SortOrder)
            .ThenByDescending(p => p.StartsAt)
            .ToListAsync(ct);

        return list.Select(Map).ToList();
    }

    public async Task<IReadOnlyList<PromotionDto>> GetAllAsync(int companyId, CancellationToken ct = default)
    {
        var list = await db.Promotions
            .AsNoTracking()
            .Include(p => p.MemberCategory)
            .Include(p => p.ActionRewardType)
            .Where(p => p.CompanyId == companyId)
            .OrderBy(p => p.SortOrder)
            .ThenByDescending(p => p.StartsAt)
            .ToListAsync(ct);

        return list.Select(Map).ToList();
    }

    public async Task<PromotionDto?> GetByIdAsync(int companyId, int id, CancellationToken ct = default)
    {
        var entity = await db.Promotions
            .AsNoTracking()
            .Include(p => p.MemberCategory)
            .Include(p => p.ActionRewardType)
            .FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == companyId, ct);

        return entity is null ? null : Map(entity);
    }

    public async Task<PromotionDto> CreateAsync(int companyId, SavePromotionRequest request, CancellationToken ct = default)
    {
        var normalized = await NormalizeAndValidateAsync(companyId, request, ct);

        var entity = new Promotion
        {
            CompanyId = companyId,
            Title = normalized.Title.Trim(),
            Subtitle = NullIfWhiteSpace(normalized.Subtitle),
            BadgeLabel = NullIfWhiteSpace(normalized.BadgeLabel),
            ImageUrl = NullIfWhiteSpace(normalized.ImageUrl),
            ThumbnailUrl = NullIfWhiteSpace(normalized.ThumbnailUrl),
            MemberCategoryId = normalized.MemberCategoryId,
            IsActive = normalized.IsActive,
            StartsAt = (normalized.StartsAt ?? DateTime.UtcNow).ToUtc(),
            EndsAt = normalized.EndsAt.ToUtc(),
            SortOrder = normalized.SortOrder,
            ActionType = normalized.ActionType,
            ActionRewardTypeId = normalized.ActionRewardTypeId,
            ActionUrl = normalized.ActionUrl
        };

        db.Promotions.Add(entity);
        await db.SaveChangesAsync(ct);

        return (await GetByIdAsync(companyId, entity.Id, ct))!;
    }

    public async Task<PromotionDto> UpdateAsync(int companyId, int id, SavePromotionRequest request, CancellationToken ct = default)
    {
        var entity = await db.Promotions
            .FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == companyId, ct)
            ?? throw new KeyNotFoundException("Promotion not found.");

        var normalized = await NormalizeAndValidateAsync(companyId, request, ct);

        entity.Title = normalized.Title.Trim();
        entity.Subtitle = NullIfWhiteSpace(normalized.Subtitle);
        entity.BadgeLabel = NullIfWhiteSpace(normalized.BadgeLabel);
        entity.ImageUrl = NullIfWhiteSpace(normalized.ImageUrl);
        entity.ThumbnailUrl = NullIfWhiteSpace(normalized.ThumbnailUrl);
        entity.MemberCategoryId = normalized.MemberCategoryId;
        entity.IsActive = normalized.IsActive;
        entity.StartsAt = (normalized.StartsAt ?? entity.StartsAt).ToUtc();
        entity.EndsAt = normalized.EndsAt.ToUtc();
        entity.SortOrder = normalized.SortOrder;
        entity.ActionType = normalized.ActionType;
        entity.ActionRewardTypeId = normalized.ActionRewardTypeId;
        entity.ActionUrl = normalized.ActionUrl;

        await db.SaveChangesAsync(ct);
        return (await GetByIdAsync(companyId, entity.Id, ct))!;
    }

    public async Task DeleteAsync(int companyId, int id, CancellationToken ct = default)
    {
        var entity = await db.Promotions
            .FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == companyId, ct)
            ?? throw new KeyNotFoundException("Promotion not found.");

        // Soft-delete keeps history for operators.
        entity.IsActive = false;
        await db.SaveChangesAsync(ct);
    }

    private async Task<SavePromotionRequest> NormalizeAndValidateAsync(
        int companyId, SavePromotionRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Title))
            throw new ArgumentException("Title is required.");

        var actionType = string.IsNullOrWhiteSpace(request.ActionType)
            ? "None"
            : request.ActionType.Trim();

        if (!ValidActionTypes.Contains(actionType))
            throw new ArgumentException(
                $"Invalid ActionType '{actionType}'. Allowed: {string.Join(", ", ValidActionTypes)}");

        int? memberCategoryId = request.MemberCategoryId;
        if (memberCategoryId.HasValue)
        {
            var tierOk = await db.MemberCategories.AnyAsync(
                c => c.Id == memberCategoryId.Value && c.CompanyId == companyId, ct);
            if (!tierOk)
                throw new ArgumentException("MemberCategoryId does not belong to this company.");
        }

        int? rewardId = null;
        string? actionUrl = null;

        switch (actionType)
        {
            case "OpenReward":
                if (!request.ActionRewardTypeId.HasValue)
                    throw new ArgumentException("ActionRewardTypeId is required when ActionType is OpenReward.");

                var reward = await db.RewardTypes.AsNoTracking()
                    .FirstOrDefaultAsync(r => r.Id == request.ActionRewardTypeId.Value && r.CompanyId == companyId, ct)
                    ?? throw new ArgumentException("ActionRewardTypeId does not belong to this company.");

                if (!reward.IsActive)
                    throw new ArgumentException("Linked reward must be active.");

                rewardId = reward.Id;
                break;

            case "OpenUrl":
                if (string.IsNullOrWhiteSpace(request.ActionUrl))
                    throw new ArgumentException("ActionUrl is required when ActionType is OpenUrl.");

                if (!Uri.TryCreate(request.ActionUrl.Trim(), UriKind.Absolute, out var uri)
                    || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                    throw new ArgumentException("ActionUrl must be an absolute http(s) URL.");

                actionUrl = uri.ToString();
                break;

            default:
                // None / OpenRewards / OpenStores — clear target fields
                rewardId = null;
                actionUrl = null;
                break;
        }

        if (request.EndsAt.HasValue && request.StartsAt.HasValue
            && request.EndsAt.ToUtc() < request.StartsAt.ToUtc())
            throw new ArgumentException("EndsAt must be on or after StartsAt.");

        return request with
        {
            ActionType = actionType,
            ActionRewardTypeId = rewardId,
            ActionUrl = actionUrl,
            MemberCategoryId = memberCategoryId,
            StartsAt = request.StartsAt.ToUtc(),
            EndsAt = request.EndsAt.ToUtc()
        };
    }

    private static PromotionDto Map(Promotion p) => new(
        p.Id,
        p.CompanyId,
        p.Title,
        p.Subtitle,
        p.BadgeLabel,
        p.ImageUrl,
        p.ThumbnailUrl,
        p.MemberCategoryId,
        p.MemberCategory?.Name,
        p.IsActive,
        p.StartsAt,
        p.EndsAt,
        p.SortOrder,
        p.ActionType,
        p.ActionRewardTypeId,
        p.ActionRewardType?.Name,
        p.ActionRewardType?.RewardKind,
        p.ActionRewardType?.PointsCost,
        p.ActionRewardType?.ThumbnailUrl ?? p.ActionRewardType?.ImageUrl,
        p.ActionUrl);

    private static string? NullIfWhiteSpace(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
