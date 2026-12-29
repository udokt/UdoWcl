using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Common;
using System.Text.Json;
using UdoWcl.ApiService.EngineNo9;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;
using UdoWcl.Models.Enums;

namespace UdoWcl.ApiService.Services;

public class ReceiptService(AppDbContext db, QrSelector qrSelector, IPointsEngine pointsEngine, IIdempotencyService idempotency, ISpecialOfferEngine specialOfferEngine, ILogger<ReceiptService>? logger = null) : IReceiptService
{
    /// <summary>
    /// Returned only to clients that send <see cref="ScanReceiptRequest.SupportsPendingState"/>:
    /// the receipt is queued for this member and AadeRetryJob is still checking it. The scan
    /// attempt is still logged as ReceiptNotSent / ReceiptAlreadyQueued for the dashboard.
    /// </summary>
    public const string ReceiptPendingAadeCode = "ReceiptPendingAade";

    // Same fallback as AadeRetryJob and DashboardService when the company has no active scheme.
    private const int DefaultAadeRetryMaxCount = 5;

    private const int PendingReceiptsWindowDays = 30;
    private const int CompletedPendingVisibleDays = 7;
    private const int MaxPendingReceipts = 50;

    // Retry-job failure reasons a member may see (all already mapped by the app). Anything else
    // in LastError is internal and is never returned.
    private static readonly HashSet<string> MemberFacingRetryReasons =
    [
        "DailyReceiptLimitReached", "ReceiptTooOldForMember", "ReceiptTooOld",
        "AadeSmallReceiptDailyLimitReached", "BannedVat"
    ];

