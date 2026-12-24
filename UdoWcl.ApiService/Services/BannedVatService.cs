using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.DTOs;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Services;

public class BannedVatService(AppDbContext db) : IBannedVatService
{
    public async Task<IEnumerable<BannedVatDto>> GetByCompanyAsync(int companyId) =>
        await db.BannedVats
            .Where(b => b.CompanyId == companyId)
            .OrderBy(b => b.Store.BusinessName)
            .ThenBy(b => b.VatNumber)
            .Select(b => new BannedVatDto(
                b.Id, b.VatNumber, b.Comment, b.CreatedAt, b.CreatedByUserId,
                b.StoreId, b.Store.BusinessName))
            .ToListAsync();

    public async Task<BannedVatDto> CreateAsync(int companyId, CreateBannedVatRequest request, string createdByUserId)
    {
        var vat = request.VatNumber.Trim();
        var store = await db.Stores
            .Where(s => s.Id == request.StoreId && s.CompanyId == companyId)
            .Select(s => new { s.Id, s.BusinessName })
            .FirstOrDefaultAsync()
            ?? throw new InvalidOperationException("StoreNotInCompany");

        var alreadyBanned = await db.BannedVats
            .AnyAsync(b => b.StoreId == store.Id && b.VatNumber == vat);
        if (alreadyBanned)
            throw new InvalidOperationException("BannedVatAlreadyExists");

        var entry = new BannedVat
        {
            CompanyId       = companyId,
            StoreId         = store.Id,
            VatNumber       = vat,
            Comment         = request.Comment?.Trim(),
            CreatedByUserId = createdByUserId,
            CreatedAt       = DateTime.UtcNow
        };
        db.BannedVats.Add(entry);
        await db.SaveChangesAsync();
        return new BannedVatDto(entry.Id, entry.VatNumber, entry.Comment, entry.CreatedAt, entry.CreatedByUserId, store.Id, store.BusinessName);
    }

    public async Task DeleteAsync(int companyId, int id)
    {
        var entry = await db.BannedVats
            .FirstOrDefaultAsync(b => b.Id == id && b.CompanyId == companyId)
            ?? throw new KeyNotFoundException($"BannedVat {id} not found for company {companyId}");
        db.BannedVats.Remove(entry);
        await db.SaveChangesAsync();
    }
}
