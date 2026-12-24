using UdoWcl.Models.Entities.Base;

namespace UdoWcl.Models.Entities;

/// <summary>
/// In-app Home carousel promotion card (not messaging — that is <see cref="Campaign"/>).
/// </summary>
public class Promotion : BaseEntity
{
    public int Id { get; set; }
    public int CompanyId { get; set; }

    public string Title { get; set; } = null!;
    public string? Subtitle { get; set; }
    public string? BadgeLabel { get; set; }

    /// <summary>Full-size hero image for the promotion detail popup.</summary>
    public string? ImageUrl { get; set; }

    /// <summary>Small card image for the Home carousel; falls back to <see cref="ImageUrl"/>.</summary>
    public string? ThumbnailUrl { get; set; }

    /// <summary>null = visible to all member tiers.</summary>
    public int? MemberCategoryId { get; set; }

    public bool IsActive { get; set; } = true;
    public DateTime StartsAt { get; set; } = DateTime.UtcNow;
    public DateTime? EndsAt { get; set; }
    public int SortOrder { get; set; }

    /// <summary>
    /// None | OpenReward | OpenRewards | OpenStores | OpenUrl
    /// </summary>
    public string ActionType { get; set; } = "None";

    /// <summary>Required when ActionType = OpenReward. FK to RewardType (coupon/gift/discount).</summary>
    public int? ActionRewardTypeId { get; set; }

    /// <summary>Required when ActionType = OpenUrl.</summary>
    public string? ActionUrl { get; set; }

    public Company Company { get; set; } = null!;
    public MemberCategory? MemberCategory { get; set; }
    public RewardType? ActionRewardType { get; set; }
}
