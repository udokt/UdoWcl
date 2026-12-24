using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.DTOs;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Services;

/// <summary>Outcome of a package operation: the package, or an error (NotFound → 404, else 400/409).</summary>
public record SpecialOfferPackageResult(
    SpecialOfferPackageDto? Package, string? Error = null, bool NotFound = false, bool Conflict = false)
{
    public static SpecialOfferPackageResult Missing(string error) => new(null, error, NotFound: true);
    public static SpecialOfferPackageResult Invalid(string error) => new(null, error);
    public static SpecialOfferPackageResult Refused(string error) => new(null, error, Conflict: true);
}

public interface ISpecialOfferPackageService
{
    Task<List<SpecialOfferPackageDto>> GetAllAsync(int companyId, CancellationToken ct = default);
    Task<SpecialOfferPackageDto?> GetAsync(int companyId, int id, CancellationToken ct = default);
    Task<SpecialOfferPackageResult> CreateAsync(int companyId, SaveSpecialOfferPackageRequest request, CancellationToken ct = default);
    Task<SpecialOfferPackageResult> UpdateAsync(int companyId, int id, SaveSpecialOfferPackageRequest request, CancellationToken ct = default);
    Task<SpecialOfferPackageResult> AddOptionsAsync(int companyId, int id, IEnumerable<int> offerIds, CancellationToken ct = default);
    Task<SpecialOfferPackageResult> RemoveOptionAsync(int companyId, int id, int offerId, CancellationToken ct = default);
    Task<SpecialOfferPackageResult> UpsertStationAsync(int companyId, int id, SaveSpecialOfferPackageStationRequest request, CancellationToken ct = default);
    Task<SpecialOfferPackageResult> RemoveStationAsync(int companyId, int id, int storeId, CancellationToken ct = default);

    /// <summary>Ungroups the package (options stay as standalone offers). Refused once it has history.</summary>
    Task<SpecialOfferPackageResult> DeleteAsync(int companyId, int id, CancellationToken ct = default);

    /// <summary>
    /// Makes a brand-new offer an option of the package: copies the shared rule and adds a
    /// switched-off, zero-stock row for every package station. Caller saves.
    /// </summary>
    Task<string?> PrepareNewOptionAsync(SpecialOffer offer, int packageId, CancellationToken ct = default);

    /// <summary>Re-applies the package's shared rule to an option being edited. Caller saves.</summary>
    Task EnforceSharedRuleAsync(SpecialOffer offer, CancellationToken ct = default);
}

/// <summary>
/// Choice packages (Option A): the package owns the unlock rule and copies it onto every
/// option, so the issuing engine, POS and the mobile apps keep working on plain offers.
/// Invariant: every option has a participation row for every package station; a station is
/// switched off for one option by that row's IsActive, never by removing the row.
/// </summary>
public class SpecialOfferPackageService(AppDbContext db) : ISpecialOfferPackageService
{
    // ── Read ─────────────────────────────────────────────────────────────────────────

    public async Task<List<SpecialOfferPackageDto>> GetAllAsync(int companyId, CancellationToken ct = default)
    {
        var ids = await db.SpecialOfferPackages
            .Where(p => p.CompanyId == companyId)
            .OrderByDescending(p => p.IsActive).ThenBy(p => p.Name)
            .Select(p => p.Id)
            .ToListAsync(ct);

        var result = new List<SpecialOfferPackageDto>(ids.Count);
        foreach (var id in ids)
            result.Add((await GetAsync(companyId, id, ct))!);
        return result;
    }

    public async Task<SpecialOfferPackageDto?> GetAsync(int companyId, int id, CancellationToken ct = default)
    {
        var package = await LoadAsync(companyId, id, ct);
        return package is null ? null : await MapAsync(package, ct);
    }

    // ── Write ────────────────────────────────────────────────────────────────────────

