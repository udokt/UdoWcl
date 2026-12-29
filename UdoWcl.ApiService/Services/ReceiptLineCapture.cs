using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.EngineNo9;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;
using UdoWcl.Models.Enums;

namespace UdoWcl.ApiService.Services;

/// <summary>
/// Copies a scan's lines onto the <see cref="Receipt"/>, as far as the company's
/// <see cref="RewardScheme.LineCaptureMode"/> allows. Capture is informational: it never changes points
/// and never causes a receipt to be refused.
/// </summary>
public static class ReceiptLineCapture
{
    private const int MaxDocumentTypeLength = 64;
    private const int MaxUnitLength = 16;
    private const decimal MaxStoredValue = 10_000_000_000_000m;

    /// <summary>
    /// Call after every validation has passed and before the scan's transaction starts. New product names are
    /// saved immediately, outside that transaction, so two scans adding the same name cannot fail each other.
    /// </summary>
    public static async Task ApplyAsync(
        AppDbContext db, int companyId, Receipt receipt, ScanResult scan, ILogger? logger = null, CancellationToken ct = default)
    {
        receipt.DocumentType = Limit(scan.DocumentType, MaxDocumentTypeLength);

        var mode = await db.RewardSchemes
            .Where(s => s.CompanyId == companyId && s.IsActive)
            .Select(s => s.LineCaptureMode)
            .FirstOrDefaultAsync(ct);
        if (mode == LineCaptureMode.Off)
            return;

        IReadOnlyDictionary<string, int> productIds = new Dictionary<string, int>();
        if (mode == LineCaptureMode.Full && scan.Lines.Count > 0)
        {
            try
            {
                productIds = await ResolveProductsAsync(db, companyId, scan.Lines, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger?.LogError(ex, "Product names of receipt {ReceiptId} could not be saved; its lines are stored without them", receipt.Id);
            }
        }

        receipt.LineCount = scan.Lines.Count;
        receipt.LinesStatus = Reconcile(scan.Lines, scan.TotalValue);
        receipt.Lines = scan.Lines
            .Select((line, i) => ToEntity(line, i + 1, productIds))
            .ToList();
    }

    /// <summary>
    /// Compares the sum of the lines' gross amounts with the receipt total, allowing one cent of rounding per
    /// line (minimum two). A line without a gross amount makes the receipt unreconciled.
    /// </summary>
    public static ReceiptLinesStatus Reconcile(IReadOnlyCollection<ScanLine> lines, decimal totalValue)
    {
        if (lines.Count == 0)
            return ReceiptLinesStatus.None;
        if (lines.Any(l => l.GrossAmount is null))
            return ReceiptLinesStatus.Unreconciled;

        var tolerance = Math.Max(0.02m, 0.01m * lines.Count);
        return Math.Abs(lines.Sum(l => l.GrossAmount!.Value) - totalValue) <= tolerance
            ? ReceiptLinesStatus.Reconciled
            : ReceiptLinesStatus.Unreconciled;
    }

    private static ReceiptLine ToEntity(ScanLine line, int number, IReadOnlyDictionary<string, int> productIds) => new()
    {
        LineNumber  = number,
        ProductId   = productIds.Count > 0
                      && productIds.TryGetValue(ProductNameNormalizer.Hash(ProductNameNormalizer.Normalize(line.Description)), out var id)
                          ? id : null,
        Quantity    = double.IsFinite(line.Quantity) && Math.Abs(line.Quantity) < (double)MaxStoredValue
                          ? decimal.Round((decimal)line.Quantity, 4) : 0m,
        UnitCode    = Limit(line.Unit, MaxUnitLength),
        NetAmount   = Bounded(line.NetAmount),
        VatPercent  = line.VatPercent is >= 0m and <= 100m ? line.VatPercent : null,
        VatAmount   = Bounded(line.VatAmount),
        GrossAmount = Bounded(line.GrossAmount)
    };

    /// <summary>Returns the product id for each name's hash, adding the names the company has not seen before.</summary>
    private static async Task<Dictionary<string, int>> ResolveProductsAsync(
        AppDbContext db, int companyId, IEnumerable<ScanLine> lines, CancellationToken ct)
    {
        var names = lines
            .Select(l => (Name: ProductNameNormalizer.Clean(l.Description), Normalized: ProductNameNormalizer.Normalize(l.Description)))
            .Where(n => n.Normalized.Length > 0)
            .GroupBy(n => ProductNameNormalizer.Hash(n.Normalized))
            .ToDictionary(g => g.Key, g => g.First());
        if (names.Count == 0)
            return [];

        var hashes = names.Keys.ToList();
        var known = await FindAsync();
        var added = false;

        foreach (var (hash, name) in names.Where(n => !known.ContainsKey(n.Key)))
        {
            // Raw SQL because EF has no insert-or-ignore: a scan that loses the race must reuse the
            // winner's row, not raise a unique violation.
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO companyproducts ("CompanyId", "NameHash", "Name", "NormalizedName", "CreatedAt")
                VALUES ({companyId}, {hash}, {name.Name}, {name.Normalized}, {DateTime.UtcNow})
                ON CONFLICT ("CompanyId", "NameHash") DO NOTHING
                """, ct);
            added = true;
        }

        return added ? await FindAsync() : known;

        Task<Dictionary<string, int>> FindAsync() => db.CompanyProducts
            .Where(p => p.CompanyId == companyId && hashes.Contains(p.NameHash))
            .ToDictionaryAsync(p => p.NameHash, p => p.Id, ct);
    }

    private static decimal? Bounded(decimal? value) =>
        value is { } v && Math.Abs(v) < MaxStoredValue ? v : null;

    private static string? Limit(string? text, int maxLength)
    {
        var clean = ProductNameNormalizer.Clean(text);
        if (clean.Length == 0) return null;
        return clean.Length <= maxLength ? clean : clean[..maxLength];
    }
}