    public async Task<(bool success, string? error, ReceiptDto? receipt)> ScanAsync(
        int companyId, ScanReceiptRequest request, string scannedBy = "Operator")
    {
        int? storeId = null;
        ScanResult? scan = null;
        Member? member = null;

        // Records this attempt (accepted or rejected) for later investigation. Captures whatever
        // context has been resolved so far by closing over the local variables above/below —
        // scan/member/storeId may still be null for early rejections.
        // clientCode: returned to the caller instead of reasonCode; the logged reason is unchanged.
        async Task<(bool success, string? error, ReceiptDto? receipt)> Reject(string reasonCode, string? clientCode = null)
        {
            db.ReceiptScanAttempts.Add(new ReceiptScanAttempt
            {
                CompanyId = companyId,
                MemberId = member?.Id,
                StoreId = storeId,
                Provider = scan?.Provider,
                Outcome = ScanAttemptOutcome.Rejected,
                ReasonCode = reasonCode,
                EventTimeUtc = scan?.ReceiptDateTime,
                ScanSource = request.ScanSource,
                RawQrPayload = request.QrUrl,
                RawMemberIdentifier = request.MobileNumber
            });
            await db.SaveChangesAsync();
            return (false, clientCode ?? reasonCode, null);
        }

        // ── 1. Parse the QR URL via EngineNo9 ───────────────────────────────
        try
        {
            scan = await qrSelector.SelectAsync(request.QrUrl);
        }
        catch (ReceiptProviderUnavailableException ex) when (ex.IsAade)
        {
            // AADE is down or not answering — the member's QR is fine and can be rescanned later.
            return await Reject("AadeUnavailable");
        }
        catch
        {
            return await Reject("QrParseError");
        }

        if (!scan.IsProviderSupported)
            return await Reject("ProviderNotSupported");

        // The provider parsed the receipt but flagged it ineligible (e.g. credit note, zero total).
        // Log the attempt with the provider-supplied reason.
        if (scan.RejectReason is { } providerReject)
            return await Reject(providerReject);

        // Fuel code and litres come from the fuel lines only, so shop items never count as litres.
        var fuel = await ReceiptFuelClassifier.ClassifyAsync(db, companyId, scan);
        if (fuel.RejectReason is { } fuelReject)
            return await Reject(fuelReject);

        // ── 2. Validate member
        member = await db.Members.FirstOrDefaultAsync(
            m => m.CompanyId == companyId && m.MobileNumber == request.MobileNumber && m.IsActive);
        if (member is null)
            return await Reject("MemberNotFound");

        // ── 3. Provider-specific store / tax-machine validation ──────────────
        switch (scan.Provider)
        {
            case "aade":
            {
                if (scan.NotSentToAade)
                {
                    // Queue for retry using PendingReceipt
                    var taxMachineKnown = await db.TaxMachines
                        .AnyAsync(t => t.SerialNumber == scan.SerialNumber
                                    && t.Store.CompanyId == companyId);

                    if (taxMachineKnown)
                    {
                        // Duplicate guard — QrUrl has a UNIQUE constraint
                        var queued = await db.PendingReceipts
                            .Where(p => p.QrUrl == request.QrUrl)
                            .Select(p => new { p.MemberId, p.Status, p.RetryCount })
                            .FirstOrDefaultAsync();

                        if (queued is not null)
                        {
                            // Only the member who queued it, and only while it is still being
                            // retried, is told the points are coming. Anyone else keeps the error.
                            var stillWaitingForThisMember =
                                request.SupportsPendingState
                                && queued.MemberId == member.Id
                                && queued.Status == "Pending"
                                && queued.RetryCount < await GetAadeRetryMaxCountAsync(companyId);

                            return await Reject("ReceiptAlreadyQueued",
                                stillWaitingForThisMember ? ReceiptPendingAadeCode : null);
                        }

                        db.PendingReceipts.Add(new PendingReceipt
                        {
                            QrUrl            = request.QrUrl,
                            TaxMachineSerial = scan.SerialNumber,
                            MemberId         = member.Id,
                            Status           = "Pending"
                        });
                        await db.SaveChangesAsync();

                        // The receipt is queued and AadeRetryJob will award it. Clients that opt in
                        // get ReceiptPendingAade. Older mobile apps show ReceiptNotSent as "could
                        // not be submitted, try again", so they get ReceiptAlreadyQueued ("already
                        // being processed") instead. The attempt is still logged as ReceiptNotSent
                        // (dashboard counts queued AADE scans by that code); web callers keep it.
                        var isMobileApp = request.ScanSource is ScanSource.AndroidApp or ScanSource.IosApp;
                        var clientCode = request.SupportsPendingState ? ReceiptPendingAadeCode
                                       : isMobileApp ? "ReceiptAlreadyQueued"
                                       : null;
                        return await Reject("ReceiptNotSent", clientCode);
                    }

                    // Tax machine unknown — check if the VAT is known (new terminal at known store)
                    var vatKnown = await db.Stores
                        .AnyAsync(s => s.CompanyId == companyId && s.VatNumber == scan.VatNumber);
                    return await Reject(vatKnown ? "NewTaxMachine" : "StoreNotMember");
                }

                // Normal AADE receipt
                var storeExists = await db.Stores
                    .AnyAsync(s => s.CompanyId == companyId && s.VatNumber == scan.VatNumber);
                if (!storeExists)
                    return await Reject("StoreNotMember");

                var tmExists = await db.TaxMachines
                    .AnyAsync(t => t.SerialNumber == scan.SerialNumber
                                && t.Store.CompanyId == companyId);
                if (!tmExists)
                    return await Reject("NewTaxMachine");

                break;
            }

            case "epsilonnet":
            case "parochos":
            case "s1ecos":
            case "eskap":
            {
                var storeExists = await db.Stores
                    .AnyAsync(s => s.CompanyId == companyId && s.VatNumber == scan.VatNumber);
                if (!storeExists)
                    return await Reject("StoreNotMember");
                break;
            }
        }

        // ── 4. Duplicate check ───────────────────────────────────────────────
        if (await db.Receipts.AnyAsync(r => r.Id == scan.TransactionId))
            return await Reject("ReceiptAlreadyExists");


        // ── 4b–4e. Daily cap, receipt age, AADE small-receipt cap ───────────────
        //      Shared with AadeRetryJob so queued receipts face the same rules.
        if (await ReceiptEligibility.CheckLimitsAsync(db, companyId, member, scan, DateTime.UtcNow) is { } limitReject)
            return await Reject(limitReject);

        // ── 5. Validate tax machine from QR data ─────────────────────────────
        //      Serial comes exclusively from the parsed QR — never from the caller.
        //      A receipt is only valid if that machine is registered to this company.
        var taxMachineInfo = await db.TaxMachines
            .Where(t => t.SerialNumber == scan.SerialNumber && t.Store.CompanyId == companyId)
            .Select(t => new { t.SerialNumber, t.StoreId })
            .FirstOrDefaultAsync();

        if (taxMachineInfo is null)
            return await Reject("TaxMachineNotRegistered");

        storeId = taxMachineInfo.StoreId;

        // Customer VAT is banned per store. The store is the tax machine's store,
        // not the issuer VAT. Empty customer VAT (retail, including AADE) is not a ban.
        if (await ReceiptEligibility.CheckBannedVatAsync(db, companyId, taxMachineInfo.StoreId, scan.MemberVatNumber) is { } vatReject)
            return await Reject(vatReject);

        var now = DateTime.UtcNow;

        // ── 6. Persist receipt
        var receipt = new Receipt
        {
            Id               = scan.TransactionId,
            MemberId         = member.Id,
            StoreId          = taxMachineInfo.StoreId,
            TaxMachineSerial = taxMachineInfo.SerialNumber,
            TotalValue       = scan.TotalValue,
            Litres           = fuel.Litres,
            FuelCode         = fuel.FuelCode,
            Provider         = scan.Provider,
            StoreVatNumber   = scan.VatNumber,
            MemberVatNumber  = scan.MemberVatNumber,
            ScannedBy        = scannedBy,
            ScanSource       = request.ScanSource,
            QrUrl            = request.QrUrl,
            PointsAwarded    = 0, // updated below
            ReceiptDateTime  = scan.ReceiptDateTime,
            CreatedAt        = now
        };
        await ReceiptLineCapture.ApplyAsync(db, companyId, receipt, scan, logger);
        db.Receipts.Add(receipt);

        // Persist receipt + award points atomically: Receipt creation, points award
        // (MemberTransaction + Member balance), and the PointsAwarded update all commit as
        // one unit so a crash mid-sequence can't leave points credited but the Receipt
        // showing stale/zero PointsAwarded.
        await using var transaction = await db.Database.BeginTransactionAsync();

        await db.SaveChangesAsync(); // persist Receipt so PointsEngine can FK to it

        int points = await pointsEngine.EarnAsync(
            companyId, member.Id, receipt.Id,
            scan.TotalValue, fuel.Litres,
            productCategoryId: null, memberCategoryId: member.CategoryId,
            fuelCode: fuel.FuelCode, storeId: receipt.StoreId);

        if (points > 0)
            receipt.PointsAwarded = points;

        // Special offers are evaluated inside the same transaction so the qualifying receipt
        // and any coupons it issues commit as one unit — a crash can never leave a coupon
        // pointing at a receipt that was rolled back, or vice versa.
        await specialOfferEngine.EvaluateForReceiptAsync(
            companyId, member.Id, receipt.Id, receipt.StoreId,
            scan.TotalValue, fuel.Litres,
            memberCategoryId: member.CategoryId,
            fuelCode: fuel.FuelCode);

        // Build DTO and idempotency payload
        var dto = ToDto(receipt, member.MobileNumber);
        var payload = JsonSerializer.Serialize(ApiResponse<ReceiptDto>.Ok(dto));
        idempotency.AddToContext(new IdempotencyKey
        {
            Scope = "ReceiptScan",
            Key = request.IdempotencyKey,
            CompanyId = companyId,
            MemberId = member.Id,
            ResponseStatusCode = 200,
            ResponsePayload = payload
        });

        // Logged in the same transaction as the Receipt/points/idempotency writes so the
        // accepted-attempt record can never exist without the receipt it describes, or vice versa.
        var acceptedAttempt = new ReceiptScanAttempt
        {
            CompanyId = companyId,
            MemberId = member.Id,
            StoreId = receipt.StoreId,
            Provider = scan.Provider,
            Outcome = ScanAttemptOutcome.Accepted,
            ReasonCode = "Accepted",
            EventTimeUtc = scan.ReceiptDateTime,
            ScanSource = request.ScanSource,
            ReceiptId = receipt.Id,
            RawQrPayload = request.QrUrl,
            RawMemberIdentifier = request.MobileNumber
        };
        db.ReceiptScanAttempts.Add(acceptedAttempt);

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex)
        {
            var msg = ex.InnerException?.Message ?? ex.Message;
            if (msg.Contains("duplicate key") || msg.Contains("23505"))
            {
                await transaction.RollbackAsync();

                // The accepted-attempt row above was rolled back with everything else; detach it
                // from the tracker so it isn't re-inserted by the replay/rejection save below.
                db.Entry(acceptedAttempt).State = EntityState.Detached;

                // A concurrent request with the same idempotency key won the race and
                // already committed its result. Re-read it and replay that outcome
                // instead of surfacing a generic failure.
                var winner = await idempotency.GetAsync("ReceiptScan", request.IdempotencyKey);
                if (winner?.ResponsePayload is not null && winner.BelongsTo(companyId))
                {
                    var cached = JsonSerializer.Deserialize<ApiResponse<ReceiptDto>>(winner.ResponsePayload);
                    db.ReceiptScanAttempts.Add(new ReceiptScanAttempt
                    {
                        CompanyId = companyId,
                        MemberId = member.Id,
                        StoreId = storeId,
                        Provider = scan.Provider,
                        Outcome = winner.ResponseStatusCode == 200 ? ScanAttemptOutcome.Accepted : ScanAttemptOutcome.Rejected,
                        ReasonCode = "ConcurrentDuplicateKeyReplay",
                        EventTimeUtc = scan.ReceiptDateTime,
                        ScanSource = request.ScanSource,
                        ReceiptId = cached?.Data?.Id,
                        RawQrPayload = request.QrUrl,
                        RawMemberIdentifier = request.MobileNumber
                    });
                    await db.SaveChangesAsync();
                    return (winner.ResponseStatusCode == 200, cached?.ErrorMessage, cached?.Data);
                }
                return await Reject("ConcurrentDuplicateKey");
            }
            throw;
        }