    public async Task<SpecialOfferPackageResult> CreateAsync(int companyId,
        SaveSpecialOfferPackageRequest request, CancellationToken ct = default)
    {
        var error = await ValidateAsync(companyId, request, ct);
        if (error is not null) return SpecialOfferPackageResult.Invalid(error);

        var offerIds = request.OfferIds?.Distinct().ToList() ?? [];
        var options = await LoadGroupableOffersAsync(companyId, null, offerIds, ct);
        if (options.Error is not null) return SpecialOfferPackageResult.Invalid(options.Error);

        var package = new SpecialOfferPackage { CompanyId = companyId };
        Apply(package, request);
        db.SpecialOfferPackages.Add(package);

        foreach (var offer in options.Offers)
        {
            offer.Package = package;
            ApplySharedRule(package, offer);
        }
        AlignStations(options.Offers);

        await db.SaveChangesAsync(ct);

        return new(await GetAsync(companyId, package.Id, ct));
    }

    public async Task<SpecialOfferPackageResult> UpdateAsync(int companyId, int id,
        SaveSpecialOfferPackageRequest request, CancellationToken ct = default)
    {
        var package = await LoadAsync(companyId, id, ct);
        if (package is null) return SpecialOfferPackageResult.Missing("Package not found.");

        var error = await ValidateAsync(companyId, request, ct);
        if (error is not null) return SpecialOfferPackageResult.Invalid(error);

        // Shortening ValidTo also ends the options' open coupons early (the coupon expiry job
        // honours the offer's ValidTo). Extending it does not lengthen coupons already issued.
        Apply(package, request);
        foreach (var offer in package.Options)
            ApplySharedRule(package, offer);

        await db.SaveChangesAsync(ct);
        return new(await GetAsync(companyId, id, ct));
    }

    public async Task<SpecialOfferPackageResult> AddOptionsAsync(int companyId, int id,
        IEnumerable<int> offerIds, CancellationToken ct = default)
    {
        var package = await LoadAsync(companyId, id, ct);
        if (package is null) return SpecialOfferPackageResult.Missing("Package not found.");

        var ids = offerIds.Distinct().Where(o => package.Options.All(x => x.Id != o)).ToList();
        if (ids.Count == 0) return SpecialOfferPackageResult.Invalid("No offers to add.");

        var added = await LoadGroupableOffersAsync(companyId, id, ids, ct);
        if (added.Error is not null) return SpecialOfferPackageResult.Invalid(added.Error);

        foreach (var offer in added.Offers)
        {
            offer.PackageId = id;
            ApplySharedRule(package, offer);
        }
        AlignStations([.. package.Options, .. added.Offers]);

        await db.SaveChangesAsync(ct);
        return new(await GetAsync(companyId, id, ct));
    }

    public async Task<SpecialOfferPackageResult> RemoveOptionAsync(int companyId, int id, int offerId,
        CancellationToken ct = default)
    {
        var package = await LoadAsync(companyId, id, ct);
        if (package is null) return SpecialOfferPackageResult.Missing("Package not found.");

        var offer = package.Options.FirstOrDefault(o => o.Id == offerId);
        if (offer is null) return SpecialOfferPackageResult.Missing("Offer is not an option of this package.");

        // Detached offers keep their current values and stations. Coupons already issued keep
        // their package snapshot, so the package report and campaign results are unchanged.
        offer.PackageId = null;
        await db.SaveChangesAsync(ct);
        return new(await GetAsync(companyId, id, ct));
    }

