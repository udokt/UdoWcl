using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Services;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Controllers;

[ApiController]
[Route("api/companies/{companyId:int}/special-offers")]
public class SpecialOffersController(
    AppDbContext db, ISpecialOfferEngine engine, ISpecialOfferReportService reports,
    ISpecialOfferPackageService packages) : ControllerBase
{
    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

    // ── Admin CRUD ───────────────────────────────────────────────────────────────────

    [HttpGet]
    [Authorize(Policy = "OperatorPolicy")]
    public async Task<ActionResult<ApiResponse<IEnumerable<SpecialOfferDto>>>> GetAll(
        int companyId, CancellationToken ct = default)
    {
        if (!CanAccessCompany(companyId)) return Forbid();

        var offers = await LoadOffers(companyId).ToListAsync(ct);
        var dtos = await MapOffersAsync(offers, ct);
        return Ok(ApiResponse<IEnumerable<SpecialOfferDto>>.Ok(dtos));
    }

    [HttpGet("{id:int}")]
    [Authorize(Policy = "OperatorPolicy")]
    public async Task<ActionResult<ApiResponse<SpecialOfferDto>>> GetById(
        int companyId, int id, CancellationToken ct = default)
    {
        if (!CanAccessCompany(companyId)) return Forbid();

        var offer = await LoadOffers(companyId).FirstOrDefaultAsync(o => o.Id == id, ct);
        if (offer is null)
            return NotFound(ApiResponse<SpecialOfferDto>.Fail("Special offer not found."));

        var dtos = await MapOffersAsync([offer], ct);
        return Ok(ApiResponse<SpecialOfferDto>.Ok(dtos[0]));
    }

    [HttpPost]
    [Authorize(Policy = "OperatorPolicy")]
    public async Task<ActionResult<ApiResponse<SpecialOfferDto>>> Create(
        int companyId, [FromBody] SaveSpecialOfferRequest request, CancellationToken ct = default)
    {
        if (!CanAccessCompany(companyId)) return Forbid();

        var validationError = Validate(request);
        if (validationError is not null)
            return BadRequest(ApiResponse<object>.Fail(validationError));
        if (!await CategoryBelongsToCompanyAsync(companyId, request.MemberCategoryId, ct))
            return BadRequest(ApiResponse<object>.Fail("MemberCategoryNotInCompany"));

        var offer = new SpecialOffer { CompanyId = companyId };
        Apply(offer, request);

        foreach (var code in NormaliseFuelCodes(request.FuelCodes))
            offer.FuelCodes.Add(new SpecialOfferFuelCode { FuelCode = code });

        // A new option of a choice package takes the package's shared rule and stations.
        if (request.PackageId is { } packageId)
        {
            var packageError = await packages.PrepareNewOptionAsync(offer, packageId, ct);
            if (packageError is not null)
                return BadRequest(ApiResponse<object>.Fail(packageError));
        }

        db.SpecialOffers.Add(offer);
        await db.SaveChangesAsync(ct);

        var dtos = await MapOffersAsync([offer], ct);
        return Ok(ApiResponse<SpecialOfferDto>.Ok(dtos[0]));
    }

    [HttpPut("{id:int}")]
    [Authorize(Policy = "OperatorPolicy")]
    public async Task<ActionResult<ApiResponse<SpecialOfferDto>>> Update(
        int companyId, int id, [FromBody] SaveSpecialOfferRequest request,
        CancellationToken ct = default)
    {
        if (!CanAccessCompany(companyId)) return Forbid();

        var validationError = Validate(request);
        if (validationError is not null)
            return BadRequest(ApiResponse<object>.Fail(validationError));

        var offer = await db.SpecialOffers
            .Include(o => o.FuelCodes)
            .FirstOrDefaultAsync(o => o.Id == id && o.CompanyId == companyId, ct);
        if (offer is null)
            return NotFound(ApiResponse<SpecialOfferDto>.Fail("Special offer not found."));
        if (!await CategoryBelongsToCompanyAsync(companyId, request.MemberCategoryId, ct))
            return BadRequest(ApiResponse<object>.Fail("MemberCategoryNotInCompany"));

        // Editing an offer never alters coupons already issued: they carry their own
        // product/price snapshot, so a live POS ticket keeps the terms it was issued with.
        Apply(offer, request);

        if (offer.PackageId is not null)
        {
            // Option of a choice package: the package owns the trigger, fuel codes, window,
            // tier, active flag and limits, so whatever the request carried for those is
            // overwritten with the package's values.
            await packages.EnforceSharedRuleAsync(offer, ct);
        }
        else
        {
            var desired = NormaliseFuelCodes(request.FuelCodes);
            db.SpecialOfferFuelCodes.RemoveRange(
                offer.FuelCodes.Where(f => !desired.Contains(f.FuelCode)));
            foreach (var code in desired.Where(c => offer.FuelCodes.All(f => f.FuelCode != c)))
                offer.FuelCodes.Add(new SpecialOfferFuelCode { SpecialOfferId = offer.Id, FuelCode = code });
        }

        await db.SaveChangesAsync(ct);

        var reloaded = await LoadOffers(companyId).FirstAsync(o => o.Id == id, ct);
        var dtos = await MapOffersAsync([reloaded], ct);
        return Ok(ApiResponse<SpecialOfferDto>.Ok(dtos[0]));
    }

    [HttpDelete("{id:int}")]
    [Authorize(Policy = "OperatorPolicy")]
    public async Task<IActionResult> Delete(int companyId, int id, CancellationToken ct = default)
    {
        if (!CanAccessCompany(companyId)) return Forbid();

        var offer = await db.SpecialOffers
            .FirstOrDefaultAsync(o => o.Id == id && o.CompanyId == companyId, ct);
        if (offer is null)
            return NotFound(ApiResponse<object>.Fail("Special offer not found."));

        // Coupons are audit records and are never hard-deleted, so an offer that has already
        // been used is deactivated instead of removed.
        var hasCoupons = await db.SpecialOfferCoupons.AnyAsync(c => c.SpecialOfferId == id, ct);
        if (hasCoupons)
        {
            // A used option leaves its package (coupons keep the package snapshot) and stops.
            offer.PackageId = null;
            offer.IsActive = false;
        }
        else
        {
            db.SpecialOffers.Remove(offer);
        }

        await db.SaveChangesAsync(ct);
        return Ok(ApiResponse.OkEmpty());
    }

    // ── Store participation / stock ──────────────────────────────────────────────────

    [HttpGet("{id:int}/stores")]
    [Authorize(Policy = "OperatorPolicy")]
    public async Task<ActionResult<ApiResponse<IEnumerable<SpecialOfferStoreDto>>>> GetStores(
        int companyId, int id, CancellationToken ct = default)
    {
        if (!CanAccessCompany(companyId)) return Forbid();

        var exists = await db.SpecialOffers.AnyAsync(o => o.Id == id && o.CompanyId == companyId, ct);
        if (!exists)
            return NotFound(ApiResponse<object>.Fail("Special offer not found."));

        var dtos = await MapStoresAsync(id, ct);
        return Ok(ApiResponse<IEnumerable<SpecialOfferStoreDto>>.Ok(dtos));
    }

    /// <summary>
    /// Adds or updates a store's participation and stock. Absence of a row means the store
    /// does not participate: fuelling there never issues coupons for this offer.
    /// </summary>
    [HttpPut("{id:int}/stores")]
    [Authorize(Policy = "OperatorPolicy")]
    public async Task<ActionResult<ApiResponse<SpecialOfferStoreDto>>> UpsertStore(
        int companyId, int id, [FromBody] SaveSpecialOfferStoreRequest request,
        CancellationToken ct = default)
    {
        if (!CanAccessCompany(companyId)) return Forbid();

        if (request.Allocation < 0 || request.IssueBuffer < 0)
            return BadRequest(ApiResponse<object>.Fail("Allocation and IssueBuffer cannot be negative."));

        var offerPackageId = await db.SpecialOffers
            .Where(o => o.Id == id && o.CompanyId == companyId)
            .Select(o => new { o.PackageId })
            .FirstOrDefaultAsync(ct);
        if (offerPackageId is null)
            return NotFound(ApiResponse<object>.Fail("Special offer not found."));

        var storeBelongs = await db.Stores
            .AnyAsync(s => s.Id == request.StoreId && s.CompanyId == companyId, ct);
        if (!storeBelongs)
            return BadRequest(ApiResponse<object>.Fail("Store does not belong to this company."));

        var row = await db.SpecialOfferStores
            .FirstOrDefaultAsync(s => s.SpecialOfferId == id && s.StoreId == request.StoreId, ct);

        if (row is null)
        {
            // Package options share one station list; stock and the on/off switch per station
            // stay editable here, but stations are added on the package.
            if (offerPackageId.PackageId is not null)
                return BadRequest(ApiResponse<object>.Fail(
                    "This offer is an option of a package. Add stations on the package."));

            row = new SpecialOfferStore { SpecialOfferId = id, StoreId = request.StoreId };
            db.SpecialOfferStores.Add(row);
        }

        // RedeemedCount is never overwritten here — it is owned by the POS use path.
        row.Allocation  = request.Allocation;
        row.MaxIssued   = request.MaxIssued;
        row.IssueBuffer = request.IssueBuffer;
        row.IsActive    = request.IsActive;

        await db.SaveChangesAsync(ct);

        var dtos = await MapStoresAsync(id, ct);
        var dto = dtos.First(d => d.StoreId == request.StoreId);
        return Ok(ApiResponse<SpecialOfferStoreDto>.Ok(dto));
    }

    [HttpDelete("{id:int}/stores/{storeId:int}")]
    [Authorize(Policy = "OperatorPolicy")]
    public async Task<IActionResult> RemoveStore(
        int companyId, int id, int storeId, CancellationToken ct = default)
    {
        if (!CanAccessCompany(companyId)) return Forbid();

        var row = await db.SpecialOfferStores
            .Include(s => s.Offer)
            .FirstOrDefaultAsync(s => s.SpecialOfferId == id && s.StoreId == storeId
                                   && s.Offer.CompanyId == companyId, ct);
        if (row is null)
            return NotFound(ApiResponse<object>.Fail("Store participation not found."));

        if (row.Offer.PackageId is not null)
            return BadRequest(ApiResponse<object>.Fail(
                "This offer is an option of a package. Remove stations on the package, or switch this option off at the station."));

        db.SpecialOfferStores.Remove(row);
        await db.SaveChangesAsync(ct);
        return Ok(ApiResponse.OkEmpty());
    }

    // ── POS ──────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The set of coupons a member may choose between at this store right now.
    /// Same-store only: coupons issued elsewhere are not returned.
    /// </summary>
    [HttpGet("cycles/open")]
    [Authorize(Roles = "PlatformAdmin,Operator,CashierPos,Member")]
    public async Task<ActionResult<ApiResponse<SpecialOfferCycleDto?>>> GetOpenCycle(
        int companyId, [FromQuery] int memberId, [FromQuery] int storeId,
        CancellationToken ct = default)
    {
        if (!CanAccessCompany(companyId)) return Forbid();

        // Never trust a client-supplied memberId for member-authenticated callers.
        if (IsMemberCaller())
        {
            var ownMemberId = this.GetJwtMemberId();
            if (ownMemberId is null)
                return StatusCode(StatusCodes.Status403Forbidden, ApiResponse<object>.Fail("Forbidden"));
            memberId = ownMemberId.Value;
        }

        var cycle = await engine.GetOpenCycleAsync(companyId, memberId, storeId, ct);
        return Ok(ApiResponse<SpecialOfferCycleDto?>.Ok(cycle));
    }

    /// <summary>
    /// Member-facing: returns every open cycle the caller holds, across all stores. The mobile
    /// app has no store context, so it cannot use the POS <c>cycles/open</c> endpoint.
    ///
    /// The member id is taken strictly from the JWT and is never accepted from the caller, so a
    /// member can only ever read their own coupons.
    /// </summary>
    [HttpGet("cycles/mine")]
    [Authorize(Roles = "Member")]
    public async Task<ActionResult<ApiResponse<IEnumerable<MemberSpecialOfferCycleDto>>>> GetMyCycles(
        int companyId, CancellationToken ct = default)
    {
        if (!CanAccessCompany(companyId)) return Forbid();

        var memberId = this.GetJwtMemberId();
        if (memberId is null)
            return StatusCode(StatusCodes.Status403Forbidden, ApiResponse<object>.Fail("Forbidden"));

        var cycles = await engine.GetMyOpenCyclesAsync(companyId, memberId.Value, ct);
        return Ok(ApiResponse<IEnumerable<MemberSpecialOfferCycleDto>>.Ok(cycles));
    }

    /// <summary>
    /// Member-facing discovery: the special offers the caller could still unlock. This is the
    /// "catalog" the app shows before a qualifying scan, distinct from <c>cycles/mine</c> (which
    /// are already-unlocked coupons). Optionally scoped to a single store for the map/store detail
    /// surface. Without a store (Home), only offers at an in-stock participating store the member
    /// has a receipt from are returned. The member id is taken strictly from the JWT.
    /// </summary>
    [HttpGet("offers/available")]
    [Authorize(Roles = "Member")]
    public async Task<ActionResult<ApiResponse<IEnumerable<MemberSpecialOfferSummaryDto>>>> GetAvailableOffers(
        int companyId, [FromQuery] int? storeId = null, CancellationToken ct = default)
    {
        if (!CanAccessCompany(companyId)) return Forbid();

        var memberId = this.GetJwtMemberId();
        if (memberId is null)
            return StatusCode(StatusCodes.Status403Forbidden, ApiResponse<object>.Fail("Forbidden"));

        var offers = await engine.GetAvailableOffersAsync(companyId, memberId.Value, storeId, ct);
        return Ok(ApiResponse<IEnumerable<MemberSpecialOfferSummaryDto>>.Ok(offers));
    }

    /// <summary>
    /// Member-facing "you almost qualified" teasers, computed from the caller's recent receipts.
    /// The member id is taken strictly from the JWT.
    /// </summary>
    [HttpGet("offers/near-miss")]
    [Authorize(Roles = "Member")]
    public async Task<ActionResult<ApiResponse<IEnumerable<SpecialOfferNearMissDto>>>> GetNearMiss(
        int companyId, CancellationToken ct = default)
    {
        if (!CanAccessCompany(companyId)) return Forbid();

        var memberId = this.GetJwtMemberId();
        if (memberId is null)
            return StatusCode(StatusCodes.Status403Forbidden, ApiResponse<object>.Fail("Forbidden"));

        var teasers = await engine.GetNearMissAsync(companyId, memberId.Value, ct);
        return Ok(ApiResponse<IEnumerable<SpecialOfferNearMissDto>>.Ok(teasers));
    }

    /// <summary>
    /// Cashier confirms the member's choice: takes the cash, hands over the product, marks the
    /// coupon Used and cancels its siblings. Members cannot self-redeem — the cashier is the
    /// source of truth for fulfilment.
    /// </summary>
    [HttpPost("coupons/{couponId:int}/use")]
    [Authorize(Roles = "PlatformAdmin,Operator,CashierPos")]
    public async Task<ActionResult<ApiResponse<SpecialOfferCouponDto>>> UseCoupon(
        int companyId, int couponId, [FromBody] UseSpecialOfferCouponRequest request,
        CancellationToken ct = default)
    {
        if (!CanAccessCompany(companyId)) return Forbid();

        if (string.IsNullOrWhiteSpace(request.IdempotencyKey))
            return BadRequest(ApiResponse<object>.Fail("IdempotencyKey is required."));

        var (success, error, coupon) = await engine.UseCouponAsync(
            companyId, couponId, request, UserId, ct);

        if (!success)
            return BadRequest(ApiResponse<object>.Fail(error!));

        return Ok(ApiResponse<SpecialOfferCouponDto>.Ok(coupon!));
    }

    /// <summary>Coupon history for reporting. Cancelled siblings are retained for audit.</summary>
    [HttpGet("coupons")]
    [Authorize(Policy = "OperatorPolicy")]
    public async Task<ActionResult<ApiResponse<IEnumerable<SpecialOfferCouponDto>>>> GetCoupons(
        int companyId, [FromQuery] int? memberId, [FromQuery] int? storeId,
        [FromQuery] string? status, CancellationToken ct = default)
    {
        if (!CanAccessCompany(companyId)) return Forbid();

        var query = db.SpecialOfferCoupons
            .Include(c => c.Offer)
            .Where(c => c.Offer.CompanyId == companyId);

        if (memberId.HasValue) query = query.Where(c => c.MemberId == memberId.Value);
        if (storeId.HasValue) query = query.Where(c => c.StoreId == storeId.Value);
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(c => c.Status == status);

        var list = await query.OrderByDescending(c => c.IssuedAt).ToListAsync(ct);

        var dtos = list.Select(c => new SpecialOfferCouponDto(
            c.Id, c.SpecialOfferId, c.Offer.Name, c.MemberId, c.StoreId,
            c.QualifyingReceiptId, c.CycleKey, c.ProductNameSnapshot, c.CashPriceSnapshot,
            c.Status, c.CancelReason, c.IssuedAt, c.ExpiresAt, c.UsedAt,
            RemainingStock: 0, IsRedeemable: false,
            ImageUrl: c.Offer.ImageUrl, ThumbnailUrl: c.Offer.ThumbnailUrl,
            Description: c.Offer.Description, ProductDescription: c.Offer.ProductDescription));

        return Ok(ApiResponse<IEnumerable<SpecialOfferCouponDto>>.Ok(dtos));
    }

    // ── Monitoring (metrics are defined only in SpecialOfferReportService) ──────────

    /// <summary>
    /// Status and headline usage of every offer. <paramref name="from"/>/<paramref name="to"/>
    /// are Greek calendar dates (inclusive); default is the last 30 days.
    /// </summary>
    [HttpGet("report")]
    [Authorize(Policy = "OperatorPolicy")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<SpecialOfferReportSummaryDto>>>> GetReport(
        int companyId, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] int? storeId,
        CancellationToken ct = default)
    {
        if (!CanAccessCompany(companyId)) return Forbid();
        if (!SpecialOfferReportRange.TryResolve(from, to, DateTime.UtcNow, out var range, out var error))
            return BadRequest(ApiResponse<object>.Fail(error!));

        var summaries = await reports.GetOfferSummariesAsync(companyId, range, storeId, ct);
        return Ok(ApiResponse<IReadOnlyList<SpecialOfferReportSummaryDto>>.Ok(summaries));
    }

    /// <summary>Totals, daily trend, per-store and per-cashier breakdown of one offer.</summary>
    [HttpGet("{id:int}/report")]
    [Authorize(Policy = "OperatorPolicy")]
    public async Task<ActionResult<ApiResponse<SpecialOfferReportDto>>> GetOfferReport(
        int companyId, int id, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to,
        CancellationToken ct = default)
    {
        if (!CanAccessCompany(companyId)) return Forbid();
        if (!SpecialOfferReportRange.TryResolve(from, to, DateTime.UtcNow, out var range, out var error))
            return BadRequest(ApiResponse<object>.Fail(error!));

        var report = await reports.GetOfferReportAsync(companyId, id, range, ct);
        if (report is null) return NotFound(ApiResponse<object>.Fail("Special offer not found."));

        return Ok(ApiResponse<SpecialOfferReportDto>.Ok(report));
    }

    /// <summary>Paged coupon search ("who used it"), including member name and mobile.</summary>
    [HttpGet("coupons/search")]
    [Authorize(Policy = "OperatorPolicy")]
    public async Task<ActionResult<ApiResponse<PagedResult<SpecialOfferCouponSearchRowDto>>>> SearchCoupons(
        int companyId, [FromQuery] SpecialOfferCouponSearchFilter filter,
        [FromQuery] int page = 1, [FromQuery] int pageSize = SpecialOfferReportService.DefaultPageSize,
        CancellationToken ct = default)
    {
        if (!CanAccessCompany(companyId)) return Forbid();
        var error = SpecialOfferReportService.ValidateFilter(filter);
        if (error is null && SpecialOfferReportRange.TryResolve(filter.From, filter.To, DateTime.UtcNow, out var range, out error))
        {
            var result = await reports.SearchCouponsAsync(companyId, filter, range, page, pageSize, ct);
            return Ok(ApiResponse<PagedResult<SpecialOfferCouponSearchRowDto>>.Ok(result));
        }
        return BadRequest(ApiResponse<object>.Fail(error!));
    }

    /// <summary>
    /// All coupons matching the filter, for CSV export. Every export is recorded in AuditLog;
    /// a filter matching more than 10,000 coupons is refused rather than truncated.
    /// </summary>
    [HttpPost("coupons/export")]
    [Authorize(Policy = "OperatorPolicy")]
    public async Task<ActionResult<ApiResponse<List<SpecialOfferCouponSearchRowDto>>>> ExportCoupons(
        int companyId, [FromBody] SpecialOfferCouponSearchFilter filter, CancellationToken ct = default)
    {
        if (!CanAccessCompany(companyId)) return Forbid();
        var error = SpecialOfferReportService.ValidateFilter(filter);
        if (error is not null || !SpecialOfferReportRange.TryResolve(filter.From, filter.To, DateTime.UtcNow, out var range, out error))
            return BadRequest(ApiResponse<object>.Fail(error!));

        // Personal data: never let a proxy or the browser keep a copy.
        Response.Headers.CacheControl = "no-store";
        Response.Headers.Pragma = "no-cache";

        var result = await reports.ExportCouponsAsync(
            companyId, filter, range, UserId, HttpContext.Connection.RemoteIpAddress?.ToString(), ct);
        if (result.Error is not null)
            return BadRequest(ApiResponse<object>.Fail(result.Error));

        return Ok(ApiResponse<List<SpecialOfferCouponSearchRowDto>>.Ok(result.Rows!));
    }

    // ── Helpers ──────────────────────────────────────────────────────────────────────

    private IQueryable<SpecialOffer> LoadOffers(int companyId)
        => db.SpecialOffers
            .Include(o => o.FuelCodes)
            .Where(o => o.CompanyId == companyId)
            .OrderByDescending(o => o.Priority)
            .ThenBy(o => o.Id);

    private async Task<List<SpecialOfferDto>> MapOffersAsync(
        List<SpecialOffer> offers, CancellationToken ct)
    {
        var packageIds = offers.Where(o => o.PackageId != null).Select(o => o.PackageId!.Value).Distinct().ToList();
        var packageNames = packageIds.Count == 0
            ? []
            : await db.SpecialOfferPackages
                .Where(p => packageIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => p.Name, ct);

        var result = new List<SpecialOfferDto>(offers.Count);
        foreach (var o in offers)
        {
            var stores = await MapStoresAsync(o.Id, ct);
            result.Add(new SpecialOfferDto(
                o.Id, o.CompanyId, o.Name, o.Description, o.ProductName, o.ProductDescription,
                o.CashPrice, o.TriggerType, o.TriggerThreshold, o.Priority,
                o.MaxUsesEver, o.UsesPerWindowCount, o.UsesPerWindowDays, o.MaxIssuesEver,
                o.MemberCategoryId, o.ImageUrl, o.ThumbnailUrl, o.TermsAndConditions,
                o.IsActive, o.ValidFrom, o.ValidTo,
                o.FuelCodes.Select(f => f.FuelCode).ToList(),
                stores,
                o.UnitCost,
                o.PackageId,
                o.PackageId is { } pid && packageNames.TryGetValue(pid, out var pname) ? pname : null,
                o.CouponValidHours));
        }
        return result;
    }

    private async Task<List<SpecialOfferStoreDto>> MapStoresAsync(int offerId, CancellationToken ct)
    {
        var rows = await db.SpecialOfferStores
            .Include(s => s.Store)
            .Where(s => s.SpecialOfferId == offerId)
            .ToListAsync(ct);

        if (rows.Count == 0) return [];

        var now = DateTime.UtcNow;

        // Live-issued is derived so expired/cancelled coupons stop counting toward the soft cap.
        var live = await db.SpecialOfferCoupons
            .Where(c => c.SpecialOfferId == offerId
                     && c.Status == "Issued"
                     && (c.ExpiresAt == null || c.ExpiresAt > now))
            .GroupBy(c => c.StoreId)
            .Select(g => new { StoreId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.StoreId, x => x.Count, ct);

        return rows.Select(s => new SpecialOfferStoreDto(
            s.Id, s.SpecialOfferId, s.StoreId, s.Store?.BusinessName,
            s.Allocation, s.RedeemedCount, s.RemainingStock,
            s.MaxIssued, s.IssueBuffer, s.EffectiveMaxIssued,
            live.TryGetValue(s.StoreId, out var c) ? c : 0,
            s.IsActive)).ToList();
    }

    private static string? Validate(SaveSpecialOfferRequest r)
    {
        if (r.TriggerType is not ("MinLitres" or "MinSpend"))
            return "TriggerType must be MinLitres or MinSpend.";
        if (r.TriggerThreshold <= 0)
            return "TriggerThreshold must be greater than zero.";
        if (r.CashPrice < 0)
            return "CashPrice cannot be negative.";
        if (r.UnitCost < 0)
            return "UnitCost cannot be negative.";
        // The two cap fields are only meaningful together.
        if (r.UsesPerWindowCount.HasValue != r.UsesPerWindowDays.HasValue)
            return "UsesPerWindowCount and UsesPerWindowDays must be set together.";
        if (r.ValidFrom.HasValue && r.ValidTo.HasValue && r.ValidTo < r.ValidFrom)
            return "ValidTo cannot be earlier than ValidFrom.";
        return SpecialOfferRules.ValidateCouponValidHours(r.CouponValidHours);
    }

    private async Task<bool> CategoryBelongsToCompanyAsync(int companyId, int? categoryId, CancellationToken ct) =>
        categoryId is null || await db.MemberCategories.AnyAsync(c => c.Id == categoryId && c.CompanyId == companyId, ct);

    private static void Apply(SpecialOffer offer, SaveSpecialOfferRequest r)
    {
        offer.Name               = r.Name;
        offer.Description        = r.Description;
        offer.ProductName        = r.ProductName;
        offer.ProductDescription = r.ProductDescription;
        offer.CashPrice          = r.CashPrice;
        offer.UnitCost           = r.UnitCost;
        offer.TriggerType        = r.TriggerType;
        offer.TriggerThreshold   = r.TriggerThreshold;
        offer.Priority           = r.Priority;
        offer.MaxUsesEver        = r.MaxUsesEver;
        offer.UsesPerWindowCount = r.UsesPerWindowCount;
        offer.UsesPerWindowDays  = r.UsesPerWindowDays;
        offer.MaxIssuesEver      = r.MaxIssuesEver;
        offer.MemberCategoryId   = r.MemberCategoryId;
        offer.ImageUrl           = r.ImageUrl;
        offer.ThumbnailUrl       = r.ThumbnailUrl;
        offer.TermsAndConditions = r.TermsAndConditions;
        offer.IsActive           = r.IsActive;
        offer.ValidFrom          = ToUtc(r.ValidFrom);
        offer.ValidTo            = ToUtc(r.ValidTo);
        offer.CouponValidHours   = r.CouponValidHours;
    }

    /// <summary>PostgreSQL timestamptz requires UTC kind.</summary>
    private static DateTime? ToUtc(DateTime? value)
        => value is null
            ? null
            : value.Value.Kind == DateTimeKind.Utc
                ? value
                : DateTime.SpecifyKind(value.Value, DateTimeKind.Utc);

    private static List<string> NormaliseFuelCodes(IEnumerable<string>? codes)
        => codes?
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList() ?? [];

    private bool IsMemberCaller()
        => User.IsInRole("Member") && !User.IsInRole("Operator") && !User.IsInRole("PlatformAdmin");

    private bool CanAccessCompany(int companyId)
    {
        if (User.IsInRole("PlatformAdmin"))
            return true;

        var claim = User.FindFirstValue("companyId");
        if (claim is null)
            return User.IsInRole("Member");

        return int.TryParse(claim, out var userCompanyId) && userCompanyId == companyId;
    }
}
