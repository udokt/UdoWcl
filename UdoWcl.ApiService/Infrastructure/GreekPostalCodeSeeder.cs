using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Infrastructure;

public static class GreekPostalCodeSeeder
{
    private static readonly JsonSerializerOptions _json = new() { PropertyNameCaseInsensitive = true };

    /// <summary>
    /// Seeds Greek postal codes from the embedded JSON resource if the table is empty.
    /// Full dataset source: https://github.com/drk1wi/postalcodesGR
    /// </summary>
    public static async Task SeedAsync(AppDbContext db, ILogger logger)
    {
        if (await db.GreekPostalCodes.AnyAsync())
        {
            logger.LogInformation("Greek postal codes already seeded — skipping");
            return;
        }

        var assembly = Assembly.GetExecutingAssembly();
        var resourceName = assembly.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("greek_postal_codes.json", StringComparison.OrdinalIgnoreCase));

        if (resourceName is null)
        {
            logger.LogWarning("Embedded resource greek_postal_codes.json not found — postal codes not seeded");
            return;
        }

        await using var stream = assembly.GetManifestResourceStream(resourceName)!;
        var entries = await JsonSerializer.DeserializeAsync<List<PostalCodeSeedEntry>>(stream, _json);
        if (entries is null || entries.Count == 0)
        {
            logger.LogWarning("No postal code entries found in embedded resource");
            return;
        }

        // De-duplicate by code (keep first occurrence per code)
        var unique = entries
            .GroupBy(e => e.Code)
            .Select(g => g.First())
            .Select(e => new GreekPostalCode
            {
                Code         = e.Code,
                City         = e.City,
                Municipality = e.Municipality,
                RegionalUnit = e.RegionalUnit,
                Region       = e.Region
            })
            .ToList();

        db.GreekPostalCodes.AddRange(unique);
        await db.SaveChangesAsync();
        logger.LogInformation("Seeded {Count} Greek postal codes", unique.Count);
    }

    private record PostalCodeSeedEntry(
        string Code,
        string City,
        string Municipality,
        string RegionalUnit,
        string Region);
}