        await transaction.CommitAsync();

        return (true, null, ToDto(receipt, member.MobileNumber));
    }

    public async Task<IEnumerable<ReceiptDto>> GetByMemberAsync(int companyId, int memberId)
    {
        var member = await db.Members.FirstOrDefaultAsync(m => m.Id == memberId && m.CompanyId == companyId);
        if (member is null) return [];
        return await db.Receipts
            .Where(r => r.MemberId == memberId)
            .Include(r => r.ProductCategory)
            .OrderByDescending(r => r.ReceiptDateTime)
            .Select(r => ToDto(r, member.MobileNumber))
            .ToListAsync();
    }

    public async Task<double> GetBalanceAsync(int companyId, int memberId)
    {
        var member = await db.Members.FirstOrDefaultAsync(m => m.Id == memberId && m.CompanyId == companyId);
        return member?.TotalUsablePoints ?? 0;
    }

    // Company-wide receipt browse filter, single-sourced so the paged list and the KPI
    // summary can never drift. `from` is inclusive, `to` is exclusive (caller normalises).
    private IQueryable<Receipt> FilteredCompanyReceipts(
        int companyId, DateTime? from, DateTime? to, int? storeId, int? memberId, string? memberSearch)
    {
        var query = db.Receipts
            .AsNoTracking()
            .Where(r => r.Store.CompanyId == companyId);

        if (from is { } f) query = query.Where(r => r.ReceiptDateTime >= f);
        if (to is { } t) query = query.Where(r => r.ReceiptDateTime < t);
        if (storeId is { } s) query = query.Where(r => r.StoreId == s);
        if (memberId is { } m) query = query.Where(r => r.MemberId == m);

        if (!string.IsNullOrWhiteSpace(memberSearch))
        {
            var term = memberSearch.Trim().ToLower();
            query = query.Where(r =>
                r.Member.MobileNumber.Contains(term) ||
                (r.Member.FirstName != null && r.Member.FirstName.ToLower().Contains(term)) ||
                (r.Member.LastName != null && r.Member.LastName.ToLower().Contains(term)));
        }

        return query;
    }

    public async Task<ReceiptBrowseResult> GetCompanyReceiptsAsync(
        int companyId, DateTime? from, DateTime? to, int? storeId, int? memberId,
        string? memberSearch, int page, int pageSize, bool includeSummary)
    {
        var filtered = FilteredCompanyReceipts(companyId, from, to, storeId, memberId, memberSearch);

        var totalCount = await filtered.CountAsync();

        var rows = await filtered
            .OrderByDescending(r => r.ReceiptDateTime)
            .ThenByDescending(r => r.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(r => new
            {
                r.Id,
                r.ReceiptDateTime,
                r.StoreId,
                StoreName = r.Store.BusinessName,
                r.MemberId,
                MemberName = ((r.Member.FirstName ?? "") + " " + (r.Member.LastName ?? "")).Trim(),
                MemberMobile = r.Member.MobileNumber,
                r.TaxMachineSerial,
                r.TotalValue,
                r.PointsAwarded,
                r.Provider,
                r.QrUrl,
                r.ScanSource,
                r.CreatedAt
            })
            .ToListAsync();

        var ruleNames = await PointsRuleNamesForReceiptsAsync(rows.Select(r => r.Id).ToList());

        var items = rows.Select(r => new ReceiptBrowseDto(
            r.Id,
            r.ReceiptDateTime,
            r.StoreId,
            r.StoreName,
            r.MemberId,
            r.MemberName,
            r.MemberMobile,
            r.TaxMachineSerial,
            r.TotalValue,
            r.PointsAwarded,
            r.Provider,
            r.QrUrl,
            r.ScanSource,
            r.CreatedAt,
            ruleNames.GetValueOrDefault(r.Id))).ToList();

        var pageResult = new PagedResult<ReceiptBrowseDto>(items, totalCount, page, pageSize);

        ReceiptBrowseSummaryDto? summary = null;
        if (includeSummary)
        {
            summary = await filtered
                .GroupBy(_ => 1)
                .Select(g => new ReceiptBrowseSummaryDto(
                    g.Count(),
                    g.Sum(r => r.TotalValue),
                    g.Sum(r => (long)r.PointsAwarded)))
                .FirstOrDefaultAsync()
                ?? new ReceiptBrowseSummaryDto(0, 0m, 0);
        }

        return new ReceiptBrowseResult(pageResult, summary);
    }

    // The rule a receipt was processed with lives on the PointsEarned ledger row, not Receipt.PointsRuleId.
    // Prefer the live rule name; fall back to the name snapshotted in Notes if the rule was later deleted.
    private async Task<Dictionary<string, string?>> PointsRuleNamesForReceiptsAsync(List<string> receiptIds)
    {
        if (receiptIds.Count == 0) return [];

        var earns = await db.MemberTransactions.AsNoTracking()
            .Where(t => t.ReceiptId != null && receiptIds.Contains(t.ReceiptId) && t.TransactionKind == "PointsEarned")
            .OrderBy(t => t.Id)
            .Select(t => new { t.ReceiptId, Name = t.PointsRule != null ? t.PointsRule.Name : t.Notes })
            .ToListAsync();

        var names = new Dictionary<string, string?>();
        foreach (var earn in earns)
        {
            if (earn.ReceiptId is null || names.ContainsKey(earn.ReceiptId)) continue;
            names[earn.ReceiptId] = string.IsNullOrWhiteSpace(earn.Name) ? null : earn.Name;
        }
        return names;
    }

    private const int MaxExportRows = 10000;

    // Single-sourced filter logic shared by the paged and export paths so they can never drift.
    private IQueryable<Models.Entities.MemberTransaction> FilteredTransactions(int companyId, int memberId, string? kind, string? search)
    {
        var query = db.MemberTransactions.Where(t => t.MemberId == memberId && t.Member.CompanyId == companyId);
        if (!string.IsNullOrWhiteSpace(kind))
            query = query.Where(t => t.TransactionKind == kind);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            query = query.Where(t => t.Notes != null && t.Notes.ToLower().Contains(term));
        }
        return query;
    }

    private async Task<List<TransactionDto>> ToTransactionDtosAsync(
        IEnumerable<(int Id, string TransactionKind, int Points, decimal Value, string? Notes, DateTime CreatedAt)> transactions,
        int companyId)
    {
        // Fetch scheme once to compute expiry per earn transaction
        var scheme = await db.RewardSchemes
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.CompanyId == companyId && s.IsActive);

        return transactions.Select(t =>
        {
            DateTime? expiresAt = null;
            if (t.Points > 0 && scheme is { ExpiryPolicy: not "None", ExpiryMonths: > 0 })
            {
                expiresAt = scheme.ExpiryPolicy == "Anniversary"
                    ? new DateTime(t.CreatedAt.Year + 1, 1, 1, 0, 0, 0, DateTimeKind.Utc)
                    : t.CreatedAt.AddMonths(scheme.ExpiryMonths!.Value);
            }
            return new TransactionDto(t.Id, t.TransactionKind, t.Points, t.Value, t.Notes, t.CreatedAt, expiresAt);
        }).ToList();
    }

    public async Task<PagedResult<TransactionDto>> GetTransactionsAsync(int memberId, int companyId, int page, int pageSize,
        string? kind = null, string? search = null)
    {
        var filtered = FilteredTransactions(companyId, memberId, kind, search);

        var totalCount = await filtered.CountAsync();

        var transactions = await filtered
            .OrderByDescending(t => t.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(t => new { t.Id, t.TransactionKind, t.Points, t.Value, t.Notes, t.CreatedAt })
            .ToListAsync();

        var items = await ToTransactionDtosAsync(
            transactions.Select(t => (t.Id, t.TransactionKind, t.Points, t.Value, t.Notes, t.CreatedAt)), companyId);

        return new PagedResult<TransactionDto>(items, totalCount, page, pageSize);
    }

    public async Task<List<TransactionDto>> ExportTransactionsAsync(int memberId, int companyId,
        string? kind = null, string? search = null)
    {
        var transactions = await FilteredTransactions(companyId, memberId, kind, search)
            .OrderByDescending(t => t.CreatedAt)
            .Take(MaxExportRows)
            .Select(t => new { t.Id, t.TransactionKind, t.Points, t.Value, t.Notes, t.CreatedAt })
            .ToListAsync();

        return await ToTransactionDtosAsync(
            transactions.Select(t => (t.Id, t.TransactionKind, t.Points, t.Value, t.Notes, t.CreatedAt)), companyId);
    }

    public async Task<List<PendingReceiptDto>> GetPendingReceiptsAsync(int companyId, int memberId)
    {
        var now = DateTime.UtcNow;
        var since = now.AddDays(-PendingReceiptsWindowDays);
        var completedVisibleSince = now.AddDays(-CompletedPendingVisibleDays);

        // Completed rows drop off after a week: by then the credit is in the transaction history.
        var rows = await db.PendingReceipts
            .AsNoTracking()
            .Where(p => p.MemberId == memberId
                     && p.TaxMachine != null
                     && p.TaxMachine.Store.CompanyId == companyId
                     && p.CreatedAt >= since
                     && !(p.Status == "Completed" && p.ProcessedAt < completedVisibleSince))
            .OrderByDescending(p => p.CreatedAt)
            .Take(MaxPendingReceipts)
            .Select(p => new
            {
                p.Id, p.QrUrl, p.Status, p.RetryCount, p.LastError, p.CreatedAt, p.ProcessedAt,
                StoreName = p.TaxMachine!.Store.BusinessName
            })
            .ToListAsync();

        if (rows.Count == 0)
            return [];

        var retryMax = await GetAadeRetryMaxCountAsync(companyId);

        // PendingReceipt has no link to the Receipt it became; the job stores the same QrUrl.
        var completedQrUrls = rows.Where(r => r.Status == "Completed").Select(r => r.QrUrl).ToList();
        var credited = await db.Receipts
            .AsNoTracking()
            .Where(r => r.MemberId == memberId && r.QrUrl != null && completedQrUrls.Contains(r.QrUrl))
            .Select(r => new { r.QrUrl, r.PointsAwarded })
            .ToListAsync();
        var pointsByQrUrl = credited
            .GroupBy(r => r.QrUrl!)
            .ToDictionary(g => g.Key, g => g.First().PointsAwarded);

        return rows.Select(r =>
        {
            string status;
            int? points = null;
            string? reason = null;

            if (r.Status == "Pending")
            {
                // The job never closes a row at the retry limit; it just stops picking it up.
                status = r.RetryCount < retryMax ? PendingReceiptStatus.Waiting : PendingReceiptStatus.GaveUp;
            }
            else if (r.Status == "Completed" && pointsByQrUrl.TryGetValue(r.QrUrl, out var awarded))
            {
                status = PendingReceiptStatus.Credited;
                points = awarded;
            }
            else if (r.Status == "Completed")
            {
                // Completed without a receipt for this member: it was already credited to someone else.
                status = PendingReceiptStatus.Rejected;
                reason = "ReceiptAlreadyExists";
            }
            else
            {
                status = PendingReceiptStatus.Rejected;
                reason = r.LastError is { } e && MemberFacingRetryReasons.Contains(e) ? e : null;
            }

            var processedAt = status is PendingReceiptStatus.Waiting or PendingReceiptStatus.GaveUp
                ? null
                : r.ProcessedAt;

            return new PendingReceiptDto(r.Id, r.CreatedAt, r.StoreName, status, points, processedAt, reason);
        }).ToList();
    }

    private async Task<int> GetAadeRetryMaxCountAsync(int companyId) =>
        await db.RewardSchemes
            .AsNoTracking()
            .Where(s => s.CompanyId == companyId && s.IsActive)
            .Select(s => (int?)s.AadeRetryMaxCount)
            .FirstOrDefaultAsync()
        ?? DefaultAadeRetryMaxCount;

    private const int MaxManualAdjustmentPoints = 99999;

    public async Task ManualAdjustmentAsync(int companyId, ManualAdjustmentRequest request, string operatorUserId)
    {
        if (request.Points == 0)
            throw new InvalidOperationException("Points must be non-zero");

        if (request.Points < -MaxManualAdjustmentPoints || request.Points > MaxManualAdjustmentPoints)
            throw new InvalidOperationException($"Points must be between -{MaxManualAdjustmentPoints} and {MaxManualAdjustmentPoints}");

        var member = await db.Members.FindAsync(request.MemberId)
            ?? throw new KeyNotFoundException($"Member {request.MemberId} not found");

        if (member.CompanyId != companyId)
            throw new InvalidOperationException("Member does not belong to this company");

        if (request.Points < 0 && member.TotalUsablePoints + request.Points < 0)
            throw new InvalidOperationException("Adjustment would result in a negative points balance");

        var scheme = await db.RewardSchemes
            .FirstOrDefaultAsync(s => s.CompanyId == member.CompanyId && s.IsActive);

        // Funnel the balance mutation + audit transaction + expiry scheduling through the
        // single authoritative primitive so manual adjustments stay consistent with every
        // other point-earning/losing flow.
        await pointsEngine.ApplyDeltaAsync(member, request.Points, "ManualAdjustment",
            notes: request.Notes, createdByUserId: operatorUserId,
            scheduleExpiry: request.Points > 0, scheme: scheme, evaluateTier: false);

        await db.SaveChangesAsync();

        // Re-evaluate tier after any manual adjustment — force even when AutoUpgradeTier=false
        await pointsEngine.CheckTierAsync(member, scheme, forceEvaluate: true, reason: "ManualAdjustment");

        await db.SaveChangesAsync();
    }

    private static ReceiptDto ToDto(Receipt r, string? mobile) => new(
        r.Id, r.MemberId, mobile, r.TaxMachineSerial,
        r.ProductCategory?.Name, r.TotalValue, r.Litres,
        r.FuelCode, r.Provider, r.PointsAwarded, r.ScannedBy, r.ScanSource, r.StoreId, r.ReceiptDateTime, r.QrUrl);
}