    public async Task<SpecialOfferPackageResult> UpsertStationAsync(int companyId, int id,
        SaveSpecialOfferPackageStationRequest request, CancellationToken ct = default)
    {
        var package = await LoadAsync(companyId, id, ct);
        if (package is null) return SpecialOfferPackageResult.Missing("Package not found.");
        if (package.Options.Count == 0)
            return SpecialOfferPackageResult.Invalid("Add at least one option before adding stations.");

        var storeBelongs = await db.Stores
            .AnyAsync(s => s.Id == request.StoreId && s.CompanyId == companyId, ct);
        if (!storeBelongs) return SpecialOfferPackageResult.Invalid("Store does not belong to this company.");

        var settings = (request.Options ?? []).ToList();
        if (settings.Any(s => package.Options.All(o => o.Id != s.SpecialOfferId)))
            return SpecialOfferPackageResult.Invalid("Every option must belong to this package.");
        if (settings.Any(s => s.Allocation < 0 || s.IssueBuffer < 0 || s.MaxIssued < 0))
            return SpecialOfferPackageResult.Invalid("Allocation, MaxIssued and IssueBuffer cannot be negative.");
        if (settings.GroupBy(s => s.SpecialOfferId).Any(g => g.Count() > 1))
            return SpecialOfferPackageResult.Invalid("Each option may appear only once.");

        foreach (var offer in package.Options)
        {
            var row = offer.Stores.FirstOrDefault(s => s.StoreId == request.StoreId);
            if (row is null)
            {
                row = new SpecialOfferStore { SpecialOfferId = offer.Id, StoreId = request.StoreId, IsActive = false };
                offer.Stores.Add(row);
            }

            var setting = settings.FirstOrDefault(s => s.SpecialOfferId == offer.Id);
            if (setting is null) continue;

            // RedeemedCount is never overwritten here — it is owned by the POS use path.
            row.Allocation  = setting.Allocation;
            row.MaxIssued   = setting.MaxIssued;
            row.IssueBuffer = setting.IssueBuffer;
            row.IsActive    = setting.IsActive;
        }

        await db.SaveChangesAsync(ct);
        return new(await GetAsync(companyId, id, ct));
    }

    public async Task<SpecialOfferPackageResult> RemoveStationAsync(int companyId, int id, int storeId,
        CancellationToken ct = default)
    {
        var package = await LoadAsync(companyId, id, ct);
        if (package is null) return SpecialOfferPackageResult.Missing("Package not found.");

        var rows = package.Options.SelectMany(o => o.Stores).Where(s => s.StoreId == storeId).ToList();
        if (rows.Count == 0) return SpecialOfferPackageResult.Missing("Station is not part of this package.");

        db.SpecialOfferStores.RemoveRange(rows);
        await db.SaveChangesAsync(ct);
        return new(await GetAsync(companyId, id, ct));
    }

    public async Task<SpecialOfferPackageResult> DeleteAsync(int companyId, int id, CancellationToken ct = default)
    {
        var package = await LoadAsync(companyId, id, ct);
        if (package is null) return SpecialOfferPackageResult.Missing("Package not found.");

        // Issued coupons and campaigns are measured against the package, so once it has
        // history it can only be switched off, never ungrouped.
        var hasCoupons = await db.SpecialOfferCoupons.AnyAsync(c => c.SpecialOfferPackageId == id, ct);
        var hasCampaigns = await db.Campaigns.AnyAsync(c => c.SpecialOfferPackageId == id, ct);
        if (hasCoupons || hasCampaigns)
            return SpecialOfferPackageResult.Refused(
                "This package already issued coupons or has campaigns. Deactivate it instead of ungrouping.");

        foreach (var offer in package.Options)
            offer.PackageId = null;
        db.SpecialOfferPackages.Remove(package);

        await db.SaveChangesAsync(ct);
        return new(null);
    }

    public async Task<string?> PrepareNewOptionAsync(SpecialOffer offer, int packageId, CancellationToken ct = default)
    {
        var package = await LoadAsync(offer.CompanyId, packageId, ct);
        if (package is null) return "Package not found.";

        offer.PackageId = packageId;
        offer.Package = package;
        ApplySharedRule(package, offer);

        // Same stations as the package; the operator sets stock and switches it on per station.
        foreach (var storeId in package.Options.SelectMany(o => o.Stores).Select(s => s.StoreId).Distinct())
            offer.Stores.Add(new SpecialOfferStore { StoreId = storeId, Allocation = 0, IsActive = false });

        return null;
    }

