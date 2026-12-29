using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Options;
using UdoWcl.ApiService.Common;
using System.Text.Json;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Services;

public class PointsEngine(
    AppDbContext db, ILogger<PointsEngine> logger, ISmsSender smsSender,
    IIdempotencyService idempotency, IAuthService authService,
    IRedemptionNotificationService? redemptionNotifier = null,
    IOptions<BrandOptions>? brandOptions = null) : IPointsEngine
{
    private readonly BrandOptions brand = brandOptions?.Value ?? new BrandOptions();

    // ── Earn ──────────────────────────────────────────────────────────────────

    public async Task<int> EarnAsync(
        int companyId, int memberId, string receiptId,
        decimal totalValue, double litres, int? productCategoryId,
        int? memberCategoryId, string? fuelCode = null, int? storeId = null,
        CancellationToken ct = default)
    {
        var scheme = await db.RewardSchemes
            .FirstOrDefaultAsync(s => s.CompanyId == companyId && s.IsActive, ct);

        // If scheme requires a minimum receipt value, enforce it in euros.
        if (scheme is { MinReceiptValueEuro: > 0m }
            && totalValue < scheme.MinReceiptValueEuro)
            return 0;

        // Load active rules for this company, ordered by priority desc
        var rules = await db.PointsRules
            .Include(r => r.FuelCodes)
            .Include(r => r.ExcludedStores)
            .Where(r => r.CompanyId == companyId && r.IsActive
                     && (r.TriggerType == "PerLitre" || r.TriggerType == "PerEuro")
                     && (r.ValidFrom == null || r.ValidFrom <= DateTime.UtcNow)
                     && (r.ValidTo   == null || r.ValidTo   >= DateTime.UtcNow)
                     && (r.MemberCategoryId == null || r.MemberCategoryId == memberCategoryId)
                     && (r.ProductCategoryId == null || r.ProductCategoryId == productCategoryId))
            .OrderByDescending(r => r.Priority)
            .ToListAsync(ct);

        logger.LogInformation("EarnAsync: company={C} fuelCode='{F}' storeId={S} rulesLoaded={N}",
            companyId, fuelCode, storeId, rules.Count);
        foreach (var dbRule in rules)
            logger.LogInformation("  Rule[{Id}] '{Name}' pri={P} fuelCodes=[{FC}]",
                dbRule.Id, dbRule.Name, dbRule.Priority,
                string.Join("|", dbRule.FuelCodes.Select(f => f.FuelCode)));

        var normalizedFuel = fuelCode?.Trim();

        // Only apply the fuel/non-fuel routing gate when the company has actually configured
        // the CompanyFuelCode registry. If the registry is empty, fall back to the old behaviour
        // and rely solely on the per-rule PointsRuleFuelCode sub-filter below.
        var companyHasFuelRegistry = await db.CompanyFuelCodes
            .AnyAsync(c => c.CompanyId == companyId, ct);

        if (companyHasFuelRegistry)
        {
            var isFuelReceipt = !string.IsNullOrEmpty(normalizedFuel) &&
                await db.CompanyFuelCodes.AnyAsync(c =>
                    c.CompanyId == companyId &&
                    c.FuelCode.Trim() == normalizedFuel, ct);

            logger.LogInformation("EarnAsync: isFuelReceipt={IsFuel}", isFuelReceipt);

            // Route: fuel receipts → PerLitre rules only; non-fuel → everything else
            rules = rules.Where(r =>
                isFuelReceipt ? r.TriggerType == "PerLitre"
                              : r.TriggerType != "PerLitre"
            ).ToList();
        }

        // Sub-filter by per-rule fuel code scoping (PointsRuleFuelCode)
        rules = rules.Where(r =>
            !r.FuelCodes.Any() ||
            (normalizedFuel != null && r.FuelCodes.Any(f =>
                f.FuelCode.Trim() == normalizedFuel))
        ).ToList();

        // Drop rules that exclude this store before picking rules[0]. A later zero-points
        // return must not swallow the fall-through. Null storeId ignores exclusions.
        if (storeId is int sid)
        {
            rules = rules.Where(r =>
                !r.ExcludedStores.Any(e => e.StoreId == sid)
            ).ToList();
        }

        if (rules.Count == 0) return 0;

        // Pick the highest-priority matching rule
        var rule = rules[0];

        bool roundUp = string.Equals(scheme?.PointsRoundingMode, "Up", StringComparison.OrdinalIgnoreCase);

        int points = rule.TriggerType switch
        {
            "PerLitre" => ApplyRounding((decimal)litres * rule.BasePointsPerUnit * rule.Multiplier, roundUp)
                          + rule.BonusPoints,
            "PerEuro"  => ApplyRounding(totalValue * rule.BasePointsPerUnit * rule.Multiplier, roundUp)
                          + rule.BonusPoints,
            _          => rule.BonusPoints
        };

        if (points <= 0) return 0;

        var member = await db.Members.FindAsync([memberId], ct);
        if (member is null)
        {
            // No member to apply the balance to; still record the transaction so we don't
            // silently drop the award, mirroring the previous "always add the transaction"
            // behaviour. This should not normally happen since memberId is validated by callers.
            db.MemberTransactions.Add(new MemberTransaction
            {
                MemberId        = memberId,
                TransactionKind = "PointsEarned",
                Points          = points,
                Value           = totalValue,
                ReceiptId       = receiptId,
                PointsRuleId    = rule.Id,
                Notes           = rule.Name
            });
            return points;
        }

        // Funnel the balance mutation + audit transaction through the single authoritative
        // primitive so it stays consistent with every other point-earning/losing flow.
        await ApplyDeltaAsync(member, points, "PointsEarned",
            notes: rule.Name, receiptId: receiptId, pointsRuleId: rule.Id, value: totalValue,
            scheduleExpiry: true, scheme: scheme, evaluateTier: true, forceTierEvaluate: false, ct: ct);

        // Note: does not call SaveChangesAsync — caller is responsible for committing
        // this together with any related entities (e.g. the Receipt) in a single
        // transaction so the receipt/points award stays atomic.
        return points;
    }

    // ── Balance mutation primitive ──────────────────────────────────────────────
    // Single authoritative place that mutates Member.TotalUsablePoints/LifeTimePoints/
    // ExpiredPoints and writes the corresponding MemberTransaction. All point-earning and
    // point-losing flows (EarnAsync, welcome bonus, birthday bonus, manual adjustments,
    // redemption, expiry) must go through this method instead of touching the member's
    // point fields directly.
    public async Task<MemberTransaction> ApplyDeltaAsync(
        Member member,
        int delta,
        string transactionKind,
        string? notes = null,
        string? receiptId = null,
        int? pointsRuleId = null,
        int? rewardTypeId = null,
        string? createdByUserId = null,
        decimal? value = null,
        bool isExpiry = false,
        bool scheduleExpiry = false,
        RewardScheme? scheme = null,
        bool evaluateTier = true,
        bool forceTierEvaluate = false,
        CancellationToken ct = default)
    {
        if (isExpiry)
        {
            var deduct = Math.Min(Math.Abs(delta), member.TotalUsablePoints);
            member.TotalUsablePoints -= deduct;
            member.ExpiredPoints     += deduct;
            delta = -deduct;
        }
        else if (delta > 0)
        {
            member.TotalUsablePoints += delta;
            member.LifeTimePoints    += delta;
        }
        else if (delta < 0)
        {
            member.TotalUsablePoints += delta;
            await ConsumeExpiryLotsAsync(member.Id, -delta, ct);
        }

        var tx = new MemberTransaction
        {
            MemberId        = member.Id,
            TransactionKind = transactionKind,
            Points          = delta,
            Value           = value ?? 0,
            ReceiptId       = receiptId,
            PointsRuleId    = pointsRuleId,
            RewardTypeId    = rewardTypeId,
            Notes           = notes,
            CreatedByUserId = createdByUserId
        };
        db.MemberTransactions.Add(tx);

        // Honour the documented contract: a null scheme means "look it up", not "no scheme".
        // Without this, expiry scheduling and tier evaluation silently no-op for callers that
        // don't pass the scheme (birthday bonus, manual adjustment).
        var needsScheme = (delta > 0 && scheduleExpiry) || evaluateTier;
        if (scheme is null && needsScheme)
            scheme = await db.RewardSchemes
                .FirstOrDefaultAsync(s => s.CompanyId == member.CompanyId && s.IsActive, ct);

        if (delta > 0 && scheduleExpiry)
            await ScheduleExpiryAsync(member.Id, member.CompanyId, delta, scheme, ct);

        if (evaluateTier)
            await CheckTierAsync(member, scheme, forceTierEvaluate, transactionKind, ct);

        return tx;
    }


    // Schedule expiry helper
    public async Task ScheduleExpiryAsync(int memberId, int companyId, int points, CancellationToken ct = default)
    {
        var scheme = await db.RewardSchemes
            .FirstOrDefaultAsync(s => s.CompanyId == companyId && s.IsActive, ct);

        await ScheduleExpiryAsync(memberId, companyId, points, scheme, ct);
    }

    // Overload allowing callers that already loaded the active scheme (e.g. EarnAsync)
    // to avoid re-querying RewardSchemes for the same company within one logical operation.
    private Task ScheduleExpiryAsync(int memberId, int companyId, int points, RewardScheme? scheme, CancellationToken ct = default)
    {
        if (scheme is not { ExpiryPolicy: not "None", ExpiryMonths: > 0 })
            return Task.CompletedTask;

        var months = scheme.ExpiryMonths!.Value;
        DateTime expiresAt = scheme.ExpiryPolicy == "Anniversary"
            ? new DateTime(DateTime.UtcNow.Year + 1, 1, 1, 0, 0, 0, DateTimeKind.Utc)
            : DateTime.UtcNow.AddMonths(months);

        db.PointsExpiries.Add(new PointsExpiry
        {
            MemberId        = memberId,
            Points          = points,
            RemainingPoints = points,
            ExpiresAt       = expiresAt
        });

        return Task.CompletedTask;
    }

    // Spends use up the member's open expiry lots soonest-expiring first, so expiry later removes
    // only points that are genuinely left. Whatever the lots cannot cover came from points that
    // never expire (e.g. welcome bonus) and needs no bookkeeping. Lots with a NULL
    // RemainingPoints are legacy rows awaiting PointsExpiryBackfillService, which replays the
    // full ledger (including this spend), so they are deliberately left untouched here.
    private async Task ConsumeExpiryLotsAsync(int memberId, int amount, CancellationToken ct)
    {
        var persisted = await db.PointsExpiries
            .Where(e => e.MemberId == memberId && !e.IsExpired && e.RemainingPoints > 0)
            .ToListAsync(ct);

        // Include lots added earlier in this same unit of work but not yet saved.
        var pending = db.ChangeTracker.Entries<PointsExpiry>()
            .Where(en => en.State == EntityState.Added)
            .Select(en => en.Entity)
            .Where(e => e.MemberId == memberId && !e.IsExpired && e.RemainingPoints > 0);

        var lots = persisted.Union(pending)
            .OrderBy(e => e.ExpiresAt)
            .ThenBy(e => e.CreatedAt)
            .ThenBy(e => e.Id);

        foreach (var lot in lots)
        {
            if (amount <= 0) break;
            var take = Math.Min(amount, lot.RemainingPoints!.Value);
            lot.RemainingPoints -= take;
            amount -= take;
        }
    }
    // ── Redeem

    public async Task<(bool success, string? error, RedemptionDto? redemption)> RedeemAsync(
        int companyId, CreateRedemptionRequest request, string? operatorUserId,
        CancellationToken ct = default)
    {
        // Retry once on a concurrency conflict (e.g. a concurrent redemption for the same
        // member changed the row between our read and write) by re-running the whole
        // check-and-redeem sequence against fresh data.
        const int maxAttempts = 2;
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            var (result, isConcurrencyConflict) = await TryRedeemAsync(companyId, request, operatorUserId, ct);
            if (!isConcurrencyConflict || attempt == maxAttempts)
                return result;
        }

        return (false, "ConcurrencyConflict", null);
    }

    private async Task<((bool success, string? error, RedemptionDto? redemption) result, bool isConcurrencyConflict)> TryRedeemAsync(
        int companyId, CreateRedemptionRequest request, string? operatorUserId,
        CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        var member = await db.Members
            .FirstOrDefaultAsync(m => m.Id == request.MemberId && m.CompanyId == companyId && m.IsActive, ct);
        if (member is null) return NotConflict((false, "MemberNotFound", null));
        if (!member.ProfileCompleted) return NotConflict((false, "ProfileNotCompleted", null));

        var reward = await db.RewardTypes
            .Include(r => r.MemberCategory)
            .FirstOrDefaultAsync(r => r.Id == request.RewardTypeId && r.CompanyId == companyId && r.IsActive
                && (r.ValidFrom == null || r.ValidFrom <= DateTime.UtcNow)
                && (r.ValidTo   == null || r.ValidTo   >= DateTime.UtcNow), ct);
        if (reward is null) return NotConflict((false, "RewardNotFound", null));

        if (request.StoreId is > 0 && !await StoreBelongsToCompanyAsync(companyId, request.StoreId.Value, ct))
            return NotConflict((false, "StoreNotInCompany", null));

        // Tier gate
        if (reward.MemberCategoryId.HasValue && member.CategoryId != reward.MemberCategoryId)
            return NotConflict((false, "TierNotEligible", null));

        // Points check
        var scheme = await db.RewardSchemes.FirstOrDefaultAsync(s => s.CompanyId == companyId && s.IsActive, ct);
        int minPoints = scheme?.MinPointsToRedeem ?? 0;
        if (member.TotalUsablePoints < reward.PointsCost)
            return NotConflict((false, "InsufficientPoints", null));
        if (member.TotalUsablePoints < minPoints)
            return NotConflict((false, "BelowMinimumRedeemThreshold", null));

        // Max redemptions check
        if (reward.MaxRedemptionsPerMember.HasValue)
        {
            var count = await db.Redemptions
                .CountAsync(r => r.MemberId == request.MemberId && r.RewardTypeId == request.RewardTypeId
                              && r.Status != "Cancelled", ct);
            if (count >= reward.MaxRedemptionsPerMember.Value)
                return NotConflict((false, "MaxRedemptionsReached", null));
        }

        // Max issued per member per day (rolling 24 h) check
        if (reward.MaxIssuedPerMember.HasValue)
        {
            var since = DateTime.UtcNow.AddHours(-24);
            var issuedToday = await db.Redemptions
                .CountAsync(r => r.MemberId == request.MemberId && r.RewardTypeId == request.RewardTypeId
                              && r.Status != "Cancelled" && r.IssuedAt >= since, ct);
            if (issuedToday >= reward.MaxIssuedPerMember.Value)
                return NotConflict((false, "MaxIssuedPerMemberReached", null));
        }

        // Build coupon code for Coupon rewards
        string? couponCode = reward.RewardKind == "Coupon"
            ? $"U-{Guid.NewGuid().ToString("N")[..8].ToUpper()}"
            : null;

        DateTime? expiresAt = scheme is { ExpiryMonths: > 0 }
            ? DateTime.UtcNow.AddMonths(scheme.ExpiryMonths!.Value)
            : null;

        // Deduct points + record transaction through the single authoritative balance-mutation
        // primitive. Tier is not re-evaluated on redemption, matching prior behaviour.
        var tx = await ApplyDeltaAsync(member, -reward.PointsCost, "PointsRedeemed",
            notes: reward.Name, rewardTypeId: reward.Id, createdByUserId: operatorUserId,
            value: reward.Value, evaluateTier: false, ct: ct);

        bool instantUse = request.StoreId is > 0
            && !(reward.RewardKind == "Coupon" && reward.MemberCategoryId != null);
        var now = DateTime.UtcNow;

        var redemption = new Redemption
        {
            MemberId             = member.Id,
            RewardTypeId         = reward.Id,
            Transaction          = tx, // let EF resolve the FK once both entities are saved together
            PointsSpent          = reward.PointsCost,
            Value                = reward.Value,
            // Snapshot the reward's cost economics as they were at redemption time — later
            // edits to RewardType.FundedCost/EstimatedCost must never change the historical
            // cost of this redemption (see CampaignAttributionJob).
            FundedCost           = reward.FundedCost,
            EstimatedCost        = reward.EstimatedCost,
            Status               = instantUse ? "Used" : "Issued",
            CouponCode           = couponCode,
            IssuedAt             = now,
            UsedAt               = instantUse ? now : null,
            ExpiresAt            = expiresAt,
            RedeemedAtStoreId    = instantUse ? request.StoreId : null,
            RedeemedByUserId     = operatorUserId
        };
        db.Redemptions.Add(redemption);

        // Single atomic save: balance deduction, transaction, and redemption commit together.
        // The Member.Version (xmin) concurrency token ensures a concurrent redemption for the
        // same member that changed the row in the meantime causes this save to throw
        // DbUpdateConcurrencyException rather than silently overwriting the balance.
        try
        {
            // Persist redemption, member balance and transaction so we can compute the final DTO (Id assigned)
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(ct);
            return ((false, (string?)null, null), true);
        }

        var regStoreName = member.RegStore?.BusinessName;
        if (regStoreName is null && member.RegStoreId is int regStoreId)
        {
            regStoreName = await db.Stores.AsNoTracking()
                .Where(s => s.Id == regStoreId)
                .Select(s => s.BusinessName)
                .FirstOrDefaultAsync(ct);
        }

        // Build the HTTP response payload to persist in the idempotency table
        var dto = MapRedemption(redemption, member.MobileNumber, reward.Name, storeName: null, memberRegStoreName: regStoreName);
        var payload = JsonSerializer.Serialize(ApiResponse<RedemptionDto>.Ok(dto));

        // Add idempotency record to the same DbContext/transaction so it commits atomically.
        idempotency.AddToContext(new IdempotencyKey
        {
            Scope = "Redemption",
            Key = request.IdempotencyKey,
            CompanyId = companyId,
            MemberId = member.Id,
            ResponseStatusCode = 200,
            ResponsePayload = payload
        });

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            // If the idempotency row was inserted by a concurrent request, replay that
            // request's committed result instead of surfacing a generic failure.
            var msg = ex.InnerException?.Message ?? ex.Message;
            if (msg.Contains("duplicate key") || msg.Contains("23505"))
            {
                await transaction.RollbackAsync(ct);
                var winner = await idempotency.GetAsync("Redemption", request.IdempotencyKey);
                if (winner?.ResponsePayload is not null && winner.BelongsTo(companyId, member.Id))
                {
                    var cached = JsonSerializer.Deserialize<ApiResponse<RedemptionDto>>(winner.ResponsePayload);
                    return ((winner.ResponseStatusCode == 200, cached?.ErrorMessage, cached?.Data), true);
                }
                return ((false, "ConcurrentDuplicateKey", (RedemptionDto?)null), true);
            }
            throw;
        }

        await transaction.CommitAsync(ct);

        // Send SMS notification if configured (outside the DB transaction — a delivery
        // failure here must not roll back an already-committed redemption).
        if (reward.SendSmsOnRedemption && !string.IsNullOrEmpty(member.MobileNumber))
        {
            try
            {
                var smsText = $"H ΕΞΑΡΓΥΡΩΣΗ ΟΛΟΚΛΗΡΩΘΗΚΕ ΕΠΙΤΥΧΩΣ. ΥΠΟΣΤΗΡΙΞΗ: {brand.SupportEmail.ToUpperInvariant()}. ΔΩΡΟ: {reward.Name}"
                    + (!string.IsNullOrEmpty(couponCode) ? $" ΚΩΔΙΚΟΣ: {couponCode}" : "");
                await smsSender.SendAsync(member.MobileNumber, smsText);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "PointsEngine: failed to send redemption SMS for member {MemberId}", member.Id);
            }
        }

        return NotConflict((true, null, MapRedemption(redemption, member.MobileNumber, reward.Name, storeName: null, memberRegStoreName: regStoreName)));
    }

    private static ((bool success, string? error, RedemptionDto? redemption) result, bool isConcurrencyConflict) NotConflict(
        (bool success, string? error, RedemptionDto? redemption) result) => (result, false);

    // ── Use ───────────────────────────────────────────────────────────────────

    private Task<bool> StoreBelongsToCompanyAsync(int companyId, int storeId, CancellationToken ct) =>
        db.Stores.AnyAsync(s => s.Id == storeId && s.CompanyId == companyId, ct);

    public async Task<(bool success, string? error)> UseRedemptionAsync(
        int companyId, int redemptionId, int storeId, string operatorUserId,
        CancellationToken ct = default)
    {
        var r = await db.Redemptions
            .Include(r => r.Member)
            .FirstOrDefaultAsync(r => r.Id == redemptionId && r.Member.CompanyId == companyId, ct);

        if (r is null) return (false, "NotFound");
        if (r.Status != "Issued") return (false, $"InvalidStatus:{r.Status}");
        if (r.ExpiresAt.HasValue && r.ExpiresAt < DateTime.UtcNow)
        {
            r.Status = "Expired";
            await db.SaveChangesAsync(ct);
            return (false, "Expired");
        }

        if (!await StoreBelongsToCompanyAsync(companyId, storeId, ct))
            return (false, "StoreNotInCompany");

        r.Status             = "Used";
        r.UsedAt             = DateTime.UtcNow;
        r.RedeemedAtStoreId  = storeId;
        r.RedeemedByUserId   = operatorUserId;
        await db.SaveChangesAsync(ct);
        return (true, null);
    }

    // ── Redemption OTP challenge/confirm (tiered coupons) ──────────────────────────────

    private static bool RequiresOtpConfirmation(RewardType reward) =>
        reward.RewardKind == "Coupon" && reward.MemberCategoryId != null;

    public async Task<(bool success, string? error, ChallengeRedemptionResponse? data)> ChallengeRedemptionAsync(
        int companyId, ChallengeRedemptionRequest request, CancellationToken ct = default)
    {
        var member = await db.Members
            .FirstOrDefaultAsync(m => m.Id == request.MemberId && m.CompanyId == companyId && m.IsActive, ct);
        if (member is null) return (false, "MemberNotFound", null);
        if (!member.ProfileCompleted) return (false, "ProfileNotCompleted", null);

        var reward = await db.RewardTypes
            .FirstOrDefaultAsync(r => r.Id == request.RewardTypeId && r.CompanyId == companyId && r.IsActive
                && (r.ValidFrom == null || r.ValidFrom <= DateTime.UtcNow)
                && (r.ValidTo   == null || r.ValidTo   >= DateTime.UtcNow), ct);
        if (reward is null) return (false, "RewardNotFound", null);

        // This flow only exists for tiered coupons — anything else must use the direct
        // POST /redemptions endpoint. Never let a caller substitute the OTP flow for something
        // it wasn't designed for; that would create a confusing, inconsistent evidence trail.
        if (!RequiresOtpConfirmation(reward))
            return (false, "OtpConfirmationNotRequired", null);

        if (reward.MemberCategoryId.HasValue && member.CategoryId != reward.MemberCategoryId)
            return (false, "TierNotEligible", null);

        var scheme = await db.RewardSchemes.FirstOrDefaultAsync(s => s.CompanyId == companyId && s.IsActive, ct);
        int minPoints = scheme?.MinPointsToRedeem ?? 0;
        if (member.TotalUsablePoints < reward.PointsCost)
            return (false, "InsufficientPoints", null);
        if (member.TotalUsablePoints < minPoints)
            return (false, "BelowMinimumRedeemThreshold", null);

        if (reward.MaxRedemptionsPerMember.HasValue)
        {
            var count = await db.Redemptions
                .CountAsync(r => r.MemberId == request.MemberId && r.RewardTypeId == request.RewardTypeId
                              && r.Status != "Cancelled", ct);
            if (count >= reward.MaxRedemptionsPerMember.Value)
                return (false, "MaxRedemptionsReached", null);
        }

        if (reward.MaxIssuedPerMember.HasValue)
        {
            var since = DateTime.UtcNow.AddHours(-24);
            var issuedToday = await db.Redemptions
                .CountAsync(r => r.MemberId == request.MemberId && r.RewardTypeId == request.RewardTypeId
                              && r.Status != "Cancelled" && r.IssuedAt >= since, ct);
            if (issuedToday >= reward.MaxIssuedPerMember.Value)
                return (false, "MaxIssuedPerMemberReached", null);
        }

        if (string.IsNullOrEmpty(member.MobileNumber))
            return (false, "MemberNotFound", null);

        try
        {
            await authService.SendOtpAsync(member.MobileNumber, "RedemptionConfirm");
        }
        catch (OtpRateLimitedException)
        {
            // "TooManyRequests" is already localized by published app versions.
            return (false, "TooManyRequests", null);
        }
        catch (OtpDeliveryFailedException)
        {
            return (false, "OtpDeliveryFailed", null);
        }

        // Snapshot mobile/name/points-before now — this must reflect what was true at the
        // moment the OTP was sent, regardless of later profile edits.
        var confirmation = new RedemptionConfirmation
        {
            CompanyId       = companyId,
            MemberId        = member.Id,
            RewardTypeId    = reward.Id,
            MobileNumber    = member.MobileNumber,
            MemberFirstName = member.FirstName,
            MemberLastName  = member.LastName,
            PointsBefore    = member.TotalUsablePoints,
            SmsSentAt       = DateTime.UtcNow,
            Status          = "Pending"
        };
        db.RedemptionConfirmations.Add(confirmation);
        await db.SaveChangesAsync(ct);

        return (true, null, new ChallengeRedemptionResponse(confirmation.Id, member.MobileNumber));
    }

    public async Task<(bool success, string? error, RedemptionDto? redemption)> ConfirmRedemptionAsync(
        int companyId, ConfirmRedemptionRequest request, string? operatorUserId,
        CancellationToken ct = default)
    {
        var confirmation = await db.RedemptionConfirmations
            .Include(c => c.Member)
            .Include(c => c.RewardType)
            .FirstOrDefaultAsync(c => c.Id == request.ConfirmationId && c.CompanyId == companyId, ct);
        if (confirmation is null) return (false, "NotFound", null);
        if (confirmation.Status != "Pending") return (false, $"InvalidStatus:{confirmation.Status}", null);

        // Atomic check-and-consume against the same mobile/purpose the challenge sent to —
        // never trust a client-side "verify then separately redeem" flow.
        var (otpValid, otpError) = await authService.ConsumeOtpAsync(
            confirmation.MobileNumber, request.OtpCode, "RedemptionConfirm");
        if (!otpValid) return (false, otpError, null);

        var member = confirmation.Member;
        var reward = confirmation.RewardType;

        if (member.TotalUsablePoints < reward.PointsCost)
        {
            confirmation.Status = "Cancelled";
            await db.SaveChangesAsync(ct);
            return (false, "InsufficientPoints", null);
        }

        var createReq = new CreateRedemptionRequest(
            member.Id, reward.Id, request.StoreId, request.IdempotencyKey);
        var (success, error, dto) = await RedeemAsync(companyId, createReq, operatorUserId, ct);
        if (!success)
        {
            confirmation.Status = "Cancelled";
            await db.SaveChangesAsync(ct);
            return (false, error, null);
        }

        confirmation.Status       = "Confirmed";
        confirmation.ConfirmedAt  = DateTime.UtcNow;
        confirmation.RedemptionId = dto!.Id;
        confirmation.PointsAfter  = member.TotalUsablePoints;
        await db.SaveChangesAsync(ct);

        // Notify the tier's staff/partner recipients so the order can be placed. Runs only once
        // per confirmation (Pending guard + atomic OTP consume) and never fails the redemption.
        if (redemptionNotifier is not null)
            await redemptionNotifier.NotifyTierRedemptionConfirmedAsync(
                confirmation, reward, dto.Id, dto.CouponCode, ct);

        return (true, null, dto);
    }

    // ── Tier upgrade ──────────────────────────────────────────────────────────

    public async Task CheckTierAsync(Member member, RewardScheme? scheme,
        bool forceEvaluate = false, string reason = "AutomaticEvaluation", CancellationToken ct = default)
    {
        if (!forceEvaluate && (scheme is null || !scheme.AutoUpgradeTier)) return;

        var categories = await db.MemberCategories
            .Where(c => c.CompanyId == member.CompanyId)
            .OrderByDescending(c => c.MinLifeTimePoints)
            .ToListAsync(ct);

        // Evaluate each category's threshold — lifetime or rolling window.
        // Pick the highest-threshold category the member currently qualifies for.
        // Rolling-window counts PointsEarned, ManualAdjustment, and WelcomeBonus
        // so that operator adjustments and sign-up bonuses contribute to tier.
        int? newCategoryId = null;
        foreach (var cat in categories)
        {
            int qualifyingPoints;
            if (cat.ValidationWindowMonths > 0)
            {
                var windowStart = DateTime.UtcNow.AddMonths(-cat.ValidationWindowMonths);
                qualifyingPoints = await db.MemberTransactions
                    .Where(t => t.MemberId == member.Id
                             && (t.TransactionKind == "PointsEarned"
                                 || t.TransactionKind == "ManualAdjustment"
                                 || t.TransactionKind == "WelcomeBonus"
                                 || t.TransactionKind == "BirthdayBonus")
                             && t.Points > 0
                             && t.CreatedAt >= windowStart)
                    .SumAsync(t => t.Points, ct);
            }
            else
            {
                qualifyingPoints = member.LifeTimePoints;
            }

            if (qualifyingPoints >= cat.MinLifeTimePoints)
            {
                newCategoryId = cat.Id;
                break;
            }
        }

        var previousCategoryId = member.CategoryId;
        member.CategoryId = newCategoryId;

        // Preserve a replayable history of tier movements — never rely on Member.CategoryId
        // alone, since it only reflects the current state.
        if (newCategoryId != previousCategoryId)
        {
            db.MemberTierHistories.Add(new MemberTierHistory
            {
                MemberId           = member.Id,
                CompanyId          = member.CompanyId,
                PreviousCategoryId = previousCategoryId,
                NewCategoryId      = newCategoryId,
                Reason             = reason
            });
        }

        // Send tier-upgrade SMS if the member moved into a new (non-null) category that has SMS enabled
        if (newCategoryId.HasValue && newCategoryId != previousCategoryId)
        {
            var newCategory = categories.FirstOrDefault(c => c.Id == newCategoryId.Value);
            if (newCategory is { SendSmsOnTierUpgrade: true } && !string.IsNullOrEmpty(member.MobileNumber))
            {
                try
                {
                    await smsSender.SendAsync(member.MobileNumber,
                        $"KAΛΩΣ HPΘEΣ ΣTHN KATHΓOPIA {newCategory.Name}. ENEPΓOΠOIHΘHKE H ΛIΣTA ΔΩPΩN ΣTHN EΦAPMOΓH ΣOY");
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "PointsEngine: failed to send tier-upgrade SMS for member {MemberId}", member.Id);
                }
            }
        }
    }

    // ── Mapping ───────────────────────────────────────────────────────────────

    private static int ApplyRounding(decimal value, bool roundUp) =>
        roundUp ? (int)Math.Round(value, MidpointRounding.AwayFromZero) : (int)value;

    private static RedemptionDto MapRedemption(
        Redemption r, string? mobile, string rewardName, string? storeName, string? memberRegStoreName = null) =>
        new(r.Id, r.MemberId, mobile, null, r.RewardTypeId, rewardName,
            r.PointsSpent, r.Value, r.Status, r.CouponCode,
            r.IssuedAt, r.UsedAt, r.ExpiresAt, storeName, r.RedeemedAtStoreId, r.CreatedAt, null,
            r.FundedCost, r.EstimatedCost, memberRegStoreName);
}
