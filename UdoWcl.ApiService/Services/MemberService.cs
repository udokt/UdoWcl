using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Options;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Services;

public class MemberService(
    AppDbContext db,
    IEmailSender emailSender,
    IPointsEngine pointsEngine,
    IConsentService consentService,
    IConsentActorAccessor consentActorAccessor,
    IOptions<BrandOptions>? brandOptions = null) : IMemberService
{
    private readonly BrandOptions brand = brandOptions?.Value ?? new BrandOptions();

    public async Task<MemberDetailDto?> GetByMobileAsync(int companyId, string mobileNumber)
    {
        var m = await db.Members
            .Include(x => x.Category)
            .Include(x => x.RegStore)
            .FirstOrDefaultAsync(x => x.CompanyId == companyId && x.MobileNumber == mobileNumber);
        return m is null ? null : ToDetail(m);
    }

    public async Task<MemberDetailDto?> GetByCardAsync(int companyId, string cardNumber)
    {
        var m = await db.Members
            .Include(x => x.Category)
            .Include(x => x.RegStore)
            .FirstOrDefaultAsync(x => x.CompanyId == companyId && x.PhysicalCardNumber == cardNumber);
        return m is null ? null : ToDetail(m);
    }

    public async Task<MemberDetailDto?> GetByIdAsync(int companyId, int id)
    {
        var m = await db.Members
            .Include(x => x.Category)
            .Include(x => x.RegStore)
            .FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId);
        return m is null ? null : ToDetail(m);
    }

    public async Task<PagedResult<MemberSummaryDto>> GetByCompanyAsync(
        int companyId, string? search = null, string? status = null, string? source = null,
        string? category = null, int page = 1, int pageSize = 50, CancellationToken ct = default,
        int? storeId = null, int? purchasedStoreId = null, string? sort = null)
    {
        var query = db.Members.Where(x => x.CompanyId == companyId);

        if (storeId is > 0)
            query = query.Where(x => x.RegStoreId == storeId);

        if (purchasedStoreId is > 0)
            query = query.Where(x => db.Receipts.Any(r => r.MemberId == x.Id && r.StoreId == purchasedStoreId));

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            query = query.Where(x =>
                x.MobileNumber.Contains(term) ||
                ((x.FirstName ?? "") + " " + (x.LastName ?? "")).ToLower().Contains(term));
        }

        query = status switch
        {
            "active" => query.Where(x => x.IsActive),
            "inactive" => query.Where(x => !x.IsActive),
            _ => query
        };

        query = source switch
        {
            "store" => query.Where(x => x.RegStoreId != null),
            "self" => query.Where(x => x.RegStoreId == null),
            _ => query
        };

        if (!string.IsNullOrWhiteSpace(category) && category != "all")
        {
            query = category == "none"
                ? query.Where(x => x.Category == null)
                : query.Where(x => x.Category != null && x.Category.Name.ToLower() == category.ToLower());
        }

        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);

        var totalCount = await query.CountAsync(ct);

        IOrderedQueryable<Member> ordered = sort switch
        {
            "points" => query
                .OrderByDescending(x => x.TotalUsablePoints)
                .ThenByDescending(x => x.Id),
            "name" => query
                .OrderBy(x => (x.FirstName ?? "") == "" && (x.LastName ?? "") == "")
                .ThenBy(x => x.FirstName)
                .ThenBy(x => x.LastName)
                .ThenBy(x => x.Id),
            _ => query
                .OrderByDescending(x => x.RegDate)
                .ThenByDescending(x => x.Id)
        };

        var items = await ordered
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new MemberSummaryDto(
                x.Id, x.MobileNumber, x.FirstName, x.LastName, x.Email,
                x.TotalUsablePoints, x.LifeTimePoints,
                x.Category != null ? x.Category.Name : null, x.IsActive,
                x.RegDate, x.RegSource,
                x.RegStore != null ? x.RegStore.BusinessName : null,
                x.IsPendingDeletion, x.DeletionScheduledFor))
            .ToListAsync(ct);

        return new PagedResult<MemberSummaryDto>(items, totalCount, page, pageSize);
    }

    public async Task<MemberDetailDto> RegisterAsync(int companyId, RegisterMemberRequest req)
    {
        // Staff (operator/admin/cashier) may only create members while the company's reward
        // programme is active. Self-service registration (Member actor) and background/migration
        // callers (System actor) are intentionally exempt. Active-scheme lookup mirrors
        // PointsEngine.EarnAsync: an absent OR explicitly deactivated scheme both block creation.
        if (consentActorAccessor.Current.ActorType == ConsentActorType.AppUser)
        {
            var activeScheme = await db.RewardSchemes
                .FirstOrDefaultAsync(s => s.CompanyId == companyId && s.IsActive);
            if (activeScheme is null)
                throw new InvalidOperationException("Scheme inactive");
        }

        var exists = await db.Members.AnyAsync(x => x.CompanyId == companyId && x.MobileNumber == req.MobileNumber);
        if (exists)
            throw new InvalidOperationException("MobileAlreadyRegistered");

        if (req.RegStoreId is { } regStoreId
            && !await db.Stores.AnyAsync(s => s.Id == regStoreId && s.CompanyId == companyId))
            throw new InvalidOperationException("StoreNotInCompany");

        var member = new Member
        {
            CompanyId = companyId,
            MobileNumber = req.MobileNumber,
            FirstName = req.FirstName,
            LastName = req.LastName,
            Email = req.Email,
            BirthDate = req.BirthDate.HasValue
                ? DateTime.SpecifyKind(req.BirthDate.Value, DateTimeKind.Utc)
                : null,
            Address = req.Address,
            City = req.City,
            PostCode = req.PostCode,
            RegStoreId = req.RegStoreId,
            RegSource = req.RegSource,
            ProfileCompleted = !string.IsNullOrWhiteSpace(req.FirstName)
        };

        // Registration records the declared position on every channel — including an explicit
        // "no" — so a later audit can distinguish a refusal from an untouched default.
        var actor = consentActorAccessor.Current;
        await consentService.ApplyAsync(member, new ConsentDecision
        {
            Sms = req.ConsentSms,
            Email = req.ConsentEmail,
            Viber = req.ConsentViber,
            Source = ConsentSource.Registration,
            ActorType = actor.ActorType,
            ActorUserId = actor.ActorUserId,
            IpAddress = actor.IpAddress,
            RecordUnchanged = true
        });

        db.Members.Add(member);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex)
        {
            var inner = ex.InnerException?.Message ?? ex.Message;
            if (inner.Contains("unique") || inner.Contains("duplicate") || inner.Contains("ix_"))
                throw new InvalidOperationException("MobileAlreadyRegistered");
            if (inner.Contains("foreign key") || inner.Contains("violates") || inner.Contains("fk_"))
                throw new InvalidOperationException("RegisterFailed");
            throw new InvalidOperationException("RegisterFailed");
        }

        // Award 50-point welcome bonus through the single authoritative balance-mutation
        // primitive, and force a tier re-evaluation even when AutoUpgradeTier=false.
        const int WelcomeBonusPoints = 50;
        var welcomeScheme = await db.RewardSchemes
            .FirstOrDefaultAsync(s => s.CompanyId == member.CompanyId && s.IsActive);
        await pointsEngine.ApplyDeltaAsync(member, WelcomeBonusPoints, "WelcomeBonus",
            notes: "Μπόνους Εγγραφής", scheme: welcomeScheme, evaluateTier: true, forceTierEvaluate: true);

        await db.SaveChangesAsync();

        return ToDetail(member);
    }

    private async Task<Member> GetOwnedMemberAsync(int companyId, int id) =>
        await db.Members.FirstOrDefaultAsync(m => m.Id == id && m.CompanyId == companyId)
            ?? throw new KeyNotFoundException($"Member {id} not found");

    public async Task UpdateAsync(int companyId, int id, UpdateMemberRequest req)
    {
        var m = await GetOwnedMemberAsync(companyId, id);
        m.FirstName = req.FirstName;
        m.LastName = req.LastName;
        m.Email = req.Email;
        // Null means "not included in this request" — e.g. the communication-preferences
        // screen only sends name/email/consent and must not wipe out birth date/address
        // fields it never displayed. Same "omitted = leave unchanged" contract as consent.
        if (req.BirthDate.HasValue)
            m.BirthDate = DateTime.SpecifyKind(req.BirthDate.Value, DateTimeKind.Utc);
        if (req.Address is not null)
            m.Address = req.Address;
        if (req.City is not null)
            m.City = req.City;
        if (req.PostCode is not null)
            m.PostCode = req.PostCode;

        var actor = consentActorAccessor.Current;
        await consentService.ApplyAsync(m, new ConsentDecision
        {
            Sms = req.ConsentSms,
            Email = req.ConsentEmail,
            Viber = req.ConsentViber,
            Source = actor.ActorType == ConsentActorType.AppUser
                ? ConsentSource.Operator
                : ConsentSource.MemberSelfService,
            ActorType = actor.ActorType,
            ActorUserId = actor.ActorUserId,
            IpAddress = actor.IpAddress
        });

        m.ProfileCompleted = !string.IsNullOrWhiteSpace(req.FirstName);
        await db.SaveChangesAsync();
    }

    public async Task UpdateCardAddressAsync(int companyId, int id, UpdateMemberCardAddressRequest req)
    {
        var m = await db.Members.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId)
            ?? throw new KeyNotFoundException($"Member {id} not found");

        string? card = null;
        var setCard = req.PhysicalCardNumber is not null;
        if (setCard)
        {
            card = NormalizeOptional(req.PhysicalCardNumber!, MaxCardLength, "InvalidCardNumber");
            if (card is not null
                && !string.Equals(card, m.PhysicalCardNumber, StringComparison.Ordinal)
                && await db.Members.AnyAsync(x =>
                    x.CompanyId == companyId && x.Id != id && x.PhysicalCardNumber == card))
                throw new InvalidOperationException("CardNumberInUse");
        }

        var address = req.Address is null ? null : NormalizeOptional(req.Address, MaxAddressLength, "InvalidAddress");
        var city = req.City is null ? null : NormalizeOptional(req.City, MaxCityLength, "InvalidCity");
        var postCode = req.PostCode is null ? null : NormalizePostCode(req.PostCode);

        if (setCard) m.PhysicalCardNumber = card;
        if (req.Address is not null) m.Address = address;
        if (req.City is not null) m.City = city;
        if (req.PostCode is not null) m.PostCode = postCode;

        await db.SaveChangesAsync();
    }

    private const int MaxCardLength = 50;
    private const int MaxAddressLength = 500;
    private const int MaxCityLength = 100;

    private static string? NormalizeOptional(string value, int maxLength, string errorCode)
    {
        var trimmed = value.Trim();
        if (trimmed.Length == 0) return null;
        if (trimmed.Length > maxLength) throw new ArgumentException(errorCode);
        return trimmed;
    }

    private static string? NormalizePostCode(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Length == 0) return null;
        if (trimmed.Length != 5 || !trimmed.All(char.IsDigit))
            throw new ArgumentException("InvalidPostCode");
        return trimmed;
    }

    public async Task DeactivateAsync(int companyId, int id)
    {
        var m = await GetOwnedMemberAsync(companyId, id);
        m.IsActive = false;
        await db.SaveChangesAsync();
    }

    public async Task PatchLimitOverrideAsync(int companyId, int id, bool bypass)
    {
        var m = await GetOwnedMemberAsync(companyId, id);
        m.BypassDailyReceiptLimit = bypass;
        await db.SaveChangesAsync();
    }

    public async Task RequestDeletionAsync(int companyId, int id)
    {
        var m = await GetOwnedMemberAsync(companyId, id);

        if (m.IsPendingDeletion)
            throw new InvalidOperationException("AlreadyPendingDeletion");

        m.IsActive = false;
        m.IsPendingDeletion = true;
        m.DeletionRequestedAt = DateTime.UtcNow;
        m.DeletionScheduledFor = DateTime.UtcNow.AddDays(20);

        var actor = consentActorAccessor.Current;
        await consentService.ApplyAsync(m, new ConsentDecision
        {
            Sms = false,
            Email = false,
            Viber = false,
            Source = ConsentSource.AccountDeletion,
            ActorType = actor.ActorType,
            ActorUserId = actor.ActorUserId,
            IpAddress = actor.IpAddress,
            Notes = "Revoked automatically by account deletion request"
        });

        await db.SaveChangesAsync();

        if (!string.IsNullOrWhiteSpace(m.Email))
        {
            var scheduledDate = m.DeletionScheduledFor!.Value.ToString("dd/MM/yyyy");
            var subject = "Αίτημα Διαγραφής Λογαριασμού";
            var body = $"""
                <p>Αγαπητέ/ή {m.FirstName ?? "μέλος"},</p>
                <p>Λάβαμε το αίτημά σας για διαγραφή του λογαριασμού σας στο πρόγραμμα επιβράβευσης.</p>
                <p>Ο λογαριασμός σας έχει <strong>απενεργοποιηθεί άμεσα</strong> και δεν θα λαμβάνετε πλέον 
                ενημερώσεις ή προωθητικές επικοινωνίες.</p>
                <p>Η <strong>οριστική διαγραφή</strong> είναι προγραμματισμένη για 
                <strong>{scheduledDate}</strong> (περίοδος χάριτος 20 ημερών).</p>
                <p>Εάν επιθυμείτε να <strong>ακυρώσετε</strong> αυτό το αίτημα πριν από την παραπάνω ημερομηνία, 
                επικοινωνήστε μαζί μας:</p>
                <ul>
                    <li>Email: <a href="mailto:{brand.SupportEmail}">{brand.SupportEmail}</a></li>
                    <li>Τηλέφωνο: +30 210 0000000</li>
                </ul>
                <p>Μετά την οριστική διαγραφή, τα προσωπικά σας δεδομένα θα διαγραφούν πλήρως.</p>
                <p>Με εκτίμηση,<br/>Η ομάδα {brand.Name}</p>
                """;

            await emailSender.SendAsync(m.Email, subject, body);
        }
    }

    public async Task CancelDeletionAsync(int companyId, int id)
    {
        var m = await GetOwnedMemberAsync(companyId, id);

        if (!m.IsPendingDeletion)
            throw new InvalidOperationException("NotPendingDeletion");

        m.IsActive = true;
        m.IsPendingDeletion = false;
        m.DeletionRequestedAt = null;
        m.DeletionScheduledFor = null;
        await db.SaveChangesAsync();
    }

    public async Task HardDeleteAsync(int companyId, int id)
    {
        var exists = await db.Members.AnyAsync(m => m.Id == id && m.CompanyId == companyId);
        if (!exists)
            throw new KeyNotFoundException($"Member {id} not found");

        // ExecuteDelete auto-commits unless we own a transaction. A mid-sequence FK failure
        // must not leave the member with a half-erased history (e.g. consent gone, receipts kept).
        await using var transaction = await db.Database.BeginTransactionAsync();

        // Do not ExecuteDelete SpecialOfferCoupons: EF translates that into a JOIN against
        // receipts (required QualifyingReceipt) and emits DELETE FROM receipts, which then
        // hits FK_specialoffercoupons_receipts_QualifyingReceiptId (RESTRICT).
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            DELETE FROM specialoffercoupons
            WHERE "MemberId" = {id}
               OR "QualifyingReceiptId" IN (SELECT r."Id" FROM receipts AS r WHERE r."MemberId" = {id})
            """);

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            DELETE FROM couponordertrackings
            WHERE "CouponCode" IN (
                SELECT r."CouponCode" FROM redemptions AS r
                WHERE r."MemberId" = {id} AND r."CouponCode" IS NOT NULL)
            """);
        // RedemptionConfirmation.Member is FK-Restrict, so it blocks the member delete for anyone
        // who redeemed a tiered coupon. Full erasure removes the member's OTP evidence too.
        await db.RedemptionConfirmations.Where(x => x.MemberId == id).ExecuteDeleteAsync();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""DELETE FROM redemptions WHERE "MemberId" = {id}""");

        await db.NotificationLogs.Where(x => x.MemberId == id).ExecuteDeleteAsync();
        await db.CampaignAssignments.Where(x => x.MemberId == id).ExecuteDeleteAsync();
        // Erasure
        // removed entirely, so it cannot survive the member it belongs to.
        await db.MemberConsentEvents.Where(x => x.MemberId == id).ExecuteDeleteAsync();
        await db.ContentInteractions.Where(x => x.MemberId == id).ExecuteDeleteAsync();
        await db.MemberTierHistories.Where(x => x.MemberId == id).ExecuteDeleteAsync();
        await db.MemberProfileTokens.Where(x => x.MemberId == id).ExecuteDeleteAsync();
        await db.MemberRefreshTokens.Where(x => x.MemberId == id).ExecuteDeleteAsync();
        await db.IdempotencyKeys.Where(x => x.MemberId == id).ExecuteDeleteAsync();
        await db.PointsExpiries.Where(x => x.MemberId == id).ExecuteDeleteAsync();
        await db.MemberTransactions.Where(x => x.MemberId == id).ExecuteDeleteAsync();
        await db.PendingReceipts.Where(x => x.MemberId == id).ExecuteDeleteAsync();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""DELETE FROM receipts WHERE "MemberId" = {id}""");

        // Load + Remove rather than ExecuteDelete: Member.xmin is a PostgreSQL system
        // column and bulk-delete of that entity is not portable across test providers.
        db.ChangeTracker.Clear();
        var m = await db.Members.FindAsync(id)
            ?? throw new KeyNotFoundException($"Member {id} not found");
        db.Members.Remove(m);
        await db.SaveChangesAsync();

        await transaction.CommitAsync();
    }

    private static MemberDetailDto ToDetail(Member m) => new(
        m.Id, m.MobileNumber, m.FirstName, m.LastName, m.Email,
        m.BirthDate, m.RegDate, m.RegSource, m.RegStoreId,
        m.RegStore?.BusinessName, m.CategoryId, m.Category?.Name,
        m.PhysicalCardNumber, m.ECardNumber,
        m.Address, m.City, m.PostCode,
        m.TotalUsablePoints, m.LifeTimePoints, m.ExpiredPoints,
        m.ConsentSms, m.ConsentEmail, m.ConsentViber, m.IsActive,
        m.BypassDailyReceiptLimit, m.IsPendingDeletion, m.DeletionScheduledFor,
        m.ProfileCompleted, m.QivosId);
}