using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.DTOs;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Services;

public interface ICreditNoteService
{
    Task<CreditNoteGroupsDto> GetGroupsAsync(int companyId, CancellationToken ct = default);

    /// <summary>Null when the group is not one of the two credit-note regions for this company.</summary>
    Task<IReadOnlyList<CreditNoteStoreOptionDto>?> GetStoresAsync(
        int companyId, int groupId, int year, int month, CancellationToken ct = default);

    /// <summary>Null when the group or store is outside the filtered credit-note set.</summary>
    Task<CreditNoteReportDto?> GetReportAsync(
        int companyId, int groupId, int storeId, int year, int month, CancellationToken ct = default);
}

public class CreditNoteService(AppDbContext db) : ICreditNoteService
{
    public async Task<CreditNoteGroupsDto> GetGroupsAsync(int companyId, CancellationToken ct = default)
    {
        var groups = await db.StoreGroups.AsNoTracking()
            .Where(g => g.CompanyId == companyId
                        && g.IsActive
                        && (g.Name == CreditNotePeriod.North || g.Name == CreditNotePeriod.South))
            .OrderBy(g => g.Name == CreditNotePeriod.North ? 0 : 1)
            .ThenBy(g => g.Id)
            .Select(g => new CreditNoteGroupOptionDto(g.Id, g.Name))
            .ToListAsync(ct);

        var (defaultYear, defaultMonth) = CreditNotePeriod.PreviousMonth();
        var currentYear = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, CreditNotePeriod.GreekTimeZone).Year;
        return new CreditNoteGroupsDto(groups, defaultYear, defaultMonth, currentYear);
    }

    public async Task<IReadOnlyList<CreditNoteStoreOptionDto>?> GetStoresAsync(
        int companyId, int groupId, int year, int month, CancellationToken ct = default)
    {
        if (!CreditNotePeriod.IsValidMonth(year, month))
            return null;
        if (await FindGroupAsync(companyId, groupId, ct) is null)
            return null;

        var rows = await Eligible(companyId, groupId, year, month)
            .Where(r => r.RedeemedAtStoreId != null)
            .Select(r => new { Id = r.RedeemedAtStoreId!.Value, Name = r.RedeemedAtStore!.BusinessName })
            .Distinct()
            .OrderBy(s => s.Name)
            .ToListAsync(ct);

        return rows.Select(s => new CreditNoteStoreOptionDto(s.Id, s.Name)).ToList();
    }

    public async Task<CreditNoteReportDto?> GetReportAsync(
        int companyId, int groupId, int storeId, int year, int month, CancellationToken ct = default)
    {
        if (!CreditNotePeriod.IsValidMonth(year, month))
            return null;

        var group = await FindGroupAsync(companyId, groupId, ct);
        if (group is null)
            return null;

        var rows = await Eligible(companyId, groupId, year, month)
            .Where(r => r.RedeemedAtStoreId == storeId)
            .Select(r => new CreditNoteRow(
                r.Id,
                r.RewardType.Name,
                r.CouponCode,
                r.UsedAt!.Value,
                r.Value,
                r.RedeemedAtStore!.BusinessName))
            .ToListAsync(ct);

        if (rows.Count == 0)
            return null;

        var summary = rows
            .GroupBy(r => r.CouponName)
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                var total = g.Sum(x => x.Value);
                return new CreditNoteSummaryRowDto(
                    g.Key,
                    g.Count(),
                    total,
                    CreditNotePeriod.CreditInvoiceValue(total));
            })
            .ToList();

        var details = rows
            .OrderBy(r => r.UsedAt)
            .ThenBy(r => r.Id)
            .Select((r, i) => new CreditNoteDetailRowDto(
                i + 1,
                r.CouponName,
                r.CouponCode,
                DateTime.SpecifyKind(r.UsedAt, DateTimeKind.Utc),
                r.Value))
            .ToList();

        return new CreditNoteReportDto(
            rows[0].StoreName,
            group.Name,
            year,
            month,
            summary.Sum(s => s.Count),
            summary.Sum(s => s.TotalValue),
            summary.Sum(s => s.CreditValue),
            summary,
            details);
    }

    private Task<StoreGroup?> FindGroupAsync(int companyId, int groupId, CancellationToken ct) =>
        db.StoreGroups.AsNoTracking().FirstOrDefaultAsync(g =>
            g.Id == groupId
            && g.CompanyId == companyId
            && g.IsActive
            && (g.Name == CreditNotePeriod.North || g.Name == CreditNotePeriod.South), ct);

    private IQueryable<Redemption> Eligible(int companyId, int groupId, int year, int month)
    {
        var (start, end) = CreditNotePeriod.ToUtcRange(year, month);
        return db.Redemptions.AsNoTracking().Where(r =>
            r.Status == "Used"
            && r.UsedAt >= start
            && r.UsedAt < end
            && r.RedeemedAtStoreId != null
            && r.RewardType.RewardKind == "Coupon"
            && r.RewardType.MemberCategoryId == null
            && r.RewardType.CompanyId == companyId
            && r.Member.CompanyId == companyId
            && r.RedeemedAtStore!.CompanyId == companyId
            && r.RedeemedAtStore.StoreStoreGroups.Any(link =>
                link.StoreGroupId == groupId
                && link.StoreGroup.CompanyId == companyId
                && (link.StoreGroup.Name == CreditNotePeriod.North
                    || link.StoreGroup.Name == CreditNotePeriod.South)));
    }

    private sealed record CreditNoteRow(
        int Id, string CouponName, string? CouponCode, DateTime UsedAt, decimal Value, string StoreName);
}

/// <summary>
/// Greek local month bounds and the single credit-invoice figure (coupon value / 2).
/// </summary>
public static class CreditNotePeriod
{
    public const string North = "ΒΟΡΡΑΣ";
    public const string South = "ΝΟΤΟΣ";

    public static TimeZoneInfo GreekTimeZone => _tz ??= ResolveGreekTimeZone();
    private static TimeZoneInfo? _tz;

    public static bool IsValidMonth(int year, int month) =>
        month is >= 1 and <= 12 && year is >= 2000 and <= 2100;

    /// <summary>Company share of a coupon total. Rounded half-away-from-zero to 2 decimals.</summary>
    public static decimal CreditInvoiceValue(decimal couponValue) =>
        Math.Round(couponValue / 2m, 2, MidpointRounding.AwayFromZero);

    public static (int Year, int Month) PreviousMonth(DateTime? utcNow = null)
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(utcNow ?? DateTime.UtcNow, GreekTimeZone);
        var previous = new DateTime(local.Year, local.Month, 1).AddMonths(-1);
        return (previous.Year, previous.Month);
    }

    public static (DateTime StartUtc, DateTime EndUtc) ToUtcRange(int year, int month)
    {
        if (!IsValidMonth(year, month))
            throw new ArgumentOutOfRangeException(nameof(month));

        var startLocal = new DateTime(year, month, 1, 0, 0, 0, DateTimeKind.Unspecified);
        var endLocal = startLocal.AddMonths(1);
        return (
            TimeZoneInfo.ConvertTimeToUtc(startLocal, GreekTimeZone),
            TimeZoneInfo.ConvertTimeToUtc(endLocal, GreekTimeZone));
    }

    private static TimeZoneInfo ResolveGreekTimeZone()
    {
        foreach (var id in new[] { "Europe/Athens", "GTB Standard Time" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (TimeZoneNotFoundException) { }
            catch (InvalidTimeZoneException) { }
        }

        throw new TimeZoneNotFoundException("Greek time zone was not found.");
    }
}
