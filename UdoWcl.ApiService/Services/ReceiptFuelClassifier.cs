using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.EngineNo9;
using UdoWcl.Models.Data;

namespace UdoWcl.ApiService.Services;

/// <summary>The fuel code and litres a receipt is processed with, or the reason it is rejected.</summary>
public record ReceiptFuel(string? FuelCode, double Litres, string? RejectReason = null);

/// <summary>
/// Decides which receipt lines are fuel. Parsers cannot do this because it depends on the company's
/// <c>CompanyFuelCode</c> registry; units are not reliable (providers may report fuel in pieces).
/// </summary>
public static class ReceiptFuelClassifier
{
    public const string MixedFuelCodes = "MixedFuelCodes";

    public static async Task<ReceiptFuel> ClassifyAsync(
        AppDbContext db, int companyId, ScanResult scan, CancellationToken ct = default)
    {
        // AADE receipts have no lines; the parser's own values are all there is.
        if (scan.Lines.Count == 0)
            return new ReceiptFuel(scan.FuelCode, scan.Litres);

        // Codes registered for one store count company-wide, matching PointsEngine.EarnAsync.
        var registry = await db.CompanyFuelCodes
            .Where(c => c.CompanyId == companyId)
            .Select(c => c.FuelCode)
            .ToListAsync(ct);

        return Classify(scan, registry);
    }

    public static ReceiptFuel Classify(ScanResult scan, IReadOnlyCollection<string> fuelRegistry)
    {
        if (scan.Lines.Count == 0)
            return new ReceiptFuel(scan.FuelCode, scan.Litres);

        // Without a registry fuel cannot be told apart from shop items, so keep the parser's values.
        if (fuelRegistry.Count == 0)
            return RejectsMixedFuels(scan) && DistinctCodes(scan.Lines) > 1
                ? new ReceiptFuel(scan.FuelCode, scan.Litres, MixedFuelCodes)
                : new ReceiptFuel(scan.FuelCode, scan.Litres);

        var codes = fuelRegistry.Select(c => c.Trim()).ToHashSet(StringComparer.Ordinal);
        var fuelLines = scan.Lines.Where(l => codes.Contains(l.Description.Trim())).ToList();

        if (fuelLines.Count == 0)
            return new ReceiptFuel(scan.FuelCode, 0d);

        // One rule is applied per receipt, so only the first fuel's litres may count towards it.
        var fuelCode = fuelLines[0].Description.Trim();
        var litres = fuelLines.Where(l => l.Description.Trim() == fuelCode).Sum(l => l.Quantity);

        return RejectsMixedFuels(scan) && DistinctCodes(fuelLines) > 1
            ? new ReceiptFuel(fuelCode, litres, MixedFuelCodes)
            : new ReceiptFuel(fuelCode, litres);
    }

    // Only ESKAP has ever rejected receipts with two fuels; the other providers accept them.
    private static bool RejectsMixedFuels(ScanResult scan) => scan.Provider == "eskap";

    private static int DistinctCodes(IEnumerable<ScanLine> lines) =>
        lines.Select(l => l.Description.Trim())
             .Where(d => d.Length > 0)
             .Distinct(StringComparer.Ordinal)
             .Count();
}