    public async Task EnforceSharedRuleAsync(SpecialOffer offer, CancellationToken ct = default)
    {
        if (offer.PackageId is not { } packageId) return;

        var package = await db.SpecialOfferPackages.FirstOrDefaultAsync(p => p.Id == packageId, ct);
        if (package is not null)
            ApplySharedRule(package, offer);
    }

    // ── Shared rule ──────────────────────────────────────────────────────────────────

    /// <summary>
    /// Copies the package's unlock rule onto an option (FuelCodes must be loaded). The
    /// option's own product, price, cost, priority, content and stock are untouched.
    /// </summary>
    public void ApplySharedRule(SpecialOfferPackage package, SpecialOffer offer)
    {
        offer.TriggerType        = package.TriggerType;
        offer.TriggerThreshold   = package.TriggerThreshold;
        offer.MaxUsesEver        = package.MaxUsesEver;
        offer.UsesPerWindowCount = package.UsesPerWindowCount;
        offer.UsesPerWindowDays  = package.UsesPerWindowDays;
        offer.MaxIssuesEver      = package.MaxIssuesEver;
        offer.MemberCategoryId   = package.MemberCategoryId;
        offer.IsActive           = package.IsActive;
        offer.ValidFrom          = package.ValidFrom;
        offer.ValidTo            = package.ValidTo;
        offer.CouponValidHours   = package.CouponValidHours;

        var desired = package.FuelCodes;
        var stale = offer.FuelCodes
            .Where(f => !desired.Contains(f.FuelCode, StringComparer.OrdinalIgnoreCase))
            .ToList();
        foreach (var f in stale)
        {
            offer.FuelCodes.Remove(f);
            if (db.Entry(f).State != EntityState.Detached)
                db.SpecialOfferFuelCodes.Remove(f);
        }
        foreach (var code in desired.Where(c =>
                     !offer.FuelCodes.Any(f => string.Equals(f.FuelCode, c, StringComparison.OrdinalIgnoreCase))))
            offer.FuelCodes.Add(new SpecialOfferFuelCode { FuelCode = code });
    }

    /// <summary>
    /// Human-readable differences between the package and its options' copies of the shared
    /// rule and station set. Empty = in sync. Options need FuelCodes and Stores loaded.
    /// </summary>
    public static List<string> FindDrift(SpecialOfferPackage package, IReadOnlyCollection<SpecialOffer> options)
    {
        var drift = new List<string>();
        var packageCodes = new HashSet<string>(package.FuelCodes, StringComparer.OrdinalIgnoreCase);
        var stations = options.SelectMany(o => o.Stores).Select(s => s.StoreId).ToHashSet();

        foreach (var o in options)
        {
            var fields = new List<string>();
            if (o.TriggerType != package.TriggerType) fields.Add("trigger type");
            if (o.TriggerThreshold != package.TriggerThreshold) fields.Add("threshold");
            if (o.MaxUsesEver != package.MaxUsesEver) fields.Add("max uses");
            if (o.UsesPerWindowCount != package.UsesPerWindowCount
                || o.UsesPerWindowDays != package.UsesPerWindowDays) fields.Add("uses per window");
            if (o.MaxIssuesEver != package.MaxIssuesEver) fields.Add("max issues");
            if (o.MemberCategoryId != package.MemberCategoryId) fields.Add("tier");
            if (o.IsActive != package.IsActive) fields.Add("active");
            if (o.ValidFrom != package.ValidFrom || o.ValidTo != package.ValidTo) fields.Add("dates");
            if (o.CouponValidHours != package.CouponValidHours) fields.Add("coupon hours");
            if (!packageCodes.SetEquals(o.FuelCodes.Select(f => f.FuelCode))) fields.Add("fuel codes");
            if (!stations.SetEquals(o.Stores.Select(s => s.StoreId))) fields.Add("stations");

            if (fields.Count > 0)
                drift.Add($"{o.Name}: {string.Join(", ", fields)}");
        }

        return drift;
    }

