using System.Net.Http.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace UdoWcl.Site.Services;

public class SiteApiClient(HttpClient http, ILogger<SiteApiClient> logger, IMemoryCache cache)
{
    private static readonly MemoryCacheEntryOptions CacheOptions = new()
    {
        AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10)
    };

    public Task<List<PublicCategoryDto>> GetCategoriesAsync(int companyId) =>
        cache.GetOrCreateAsync($"public-categories-{companyId}", async entry =>
        {
            entry.SetOptions(CacheOptions);
            try
            {
                var resp = await http.GetFromJsonAsync<ApiWrapper<List<PublicCategoryDto>>>(
                    $"api/public/{companyId}/member-categories");
                return resp?.Data ?? [];
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to load member categories for company {CompanyId}", companyId);
                return [];
            }
        })!;

    public Task<List<PublicRewardTypeDto>> GetRewardTypesAsync(int companyId) =>
        cache.GetOrCreateAsync($"public-reward-types-{companyId}", async entry =>
        {
            entry.SetOptions(CacheOptions);
            try
            {
                var resp = await http.GetFromJsonAsync<ApiWrapper<List<PublicRewardTypeDto>>>(
                    $"api/public/{companyId}/reward-types");
                return resp?.Data ?? [];
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to load reward types for company {CompanyId}", companyId);
                return [];
            }
        })!;

    public async Task<LegalDocumentDto?> GetLegalDocumentAsync(string slug)
    {
        try
        {
            var resp = await http.GetFromJsonAsync<ApiWrapper<LegalDocumentDto>>($"api/legal/{slug}");
            return resp?.Data;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to load legal document '{Slug}'", slug);
            return null;
        }
    }
}

public class ApiWrapper<T>
{
    [System.Text.Json.Serialization.JsonPropertyName("success")]
    public bool Success { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("data")]
    public T? Data { get; set; }
}

public record LegalDocumentDto(
    int Id,
    string Slug,
    string Title,
    string HtmlContent,
    string Version,
    DateTime UpdatedAt);

public record PublicCategoryDto(
    int Id,
    int CompanyId,
    string Name,
    string? Description,
    string? BadgeIconUrl,
    int MinLifeTimePoints,
    int ValidationWindowMonths,
    int MemberCount,
    bool SendSmsOnTierUpgrade);

public record PublicRewardTypeDto(
    int Id,
    int CompanyId,
    string Name,
    string? Description,
    int PointsCost,
    decimal Value,
    string? SvgIcon,
    int? MemberCategoryId,
    string? MemberCategoryName,
    bool IsActive,
    DateTime? ValidFrom,
    DateTime? ValidTo,
    string RewardKind,
    string? TermsAndConditions,
    int? MaxRedemptionsPerMember,
    int? MaxIssuedPerMember,
    string? ImageUrl,
    string? ThumbnailUrl,
    string? ShortDescription,
    string? BadgeLabel,
    bool SendSmsOnRedemption);
