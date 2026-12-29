using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.DTOs;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;
using UdoWcl.Models.Enums;

namespace UdoWcl.ApiService.Services;

public interface IReceiptLineService
{
    /// <summary>The stored lines of one receipt, or null when the receipt is not the company's.</summary>
    Task<ReceiptLinesDto?> GetLinesAsync(int companyId, string receiptId, CancellationToken ct = default);

    /// <summary>Per provider, how many recently scanned receipts have lines and how many add up.</summary>
    Task<List<LineCoverageDto>> GetCoverageAsync(int companyId, int days, CancellationToken ct = default);

    Task<PagedResult<CompanyProductDto>> GetProductsAsync(
        int companyId, string? search, int page, int pageSize, CancellationToken ct = default);

    /// <summary>Clears a product's name for good; later scans of it stay nameless. False when not found.</summary>
    Task<bool> RemoveProductNameAsync(
        int companyId, int productId, string? userId, string? ipAddress, CancellationToken ct = default);
}

public class ReceiptLineService(AppDbContext db) : IReceiptLineService
{
    public async Task<ReceiptLinesDto?> GetLinesAsync(int companyId, string receiptId, CancellationToken ct = default) =>
        await db.Receipts
            .AsNoTracking()
            .Where(r => r.Id == receiptId && r.Store.CompanyId == companyId)
            .Select(r => new ReceiptLinesDto(
                r.DocumentType,
                r.LineCount,
                r.LinesStatus.ToString(),
                r.Lines
                    .OrderBy(l => l.LineNumber)
                    .Select(l => new ReceiptLineDto(
                        l.LineNumber, l.Product!.Name, l.Quantity, l.UnitCode,
                        l.NetAmount, l.VatPercent, l.VatAmount, l.GrossAmount))
                    .ToList()))
            .FirstOrDefaultAsync(ct);

    public async Task<List<LineCoverageDto>> GetCoverageAsync(int companyId, int days, CancellationToken ct = default)
    {
        var since = DateTime.UtcNow.AddDays(-days);
        var rows = await db.Receipts
            .Where(r => r.Store.CompanyId == companyId && r.CreatedAt >= since && r.LineCount != null)
            .GroupBy(r => r.Provider)
            .Select(g => new
            {
                Provider = g.Key,
                Receipts = g.Count(),
                WithLines = g.Count(r => r.LineCount > 0),
                Reconciled = g.Count(r => r.LinesStatus == ReceiptLinesStatus.Reconciled)
            })
            .ToListAsync(ct);

        return rows
            .OrderByDescending(r => r.Receipts)
            .Select(r => new LineCoverageDto(r.Provider, r.Receipts, r.WithLines, r.Reconciled))
            .ToList();
    }

    public async Task<PagedResult<CompanyProductDto>> GetProductsAsync(
        int companyId, string? search, int page, int pageSize, CancellationToken ct = default)
    {
        var query = db.CompanyProducts.AsNoTracking()
            .Where(p => p.CompanyId == companyId && p.Name != null);

        var term = ProductNameNormalizer.Normalize(search);
        if (term.Length > 0)
            query = query.Where(p => p.NormalizedName!.Contains(term));

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderBy(p => p.NormalizedName).ThenBy(p => p.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(p => new CompanyProductDto(
                p.Id, p.Name!, p.CreatedAt, db.ReceiptLines.Count(l => l.ProductId == p.Id)))
            .ToListAsync(ct);

        return new PagedResult<CompanyProductDto>(items, total, page, pageSize);
    }

    public async Task<bool> RemoveProductNameAsync(
        int companyId, int productId, string? userId, string? ipAddress, CancellationToken ct = default)
    {
        var product = await db.CompanyProducts
            .FirstOrDefaultAsync(p => p.Id == productId && p.CompanyId == companyId && p.Name != null, ct);
        if (product is null)
            return false;

        product.Name = null;
        product.NormalizedName = null;

        // Written by hand, with the id only: an automatic audit row would keep the very name being removed.
        db.AuditLogs.Add(new AuditLog
        {
            CompanyId  = companyId,
            UserId     = userId,
            Action     = "RemoveName",
            EntityName = nameof(CompanyProduct),
            EntityId   = productId.ToString(),
            IpAddress  = ipAddress,
            CreatedAt  = DateTime.UtcNow
        });
        await db.SaveChangesAsync(ct);
        return true;
    }
}