    /// <summary>
    /// Gives every option a row for every station any option has. Missing rows are switched
    /// off with zero stock, so grouping never starts issuing anything new by itself.
    /// </summary>
    private static void AlignStations(IReadOnlyCollection<SpecialOffer> options)
    {
        var stations = options.SelectMany(o => o.Stores).Select(s => s.StoreId).Distinct().ToList();
        foreach (var offer in options)
        foreach (var storeId in stations.Where(id => offer.Stores.All(s => s.StoreId != id)))
            offer.Stores.Add(new SpecialOfferStore
            {
                SpecialOfferId = offer.Id, StoreId = storeId, Allocation = 0, IsActive = false
            });
    }

    // ── Helpers ──────────────────────────────────────────────────────────────────────

    private Task<SpecialOfferPackage?> LoadAsync(int companyId, int id, CancellationToken ct)
        => db.SpecialOfferPackages
            .Include(p => p.Options).ThenInclude(o => o.FuelCodes)
            .Include(p => p.Options).ThenInclude(o => o.Stores).ThenInclude(s => s.Store)
            .AsSplitQuery()
            .FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == companyId, ct);

    private async Task<(List<SpecialOffer> Offers, string? Error)> LoadGroupableOffersAsync(
        int companyId, int? packageId, List<int> offerIds, CancellationToken ct)
    {
        if (offerIds.Count == 0) return ([], null);

        var offers = await db.SpecialOffers
            .Include(o => o.FuelCodes)
            .Include(o => o.Stores)
            .AsSplitQuery()
            .Where(o => o.CompanyId == companyId && offerIds.Contains(o.Id))
            .ToListAsync(ct);

        if (offers.Count != offerIds.Count)
            return ([], "One or more offers were not found.");

        var taken = offers.FirstOrDefault(o => o.PackageId is not null && o.PackageId != packageId);
        if (taken is not null)
            return ([], $"\"{taken.Name}\" is already an option of another package.");

        // A single-offer campaign measures that offer alone; grouping it would make the
        // campaign's result describe only one option of a choice. Finish or cancel it first.
        var activeCampaign = await db.Campaigns.AnyAsync(c =>
            c.SpecialOfferId != null && offerIds.Contains(c.SpecialOfferId.Value)
            && (c.Status == "Draft" || c.Status == "Scheduled" || c.Status == "Queued"), ct);
        if (activeCampaign)
            return ([], "One of these offers has a draft or scheduled campaign. Send or delete it first.");

        return (offers, null);
    }

    private async Task<string?> ValidateAsync(int companyId, SaveSpecialOfferPackageRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Name)) return "Name is required.";
        if (r.TriggerType is not ("MinLitres" or "MinSpend"))
            return "TriggerType must be MinLitres or MinSpend.";
        if (r.TriggerThreshold <= 0) return "TriggerThreshold must be greater than zero.";
        if (r.UsesPerWindowCount.HasValue != r.UsesPerWindowDays.HasValue)
            return "UsesPerWindowCount and UsesPerWindowDays must be set together.";
        if (r.ValidFrom.HasValue && r.ValidTo.HasValue && r.ValidTo < r.ValidFrom)
            return "ValidTo cannot be earlier than ValidFrom.";
        if (SpecialOfferRules.ValidateCouponValidHours(r.CouponValidHours) is { } hoursError)
            return hoursError;
        if (r.MemberCategoryId is { } tier
            && !await db.MemberCategories.AnyAsync(m => m.Id == tier && m.CompanyId == companyId, ct))
            return "Tier does not belong to this company.";
        return null;
    }

    private static void Apply(SpecialOfferPackage p, SaveSpecialOfferPackageRequest r)
    {
        p.Name               = r.Name.Trim();
        p.Description        = r.Description;
        p.TriggerType        = r.TriggerType;
        p.TriggerThreshold   = r.TriggerThreshold;
        p.FuelCodes          = r.FuelCodes?
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList() ?? [];
        p.MaxUsesEver        = r.MaxUsesEver;
        p.UsesPerWindowCount = r.UsesPerWindowCount;
        p.UsesPerWindowDays  = r.UsesPerWindowDays;
        p.MaxIssuesEver      = r.MaxIssuesEver;
        p.MemberCategoryId   = r.MemberCategoryId;
        p.IsActive           = r.IsActive;
        p.ValidFrom          = ToUtc(r.ValidFrom);
        p.ValidTo            = ToUtc(r.ValidTo);
        p.CouponValidHours   = r.CouponValidHours;
        p.UpdatedAt          = DateTime.UtcNow;
    }

    private static DateTime? ToUtc(DateTime? value)
        => value is null ? null
            : value.Value.Kind == DateTimeKind.Utc ? value
            : DateTime.SpecifyKind(value.Value, DateTimeKind.Utc);

    private async Task<SpecialOfferPackageDto> MapAsync(SpecialOfferPackage p, CancellationToken ct)
    {
        var options = p.Options.OrderByDescending(o => o.Priority).ThenBy(o => o.Id).ToList();
        var optionIds = options.Select(o => o.Id).ToList();
        var now = DateTime.UtcNow;

        var live = await db.SpecialOfferCoupons
            .Where(c => optionIds.Contains(c.SpecialOfferId)
                     && c.Status == "Issued"
                     && (c.ExpiresAt == null || c.ExpiresAt > now))
            .GroupBy(c => new { c.SpecialOfferId, c.StoreId })
            .Select(g => new { g.Key.SpecialOfferId, g.Key.StoreId, Count = g.Count() })
            .ToListAsync(ct);

        var stations = options.SelectMany(o => o.Stores)
            .GroupBy(s => s.StoreId)
            .Select(g =>
            {
                var perOption = options.Select(o =>
                {
                    var row = o.Stores.FirstOrDefault(s => s.StoreId == g.Key);
                    if (row is null)
                        return new SpecialOfferPackageStationOptionDto(o.Id, 0, 0, 0, null, 0, 0, false, false);

                    var liveCount = live.FirstOrDefault(l => l.SpecialOfferId == o.Id && l.StoreId == g.Key)?.Count ?? 0;
                    return new SpecialOfferPackageStationOptionDto(
                        o.Id, row.Allocation, row.RedeemedCount, row.RemainingStock, row.MaxIssued,
                        row.IssueBuffer, liveCount, row.IsActive,
                        SpecialOfferReportService.IsIssuable(
                            row.IsActive, row.RedeemedCount, liveCount, row.EffectiveMaxIssued));
                }).ToList();

                return new SpecialOfferPackageStationDto(
                    g.Key, g.First().Store?.BusinessName, perOption,
                    perOption.Count > 0 && perOption.All(x => x.Available));
            })
            .OrderBy(s => s.StoreName)
            .ToList();

        return new SpecialOfferPackageDto(
            p.Id, p.CompanyId, p.Name, p.Description, p.TriggerType, p.TriggerThreshold,
            p.FuelCodes.ToList(), p.MaxUsesEver, p.UsesPerWindowCount, p.UsesPerWindowDays,
            p.MaxIssuesEver, p.MemberCategoryId, p.IsActive, p.ValidFrom, p.ValidTo,
            options.Select(o => new SpecialOfferPackageOptionDto(
                o.Id, o.Name, o.ProductName, o.CashPrice, o.UnitCost, o.Priority)).ToList(),
            stations,
            FindDrift(p, options),
            p.CouponValidHours);
    }
}
