using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.DTOs;
using UdoWcl.Models.Data;

namespace UdoWcl.ApiService.Services.Qivos;

public class QivosService(QivosDbContext db) : IQivosService
{
    public async Task<QivosPagedResult<QivosMemberSummaryDto>> GetMembersAsync(
        string? search, int page, int pageSize)
    {
        var query = db.Members.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            query = query.Where(m =>
                (m.FirstName != null && m.FirstName.ToLower().Contains(s)) ||
                (m.LastName  != null && m.LastName.ToLower().Contains(s))  ||
                (m.TelephoneNumber != null && m.TelephoneNumber.Contains(s)) ||
                (m.Email           != null && m.Email.ToLower().Contains(s)) ||
                (m.CardNumber      != null && m.CardNumber.Contains(s)));
        }

        var total = await query.CountAsync();
        var items = await query
            .OrderBy(m => m.LastName).ThenBy(m => m.FirstName)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(m => new QivosMemberSummaryDto(
                m.MemberQid, m.FirstName, m.LastName,
                m.TelephoneNumber, m.Email, m.CardNumber,
                m.MemberCategory, m.PointBalance, m.LifetimePoints,
                m.RegistrationDate))
            .ToListAsync();

        return new QivosPagedResult<QivosMemberSummaryDto>(items, total, page, pageSize);
    }

    public async Task<QivosMemberDetailDto?> GetMemberAsync(Guid memberQid)
    {
        var m = await db.Members.AsNoTracking()
            .FirstOrDefaultAsync(x => x.MemberQid == memberQid);
        if (m is null) return null;

        return new QivosMemberDetailDto(
            m.MemberQid, m.FirstName, m.LastName, m.Gender,
            m.TelephoneNumber, m.Email, m.CardNumber,
            m.DateOfBirth, m.City, m.Region,
            m.RegistrationDate, m.RegistrationStore,
            m.MemberCategory, m.PointBalance, m.LifetimePoints,
            m.SmsOptOut, m.SmsOptOutDate,
            m.ViberOptOut, m.ViberOptOutDate,
            m.EmailOptOut, m.EmailOptOutDate);
    }

    public async Task<QivosPagedResult<QivosPointLogDto>> GetPointLogsAsync(
        Guid memberQid, int page, int pageSize)
    {
        var query = db.PointLogs.AsNoTracking()
            .Where(p => p.MemberQid == memberQid);

        var total = await query.CountAsync();
        var items = await query
            .OrderByDescending(p => p.LogDate)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(p => new QivosPointLogDto(
                p.LoyaltyMemberId, p.LogDate, p.Points, p.PointSource,
                p.ExpirationDate, p.ExpiredPoints ?? 0, p.ExpiredDate,
                p.Remarks, p.InvoiceNumber, p.InvoiceDate,
                p.StoreCode, p.TransactionStore))
            .ToListAsync();

        return new QivosPagedResult<QivosPointLogDto>(items, total, page, pageSize);
    }

    public async Task<QivosPagedResult<QivosCouponDto>> GetCouponsAsync(
        Guid memberQid, int page, int pageSize)
    {
        var query = db.Coupons.AsNoTracking()
            .Where(c => c.MemberQid == memberQid);

        var total = await query.CountAsync();
        var items = await query
            .OrderByDescending(c => c.CouponGivenDate)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(c => new QivosCouponDto(
                c.CouponId, c.CouponCode, c.CouponSetTitle,
                c.CouponGivenDate, c.CouponUsedDate, c.IsUsed))
            .ToListAsync();

        return new QivosPagedResult<QivosCouponDto>(items, total, page, pageSize);
    }

    public async Task<QivosPagedResult<QivosTransactionDto>> GetTransactionsAsync(
        Guid memberQid, int page, int pageSize)
    {
        var query = db.Transactions.AsNoTracking()
            .Where(t => t.MemberQid == memberQid);

        var total = await query.CountAsync();
        var items = await query
            .OrderByDescending(t => t.InvoiceDate)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(t => new QivosTransactionDto(
                t.Id, t.ScanInvoiceId, t.InvoiceDate, t.ScanDate,
                t.CashAmount, t.GrandTotal,
                t.StoreCode, t.TransactionStore,
                t.FuelCode, t.QrCodeUrl))
            .ToListAsync();

        return new QivosPagedResult<QivosTransactionDto>(items, total, page, pageSize);
    }

    public async Task<QivosStatsDto> GetStatsAsync()
    {
        var now   = DateTime.UtcNow;
        var cut30 = now.AddDays(-30);
        var cut60 = now.AddDays(-60);
        var cut90 = now.AddDays(-90);

        // Sequential — EF Core DbContext does not support concurrent operations
        var total = await db.Members.AsNoTracking().CountAsync();

        var active30 = await db.Transactions.AsNoTracking()
            .Where(t => t.InvoiceDate >= cut30)
            .Select(t => t.MemberQid).Distinct().CountAsync();

        var active60 = await db.Transactions.AsNoTracking()
            .Where(t => t.InvoiceDate >= cut60)
            .Select(t => t.MemberQid).Distinct().CountAsync();

        var active90 = await db.Transactions.AsNoTracking()
            .Where(t => t.InvoiceDate >= cut90)
            .Select(t => t.MemberQid).Distinct().CountAsync();

        var consentAll = await db.Members.AsNoTracking()
            .CountAsync(m => m.SmsOptOut != "YES" && m.EmailOptOut != "YES" && m.ViberOptOut != "YES");

        var consentNone = await db.Members.AsNoTracking()
            .CountAsync(m => m.SmsOptOut == "YES" && m.EmailOptOut == "YES" && m.ViberOptOut == "YES");

        var professional = await db.Members.AsNoTracking()
            .CountAsync(m => m.MemberCategory != null &&
                             m.MemberCategory.ToLower().Contains("professional"));

        var categories = (await db.Members.AsNoTracking()
            .Where(m => m.MemberCategory != null)
            .GroupBy(m => m.MemberCategory!)
            .Select(g => new { Category = g.Key, Count = g.Count() })
            .OrderByDescending(x => x.Count)
            .ToListAsync())
            .Select(x => new QivosCategoryCountDto(x.Category, x.Count))
            .ToList();

        return new QivosStatsDto(
            TotalMembers:        total,
            ActiveLast30Days:    active30,
            ActiveLast60Days:    active60,
            ActiveLast90Days:    active90,
            ConsentAll:          consentAll,
            ConsentPartial:      total - consentAll - consentNone,
            ConsentNone:         consentNone,
            ProfessionalMembers: professional,
            CategoryBreakdown:   categories
        );
    }
}
